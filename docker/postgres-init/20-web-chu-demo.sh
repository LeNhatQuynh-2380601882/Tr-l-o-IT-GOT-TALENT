#!/bin/bash
# Chạy 1 lần khi tạo volume PostgreSQL (docker-entrypoint-initdb.d).
# Tạo DB web chủ giả lập "web_chu_demo" + tài khoản CHỈ ĐỌC "ai_readonly" cho lõi AI (BR04).
# Mật khẩu lấy từ biến HOST_DB_READONLY_PASSWORD trong .env (start.bat/start.sh tự sinh), không có mặc định.
set -eo pipefail
: "${HOST_DB_READONLY_PASSWORD:?Thieu HOST_DB_READONLY_PASSWORD trong .env}"

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres -c "CREATE DATABASE web_chu_demo"
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname web_chu_demo -f /host-demo/web-chu-demo.sql

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname web_chu_demo \
     -v pw="$HOST_DB_READONLY_PASSWORD" -v coredb="$POSTGRES_DB" <<'SQL'
CREATE ROLE ai_readonly WITH LOGIN PASSWORD :'pw';
-- Mọi giao dịch của tài khoản này mặc định chỉ đọc (lớp bảo vệ thứ 2, ngoài GRANT)
ALTER ROLE ai_readonly SET default_transaction_read_only = on;
ALTER ROLE ai_readonly SET statement_timeout = '5s';
GRANT CONNECT ON DATABASE web_chu_demo TO ai_readonly;
GRANT USAGE ON SCHEMA public TO ai_readonly;
GRANT SELECT ON ALL TABLES IN SCHEMA public TO ai_readonly;
-- Không cho tài khoản chỉ đọc vào DB của lõi AI
REVOKE CONNECT ON DATABASE :"coredb" FROM PUBLIC;
SQL
echo "[OK] Da tao DB web_chu_demo va tai khoan chi doc ai_readonly"
