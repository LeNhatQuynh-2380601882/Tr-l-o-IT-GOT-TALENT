#!/usr/bin/env bash
# Khởi động toàn bộ hệ thống bằng một lệnh: PostgreSQL + lõi AI + web chủ giả lập.
set -euo pipefail
cd "$(dirname "$0")"

command -v docker >/dev/null 2>&1 || { echo "[LOI] Chua cai Docker."; exit 1; }

# Lần đầu: tạo .env từ mẫu, sinh khóa ký JWT và mật khẩu DB ngẫu nhiên (không dùng giá trị mặc định)
if [ ! -f .env ]; then
  cp .env.example .env
  echo "[OK] Da tao .env tu .env.example"
fi
rand() { head -c 48 /dev/urandom | base64 | tr -dc 'A-Za-z0-9' | head -c "$1"; }
if grep -q '^JWT_SIGNING_KEY=change_this' .env; then
  sed -i.bak "s|^JWT_SIGNING_KEY=change_this.*|JWT_SIGNING_KEY=$(rand 48)|" .env && rm -f .env.bak
  echo "[OK] Da sinh JWT_SIGNING_KEY ngau nhien trong .env"
fi
if grep -q '^POSTGRES_PASSWORD=change_this' .env; then
  sed -i.bak "s|^POSTGRES_PASSWORD=change_this.*|POSTGRES_PASSWORD=$(rand 24)|" .env && rm -f .env.bak
  echo "[OK] Da sinh POSTGRES_PASSWORD ngau nhien trong .env"
fi
# .env tạo từ bản cũ chưa có mật khẩu tài khoản chỉ đọc => thêm vào
grep -q '^HOST_DB_READONLY_PASSWORD=' .env || echo "HOST_DB_READONLY_PASSWORD=change_this_readonly_password" >> .env
if grep -q '^HOST_DB_READONLY_PASSWORD=change_this' .env; then
  sed -i.bak "s|^HOST_DB_READONLY_PASSWORD=change_this.*|HOST_DB_READONLY_PASSWORD=$(rand 24)|" .env && rm -f .env.bak
  echo "[OK] Da sinh HOST_DB_READONLY_PASSWORD ngau nhien trong .env"
fi
grep -q '^GEMINI_API_KEY=.\+' .env || echo "[CANH BAO] GEMINI_API_KEY trong .env dang trong: tro ly chay che do offline."

docker compose up -d --build

echo ""
echo "Web chu gia lap : http://localhost:$(grep -E '^DEMO_HOST_PORT=' .env | cut -d= -f2 || echo 5090)"
echo "Loi AI (API)    : http://localhost:$(grep -E '^CORE_PORT=' .env | cut -d= -f2 || echo 5080)/api/health"
echo "Lan dau: dang nhap 'Quan tri tich hop' tren web chu > mo /ai-admin > Chay tu kiem tra > Bat tro ly."
