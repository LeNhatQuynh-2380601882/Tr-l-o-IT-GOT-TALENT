@echo off
rem mo-ai-admin.bat - tao link quan tri /ai-admin (token admin 8 gio) va mo bang trinh duyet.
rem Link chi nam trong bien tam cua file nay: khong ghi ra dia, khong in ra man hinh.
rem (Chu thich va thong bao de ASCII khong dau de cmd khong loi bang ma.)
setlocal enabledelayedexpansion
chcp 65001 >nul
for %%I in ("%~dp0..") do set "REPO=%%~fI"

echo ====================================================
echo   MO TRANG QUAN TRI AI (mo-ai-admin.bat)
echo ====================================================

call "%REPO%\installer\build-init.bat" nopause
if errorlevel 1 goto LoiBuild

set "CONG_LOI=5080"
if exist "%REPO%\.env" for /f "tokens=1,* delims==" %%a in ('findstr /b /c:"CORE_PORT=" "%REPO%\.env"') do set "CONG_LOI=%%b"
set "LINK="
pushd "%REPO%\installer\bin"
rem Doc dau ra cua init.exe: dong la link duoc giu trong bien (khong in); dong khac (canh bao/loi) in ra.
for /f "usebackq delims=" %%L in (`.\init.exe link-admin --ai-repo "%REPO%" --hours 8 --core-url "http://localhost:%CONG_LOI%"`) do (
    set "DONG=%%L"
    call :XuLyDong
)
popd

if not defined LINK goto LoiKhongCoLink
echo.
echo [CANH BAO] Link nay co quyen admin trong 8 gio, dung chia se.
start "" "!LINK!"
echo Da mo trinh duyet.
pause
exit /b 0

:XuLyDong
rem Chi nhan dong la link khi bat dau bang http:// hoac https:// va co /ai-admin/.
rem Dong khac in bang echo( voi !DONG! (delayed expansion) de & | < > trong dong khong bi thuc thi.
set "LAHTTP="
if /i "!DONG:~0,7!"=="http://" set "LAHTTP=1"
if /i "!DONG:~0,8!"=="https://" set "LAHTTP=1"
if defined LAHTTP if not "!DONG:/ai-admin/=!"=="!DONG!" goto GhiNhoLink
echo(!DONG!
exit /b 0
:GhiNhoLink
set "LINK=!DONG!"
exit /b 0

:LoiBuild
echo [LOI] Khong build duoc init.exe. Xem thong bao phia tren.
pause
exit /b 1

:LoiKhongCoLink
echo [LOI] Khong lay duoc link quan tri. Kiem tra .env co JWT_SIGNING_KEY (chay start.bat truoc).
pause
exit /b 1
