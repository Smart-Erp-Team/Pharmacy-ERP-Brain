#!/bin/sh
set -e

ADMIN_PW="${BRAIN_ADMIN_PASSWORD:-DevBrainAdminPass123!}"
MIGRATOR_PW="${BRAIN_MIGRATOR_PASSWORD:-DevBrainMigratorPass123!}"
APP_PW="${BRAIN_APP_PASSWORD:-DevBrainAppPass123!}"
WORKER_PW="${BRAIN_WORKER_PASSWORD:-DevBrainWorkerPass123!}"

# 1. As superuser: create bb_admin (CREATEROLE) and brain_migrator (DB owner)
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" \
  -v admin_pw="$ADMIN_PW" \
  -v migrator_pw="$MIGRATOR_PW" \
  -v db_name="$POSTGRES_DB" <<'SQL'
DO $$
BEGIN
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'bb_admin') THEN
    CREATE ROLE bb_admin LOGIN CREATEROLE;
  END IF;
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'brain_migrator') THEN
    CREATE ROLE brain_migrator LOGIN;
  END IF;
END
$$;
SELECT format('ALTER ROLE bb_admin LOGIN CREATEROLE PASSWORD %L', :'admin_pw') \gexec
SELECT format('ALTER ROLE brain_migrator LOGIN PASSWORD %L', :'migrator_pw') \gexec
SELECT format('ALTER DATABASE %I OWNER TO brain_migrator', :'db_name') \gexec
SELECT format('GRANT CONNECT ON DATABASE %I TO bb_admin', :'db_name') \gexec
SQL

# 2. As bb_admin: create least-privilege NOLOGIN runtime group roles
PGPASSWORD="$ADMIN_PW" psql -v ON_ERROR_STOP=1 --username bb_admin --dbname "$POSTGRES_DB" \
  -f /opt/sql/bootstrap_roles.sql

# 3. As bb_admin: create dedicated runtime logins (exactly ONE role each)
PGPASSWORD="$ADMIN_PW" psql -v ON_ERROR_STOP=1 --username bb_admin --dbname "$POSTGRES_DB" \
  -v app_pw="$APP_PW" \
  -v worker_pw="$WORKER_PW" <<'SQL'
DO $$
BEGIN
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'brain_app_user') THEN
    CREATE ROLE brain_app_user LOGIN;
  END IF;
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'brain_worker_user') THEN
    CREATE ROLE brain_worker_user LOGIN;
  END IF;
END
$$;
SELECT format('ALTER ROLE brain_app_user LOGIN PASSWORD %L', :'app_pw') \gexec
SELECT format('ALTER ROLE brain_worker_user LOGIN PASSWORD %L', :'worker_pw') \gexec
GRANT brain_app TO brain_app_user;
GRANT brain_worker TO brain_worker_user;
SQL
