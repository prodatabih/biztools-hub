#!/usr/bin/env bash
set -euo pipefail

# Inicijalizacija produkcijske baze: non-superuser aplikacijska rola (strogi PostgreSQL FORCE RLS)
# i izolovane sheme jezgre i poslovnih modula.
psql -v ON_ERROR_STOP=1 \
  --username "$POSTGRES_USER" \
  --dbname "$POSTGRES_DB" \
  -v app_password="${POSTGRES_APP_PASSWORD:?POSTGRES_APP_PASSWORD mora biti postavljen}" \
  -v db_name="$POSTGRES_DB" <<'EOSQL'
SELECT format(
  'CREATE ROLE biztools_app LOGIN PASSWORD %L NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT',
  :'app_password'
)
WHERE NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = 'biztools_app')
\gexec

CREATE SCHEMA IF NOT EXISTS core;
CREATE SCHEMA IF NOT EXISTS bilans;
CREATE SCHEMA IF NOT EXISTS kamate;

GRANT CONNECT ON DATABASE :"db_name" TO biztools_app;

GRANT USAGE ON SCHEMA core TO biztools_app;
GRANT USAGE ON SCHEMA bilans TO biztools_app;
GRANT USAGE ON SCHEMA kamate TO biztools_app;

ALTER DEFAULT PRIVILEGES IN SCHEMA core GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO biztools_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA core GRANT USAGE, SELECT ON SEQUENCES TO biztools_app;

ALTER DEFAULT PRIVILEGES IN SCHEMA bilans GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO biztools_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA bilans GRANT USAGE, SELECT ON SEQUENCES TO biztools_app;

ALTER DEFAULT PRIVILEGES IN SCHEMA kamate GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO biztools_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA kamate GRANT USAGE, SELECT ON SEQUENCES TO biztools_app;
EOSQL
