@echo off
rem go-cai-dat.bat "<thu muc website>" - go Tro ly AI khoi website (khoi phuc file tu ban sao luu).
rem (Chu thich va thong bao de ASCII khong dau de cmd khong loi bang ma.)
setlocal
chcp 65001 >nul
for %%I in ("%~dp0..") do set "REPO=%%~fI"
set "INIT_EXE=%REPO%\installer\bin\init.exe"
set "SITE=%~1"

echo ====================================================
echo   GO TRO LY AI KHOI WEBSITE (go-cai-dat.bat)
echo ====================================================

if not defined SITE goto KhongThamSo
if "%SITE:~-1%"=="\" set "SITE=%SITE:~0,-1%"

if not exist "%SITE%" goto LoiKhongCoThuMuc
for %%A in ("%SITE%") do set "THUOC_TINH=%%~aA"
if not "%THUOC_TINH:~0,1%"=="d" goto LoiKhongPhaiThuMuc

echo [1/3] Kiem tra Docker...
where docker >nul 2>nul
if errorlevel 1 goto LoiDocker
docker info >nul 2>nul
if errorlevel 1 goto LoiDocker

echo [2/3] Chuan bi init.exe...
call "%REPO%\installer\build-init.bat" nopause
if errorlevel 1 goto LoiBuild

echo [3/3] Chay init.exe...
echo.
"%INIT_EXE%" go "%SITE%" --ai-repo "%REPO%"
set "RC=%ERRORLEVEL%"
echo.
pause
exit /b %RC%

:KhongThamSo
echo Cach dung: keo tha thu muc website vao file go-cai-dat.bat,
echo hoac chay:  go-cai-dat.bat "C:\duong dan\toi\website"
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

:LoiBuild
echo [LOI] Khong build duoc init.exe. Xem thong bao phia tren.
pause
exit /b 1
