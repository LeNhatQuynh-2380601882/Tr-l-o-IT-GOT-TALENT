@echo off
rem Dung toan bo container (giu du lieu DB).
rem Muon xoa ca du lieu PostgreSQL: chay reset-du-lieu.bat (co hoi xac nhan) hoac "stop.bat --xoa-du-lieu".
cd /d "%~dp0"
if "%~1"=="--xoa-du-lieu" (
  docker compose down -v
) else (
  docker compose down
)
echo [OK] Da dung he thong.
pause
