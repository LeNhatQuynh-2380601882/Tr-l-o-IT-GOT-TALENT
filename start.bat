@echo off
rem Khoi dong toan bo he thong bang mot cu nhap: PostgreSQL + loi AI + web chu gia lap.
setlocal
cd /d "%~dp0"

where docker >nul 2>nul
if errorlevel 1 (
  echo [LOI] Chua cai Docker Desktop.
  pause
  exit /b 1
)

if not exist .env (
  copy .env.example .env >nul
  echo [OK] Da tao .env tu .env.example
)

rem Sinh JWT_SIGNING_KEY va POSTGRES_PASSWORD ngau nhien neu .env con gia tri mau
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$f='.env'; $t=Get-Content $f -Raw;" ^
  "function R($n){ -join ((48..57)+(65..90)+(97..122) | Get-Random -Count $n | ForEach-Object {[char]$_}) }" ^
  "if($t -match '(?m)^JWT_SIGNING_KEY=change_this.*$'){ $t=$t -replace '(?m)^JWT_SIGNING_KEY=change_this.*$', ('JWT_SIGNING_KEY='+(R 48)); Write-Host '[OK] Da sinh JWT_SIGNING_KEY ngau nhien' }" ^
  "if($t -notmatch '(?m)^HOST_DB_READONLY_PASSWORD='){ $t=$t.TrimEnd()+[Environment]::NewLine+'HOST_DB_READONLY_PASSWORD=change_this_readonly_password'+[Environment]::NewLine }" ^
  "if($t -match '(?m)^HOST_DB_READONLY_PASSWORD=change_this.*$'){ $t=$t -replace '(?m)^HOST_DB_READONLY_PASSWORD=change_this.*$', ('HOST_DB_READONLY_PASSWORD='+(R 24)); Write-Host '[OK] Da sinh HOST_DB_READONLY_PASSWORD ngau nhien' }" ^
  "if($t -match '(?m)^POSTGRES_PASSWORD=change_this.*$'){ $t=$t -replace '(?m)^POSTGRES_PASSWORD=change_this.*$', ('POSTGRES_PASSWORD='+(R 24)); Write-Host '[OK] Da sinh POSTGRES_PASSWORD ngau nhien' }" ^
  "[IO.File]::WriteAllText((Resolve-Path $f), $t)"

docker compose up -d --build
if errorlevel 1 (
  echo [LOI] docker compose that bai. Kiem tra Docker Desktop dang chay.
  pause
  exit /b 1
)

echo.
echo Web chu gia lap : http://localhost:5090
echo Loi AI (API)    : http://localhost:5080/api/health
echo Lan dau: dang nhap "Quan tri tich hop" tren web chu, mo /ai-admin, Chay tu kiem tra, Bat tro ly.
start "" http://localhost:5090
endlocal
