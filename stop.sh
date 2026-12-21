#!/usr/bin/env bash
# Dừng toàn bộ container (giữ dữ liệu DB). Thêm --xoa-du-lieu để xóa cả volume PostgreSQL.
set -euo pipefail
cd "$(dirname "$0")"
if [ "${1:-}" = "--xoa-du-lieu" ]; then
  docker compose down -v
else
  docker compose down
fi
echo "[OK] Da dung he thong."
