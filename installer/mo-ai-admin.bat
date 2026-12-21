@echo off
rem mo-ai-admin.bat - tao link quan tri /ai-admin (token admin 8 gio) va mo bang trinh duyet.
rem Link chi nam trong bien tam cua file nay: khong ghi ra dia, khong in ra man hinh.
rem (Chu thich va thong bao de ASCII khong dau de cmd khong loi bang ma.)
setlocal
chcp 65001 >nul
for %%I in ("%~dp0..") do set "REPO=%%~fI"

echo ====================================================
echo   MO TRANG QUAN TRI AI (mo-ai-admin.bat)
echo ====================================================

call "%REPO%\installer\build-init.bat" nopause
if errorlevel 1 goto LoiBuild

set "LINK="
pushd "%REPO%\installer\bin"
rem Doc dau ra cua init.exe: dong bat dau bang http la link (giu trong bien, khong in); dong khac (canh bao/loi) in ra.
for /f "usebackq delims=" %%L in (`.\init.exe link-admin --ai-repo "%REPO%" --hours 8`) do call :XuLyDong "%%L"
popd

if not defined LINK goto LoiKhongCoLink
echo.
echo [CANH BAO] Link nay co quyen admin trong 8 gio, dung chia se.
start "" "%LINK%"
echo Da mo trinh duyet.
pause
exit /b 0

:XuLyDong
set "DONG=%~1"
if /i "%DONG:~0,4%"=="http" goto GhiNhoLink
echo %DONG%
exit /b 0
:GhiNhoLink
set "LINK=%DONG%"
exit /b 0

:LoiBuild
echo [LOI] Khong build duoc init.exe. Xem thong bao phia tren.
pause
exit /b 1

:LoiKhongCoLink
echo [LOI] Khong lay duoc link quan tri. Kiem tra .env co JWT_SIGNING_KEY (chay start.bat truoc).
pause
exit /b 1
