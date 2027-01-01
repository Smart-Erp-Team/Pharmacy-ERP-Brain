#!/bin/sh
set -e

MIGRATOR_PW="${BRAIN_MIGRATOR_PASSWORD:-DevBrainMigratorPass123!}"
APP_PW="${BRAIN_APP_PASSWORD:-DevBrainAppPass123!}"
WORKER_PW="${BRAIN_WORKER_PASSWORD:-DevBrainWorkerPass123!}"

# 1. Create least-privilege NOLOGIN runtime group roles (brain_app, brain_worker, etc.)
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" \
  -f /opt/sql/bootstrap_roles.sql

# 2. Create non-superuser DB owner (brain_migrator) and dedicated runtime logins (exactly ONE role each)
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" \
  -v migrator_pw="$MIGRATOR_PW" \
  -v app_pw="$APP_PW" \
  -v worker_pw="$WORKER_PW" \
  -v db_name="$POSTGRES_DB" <<'SQL'
DO $$
BEGIN
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'brain_migrator') THEN
    CREATE ROLE brain_migrator LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
  END IF;
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'brain_app_user') THEN
    CREATE ROLE brain_app_user LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
  END IF;
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'brain_worker_user') THEN
    CREATE ROLE brain_worker_user LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
  END IF;
END
$$;
SELECT format('ALTER ROLE brain_migrator LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD %L', :'migrator_pw') \gexec
SELECT format('ALTER ROLE brain_app_user LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD %L', :'app_pw') \gexec
SELECT format('ALTER ROLE brain_worker_user LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD %L', :'worker_pw') \gexec
SELECT format('ALTER DATABASE %I OWNER TO brain_migrator', :'db_name') \gexec
GRANT brain_app TO brain_app_user;
GRANT brain_worker TO brain_worker_user;
SQL
