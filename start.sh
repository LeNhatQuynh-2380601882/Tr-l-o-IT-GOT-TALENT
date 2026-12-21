#!/usr/bin/env bash
# Khởi động toàn bộ hệ thống bằng một lệnh: PostgreSQL + lõi AI (5080) + web chủ giả lập (5090).
set -euo pipefail
cd "$(dirname "$0")"

command -v docker >/dev/null 2>&1 || { echo "[LOI] Chua cai Docker."; exit 1; }
docker info >/dev/null 2>&1 || { echo "[LOI] Docker chua chay (Docker Desktop chua 'Engine running')."; exit 1; }

# Lần đầu: tạo .env từ mẫu. Chỉ khi .env vừa tạo mới (DB chưa có dữ liệu) mới được sinh mật khẩu DB ngẫu nhiên;
# nếu .env đã có thì giữ mật khẩu DB vì PostgreSQL có thể đã khởi tạo bằng mật khẩu đó.
DUOC_DOI_MK_DB=0
if [ ! -f .env ]; then
  cp .env.example .env
  DUOC_DOI_MK_DB=1
  echo "[OK] Da tao .env tu .env.example"
fi
[ "${1:-}" = "--doi-mat-khau-db" ] && DUOC_DOI_MK_DB=1   # reset-du-lieu.sh dùng sau khi xóa volume

rand() { head -c 64 /dev/urandom | base64 | tr -dc 'A-Za-z0-9' | head -c "$1"; }

# JWT_SIGNING_KEY: đổi lúc nào cũng an toàn (không lưu trong DB)
if grep -q '^JWT_SIGNING_KEY=change_this' .env; then
  sed -i.bak "s|^JWT_SIGNING_KEY=change_this.*|JWT_SIGNING_KEY=$(rand 48)|" .env && rm -f .env.bak
  echo "[OK] Da sinh JWT_SIGNING_KEY ngau nhien trong .env"
fi
# .env tạo từ bản cũ chưa có mật khẩu tài khoản chỉ đọc => thêm vào
grep -q '^HOST_DB_READONLY_PASSWORD=' .env || echo "HOST_DB_READONLY_PASSWORD=change_this_readonly_password" >> .env
for TEN in POSTGRES_PASSWORD HOST_DB_READONLY_PASSWORD; do
  if grep -q "^$TEN=change_this" .env; then
    if [ "$DUOC_DOI_MK_DB" = "1" ]; then
      sed -i.bak "s|^$TEN=change_this.*|$TEN=$(rand 24)|" .env && rm -f .env.bak
      echo "[OK] Da sinh $TEN ngau nhien trong .env"
    else
      echo "[CANH BAO] $TEN van la gia tri mau (giu nguyen vi DB co the da tao bang mat khau nay). Muon doi: ./reset-du-lieu.sh"
    fi
  fi
done
grep -q '^GEMINI_API_KEY=.\+' .env || echo "[THONG TIN] GEMINI_API_KEY trong .env dang trong: tro ly chay che do offline."

[ "${1:-}" = "--doi-mat-khau-db" ] && exit 0

docker compose up -d --build

CONG_LOI=$(grep -E '^CORE_PORT=' .env | cut -d= -f2 | tr -d '\r'); CONG_LOI=${CONG_LOI:-5080}
CONG_WEB=$(grep -E '^DEMO_HOST_PORT=' .env | cut -d= -f2 | tr -d '\r'); CONG_WEB=${CONG_WEB:-5090}

# Chờ lõi AI trả lời /api/health (tối đa ~3 phút) rồi mới báo xong
if command -v curl >/dev/null 2>&1; then
  echo "Dang cho loi AI san sang..."
  for i in $(seq 1 60); do
    if curl -sf -m 3 "http://localhost:$CONG_LOI/api/health" >/dev/null 2>&1; then echo "[OK] Loi AI da san sang."; break; fi
    if [ "$i" = "60" ]; then
      echo "[LOI] Loi AI chua len. Log cuoi:"; docker compose logs --tail 40 core-api
      echo "Goi y: loi JWT_SIGNING_KEY -> sua .env; 'password authentication failed' -> ./reset-du-lieu.sh"; exit 1
    fi
    sleep 3
  done
fi

echo ""
echo "Web chu gia lap : http://localhost:$CONG_WEB"
echo "Loi AI (API)    : http://localhost:$CONG_LOI/api/health"
echo "Lan dau: chon 'Quan tri tich hop' tren web chu > mo /ai-admin > Buoc 6: Chay tu kiem tra > Bat tro ly."
echo "Huong dan day du: docs/huong-dan/HUONG_DAN_CHAY_THU.md"
