"""ACC-12 post-restore security invalidation for populated staging restore & recovery."""
import json


def _is_int(value):
    return isinstance(value, int) and not isinstance(value, bool)


def invalidate_restored_credentials_and_sessions(exec_sql):
    """Revoke active recovery/activation credentials (when AccountCredentials exists), purge all sessions,
    rotate affected user security stamps, and verify post-invalidation counts in a separate SQL statement
    so PostgreSQL MVCC snapshots reflect the committed deletes/updates. Fails closed on any violation."""
    schema_info = json.loads(exec_sql("""
        SELECT json_build_object(
            'has_credentials', to_regclass('public."AccountCredentials"') IS NOT NULL,
            'has_account_version', EXISTS (
                SELECT 1 FROM information_schema.columns
                WHERE table_schema = 'public' AND table_name = 'AspNetUsers' AND column_name = 'AccountVersion'
            )
        )::text;
    """))
    has_creds = bool(schema_info.get('has_credentials'))
    has_version = bool(schema_info.get('has_account_version'))
    version_set = ', "AccountVersion" = u."AccountVersion" + 1' if has_version else ''

    if has_creds:
        mutate_sql = f"""
            WITH affected_creds AS (
                UPDATE public."AccountCredentials"
                SET "RevokedAt" = NOW()
                WHERE "ConsumedAt" IS NULL AND "RevokedAt" IS NULL
                RETURNING "TargetUserId"
            ),
            affected_sessions AS (
                DELETE FROM public."Sessions"
                RETURNING "UserId"
            ),
            affected_users AS (
                SELECT DISTINCT uid FROM (
                    SELECT "TargetUserId" AS uid FROM affected_creds
                    UNION
                    SELECT "UserId" AS uid FROM affected_sessions
                ) u
            ),
            pre_stamps AS (
                SELECT u."Id", u."SecurityStamp" FROM public."AspNetUsers" u
                JOIN affected_users a ON a.uid = u."Id"
            ),
            rotated AS (
                UPDATE public."AspNetUsers" u
                SET "SecurityStamp" = replace(gen_random_uuid()::text, '-', ''),
                    "ConcurrencyStamp" = gen_random_uuid()::text{version_set}
                FROM pre_stamps p
                WHERE u."Id" = p."Id"
                RETURNING u."Id", u."SecurityStamp" IS DISTINCT FROM p."SecurityStamp" AS changed
            )
            SELECT json_build_object(
                'account_credentials_table_present', true,
                'revoked_credentials', (SELECT count(*) FROM affected_creds),
                'deleted_sessions', (SELECT count(*) FROM affected_sessions),
                'expected_rotated_users', (SELECT count(*) FROM affected_users),
                'rotated_users', (SELECT count(*) FROM rotated WHERE changed)
            )::text;
        """
        verify_sql = """
            SELECT json_build_object(
                'remaining_sessions', (SELECT count(*) FROM public."Sessions"),
                'remaining_active_credentials', (
                    SELECT count(*) FROM public."AccountCredentials"
                    WHERE "ConsumedAt" IS NULL AND "RevokedAt" IS NULL
                )
            )::text;
        """
    else:
        mutate_sql = f"""
            WITH affected_sessions AS (
                DELETE FROM public."Sessions"
                RETURNING "UserId"
            ),
            affected_users AS (
                SELECT DISTINCT "UserId" AS uid FROM affected_sessions
            ),
            pre_stamps AS (
                SELECT u."Id", u."SecurityStamp" FROM public."AspNetUsers" u
                JOIN affected_users a ON a.uid = u."Id"
            ),
            rotated AS (
                UPDATE public."AspNetUsers" u
                SET "SecurityStamp" = replace(gen_random_uuid()::text, '-', ''),
                    "ConcurrencyStamp" = gen_random_uuid()::text{version_set}
                FROM pre_stamps p
                WHERE u."Id" = p."Id"
                RETURNING u."Id", u."SecurityStamp" IS DISTINCT FROM p."SecurityStamp" AS changed
            )
            SELECT json_build_object(
                'account_credentials_table_present', false,
                'revoked_credentials', 0,
                'deleted_sessions', (SELECT count(*) FROM affected_sessions),
                'expected_rotated_users', (SELECT count(*) FROM affected_users),
                'rotated_users', (SELECT count(*) FROM rotated WHERE changed)
            )::text;
        """
        verify_sql = """
            SELECT json_build_object(
                'remaining_sessions', (SELECT count(*) FROM public."Sessions"),
                'remaining_active_credentials', 0
            )::text;
        """

    mutated = json.loads(exec_sql(mutate_sql))
    verified = json.loads(exec_sql(verify_sql))
    if not isinstance(mutated, dict) or not isinstance(verified, dict):
        raise ValueError('Post-restore invalidation did not return structured counts')
    result = mutated | verified
    required_ints = (
        'revoked_credentials', 'deleted_sessions', 'expected_rotated_users',
        'rotated_users', 'remaining_sessions', 'remaining_active_credentials',
    )
    if not all(_is_int(result.get(k)) for k in required_ints):
        raise ValueError(f'Post-restore invalidation returned incomplete counts: {result}')
    if (result['remaining_sessions'] != 0
            or result['remaining_active_credentials'] != 0
            or result['rotated_users'] != result['expected_rotated_users']):
        raise ValueError(f'Post-restore security invalidation verification failed: {result}')
    result['verified'] = True
    return result
