#!/bin/sh
set -e

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" \
  -v migrator_password="${ERP_MIGRATOR_PASSWORD:-DevMigratorPass123!}" \
  -v app_password="${ERP_APP_PASSWORD:-DevAppPass123!}" \
  -f /opt/sql/provision_db_roles.sql
