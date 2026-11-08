\getenv runtime_password POSTGRES_RUNTIME_PASSWORD
\getenv staging_database POSTGRES_DB
SELECT format('CREATE ROLE goldtech_runtime LOGIN PASSWORD %L', :'runtime_password') \gexec
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
SELECT format('GRANT CONNECT ON DATABASE %I TO goldtech_runtime', :'staging_database') \gexec
GRANT USAGE ON SCHEMA public TO goldtech_runtime;
ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO goldtech_runtime;
ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT USAGE, SELECT ON SEQUENCES TO goldtech_runtime;
