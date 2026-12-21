@echo off
rem cai-dat.bat "<thu muc website>" - gan Tro ly AI vao website bang init.exe.
rem Keo tha thu muc website vao file nay, hoac truyen duong dan lam tham so.
rem (Chu thich va thong bao de ASCII khong dau de cmd khong loi bang ma.)
setlocal
chcp 65001 >nul
for %%I in ("%~dp0..") do set "REPO=%%~fI"
set "INIT_EXE=%REPO%\installer\bin\init.exe"
set "SITE=%~1"

echo ====================================================
echo   CAI TRO LY AI PHAN QUYEN VAO WEBSITE (cai-dat.bat)
echo ====================================================

if not defined SITE goto KhongThamSo

rem Bo dau gach cheo cuoi (keo tha co the them) de khong lam hong dau nhay khi truyen cho init.exe
if "%SITE:~-1%"=="\" set "SITE=%SITE:~0,-1%"

if not exist "%SITE%" goto LoiKhongCoThuMuc
for %%A in ("%SITE%") do set "THUOC_TINH=%%~aA"
if not "%THUOC_TINH:~0,1%"=="d" goto LoiKhongPhaiThuMuc

echo [1/4] Kiem tra Docker...
where docker >nul 2>nul
if errorlevel 1 goto LoiDocker
docker info >nul 2>nul
if errorlevel 1 goto LoiDocker

echo [2/4] Kiem tra loi AI...
set "CONG_LOI=5080"
if exist "%REPO%\.env" for /f "tokens=1,* delims==" %%a in ('findstr /b /c:"CORE_PORT=" "%REPO%\.env"') do set "CONG_LOI=%%b"
where curl >nul 2>nul
if errorlevel 1 goto KhoiDongLoi
curl -sf -m 3 http://localhost:%CONG_LOI%/api/health >nul 2>nul
if not errorlevel 1 goto LoiDangChay

:KhoiDongLoi
echo Loi AI chua chay, dang khoi dong bang start.bat ...
call "%REPO%\start.bat"
if errorlevel 1 goto LoiKhoiDong

:LoiDangChay
echo [3/4] Chuan bi init.exe...
call "%REPO%\installer\build-init.bat" nopause
if errorlevel 1 goto LoiBuild

echo [4/4] Chay init.exe...
echo.
"%INIT_EXE%" cai "%SITE%" --ai-repo "%REPO%" --core-url "http://localhost:%CONG_LOI%"
set "RC=%ERRORLEVEL%"
echo.
pause
exit /b %RC%

:KhongThamSo
echo Cach dung: keo tha thu muc website vao file cai-dat.bat,
echo hoac chay:  cai-dat.bat "C:\duong dan\toi\website"
echo (Duong dan co dau cach hoac tieng Viet van dung duoc, nho de trong dau nhay kep.)
pause
exit /b 1

:LoiKhongCoThuMuc
echo [LOI] Thu muc khong ton tai: "%SITE%"
pause
exit /b 1

:LoiKhongPhaiThuMuc
echo [LOI] Day khong phai thu muc: "%SITE%"
pause
exit /b 1

:LoiDocker
echo [LOI] Docker Desktop chua cai hoac chua chay. Hay mo Docker Desktop, cho "Engine running" roi chay lai.
pause
exit /b 1

:LoiKhoiDong
echo [LOI] Khong khoi dong duoc loi AI. Xem thong bao phia tren (start.bat).
pause
exit /b 1

:LoiBuild
echo [LOI] Khong build duoc init.exe. Xem thong bao phia tren.
pause
exit /b 1
