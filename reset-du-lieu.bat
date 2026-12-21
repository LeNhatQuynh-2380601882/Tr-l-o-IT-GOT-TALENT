@echo off
rem ==========================================================================
rem reset-du-lieu.bat - Xoa toan bo du lieu demo (volume PostgreSQL) de chay lai tu dau.
rem Dung khi: loi "password authentication failed", tung chay ban cu, hoac muon demo lai sach.
rem Giu nguyen file .env (khoa Gemini ban da dien van con). Sau khi xoa volume, mat khau DB
rem con la gia tri mau se duoc doi sang chuoi ngau nhien vi DB se tao lai tu dau.
rem ==========================================================================
setlocal
cd /d "%~dp0"
echo Thao tac nay XOA toan bo du lieu demo: tai lieu da tai len, lich su chat, ket qua tu kiem tra.
echo Tai lieu mau trong sample-data se duoc nap lai khi chay start.bat.
set "XAC_NHAN="
set /p XAC_NHAN=Go CO roi bam Enter de xoa, bam Enter de huy: 
if /i not "%XAC_NHAN%"=="CO" goto Huy

docker compose down -v
if errorlevel 1 goto LoiDocker
if exist .env powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\tao-env.ps1" -DuocDoiMatKhauDb
echo [OK] Da xoa du lieu. Chay start.bat de tao lai tu dau.
pause
exit /b 0

:Huy
echo Da huy, khong xoa gi.
pause
exit /b 0

:LoiDocker
echo [LOI] Khong chay duoc docker compose. Mo Docker Desktop cho "Engine running" roi thu lai.
pause
exit /b 1
