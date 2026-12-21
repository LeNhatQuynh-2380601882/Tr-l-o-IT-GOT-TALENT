#!/usr/bin/env bash
# Xóa toàn bộ dữ liệu demo (volume PostgreSQL) để chạy lại từ đầu. Giữ nguyên .env (khóa Gemini vẫn còn).
set -euo pipefail
cd "$(dirname "$0")"
echo "Thao tac nay XOA toan bo du lieu demo (tai lieu tai len, lich su chat, ket qua tu kiem tra)."
read -r -p "Go CO roi Enter de xoa, Enter de huy: " XAC_NHAN
[ "$XAC_NHAN" = "CO" ] || [ "$XAC_NHAN" = "co" ] || { echo "Da huy."; exit 0; }
docker compose down -v
# Volume đã xóa => mật khẩu DB còn giá trị mẫu được đổi sang ngẫu nhiên
[ -f .env ] && ./start.sh --doi-mat-khau-db
echo "[OK] Da xoa du lieu. Chay ./start.sh de tao lai tu dau."
