\getenv runtime_password POSTGRES_RUNTIME_PASSWORD
\getenv staging_database POSTGRES_DB
SELECT format('CREATE ROLE goldtech_runtime LOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD %L', :'runtime_password') \gexec
SELECT format('REVOKE CONNECT, TEMPORARY ON DATABASE %I FROM PUBLIC', :'staging_database') \gexec
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
SELECT format('GRANT CONNECT ON DATABASE %I TO goldtech_runtime', :'staging_database') \gexec
GRANT USAGE ON SCHEMA public TO goldtech_runtime;
