@echo off
chcp 65001 >nul
echo ====================================================
echo   BO CAI DAT TRO LY AI PHAN QUYEN (cai-dat.bat)
echo ====================================================

set TARGET_DIR=%~1
if "%TARGET_DIR%"=="" (
    echo Cach dung: Keo tha thu muc du an web vao file nay, hoac truyen duong dan lam tham so.
    pause
    exit /b 1
)

echo [1/5] Kiem tra Docker...
docker --version >nul 2>&1
if errorlevel 1 (
    echo [LOI] Chua cai dat hoac chua bat Docker Desktop.
    pause
    exit /b 1
)

echo [2/5] Kiem tra thu muc muc tieu: "%TARGET_DIR%"
if not exist "%TARGET_DIR%" (
    echo [LOI] Thu muc khong ton tai.
    pause
    exit /b 1
)

echo [3/5] TODO: Sao luu du an (git commit / backup)...
echo [4/5] TODO: Chay init.exe nhan dien du an va sinh lop noi...
echo [5/5] Khoi dong Docker cho Loi AI...
echo Hoan tat khung cai-dat.bat (se bo sung logic day du o Giai doan 3).
pause
