#!/bin/sh
# 依 docs/operations.md「資料庫帳號」建立擁有者與執行期兩個帳號。
set -eu
psql -v ON_ERROR_STOP=1 -U postgres -v owner_password="$OWNER_PASSWORD" -v app_password="$APP_PASSWORD" <<'SQL'
CREATE ROLE apikeymgmt_owner LOGIN PASSWORD :'owner_password';
CREATE ROLE apikeymgmt_app LOGIN PASSWORD :'app_password';
CREATE DATABASE apikeymgmt OWNER apikeymgmt_owner;
\connect apikeymgmt
GRANT USAGE ON SCHEMA public TO apikeymgmt_app;
ALTER DEFAULT PRIVILEGES FOR ROLE apikeymgmt_owner IN SCHEMA public
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO apikeymgmt_app;
ALTER DEFAULT PRIVILEGES FOR ROLE apikeymgmt_owner IN SCHEMA public
  GRANT USAGE, SELECT ON SEQUENCES TO apikeymgmt_app;
SQL
