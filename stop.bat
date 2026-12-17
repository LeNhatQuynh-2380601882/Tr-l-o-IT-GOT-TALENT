@echo off
rem Dung toan bo container (giu du lieu DB). Chay "stop.bat --xoa-du-lieu" de xoa ca volume PostgreSQL.
cd /d "%~dp0"
if "%~1"=="--xoa-du-lieu" (
  docker compose down -v
) else (
  docker compose down
)
echo [OK] Da dung he thong.
pause
