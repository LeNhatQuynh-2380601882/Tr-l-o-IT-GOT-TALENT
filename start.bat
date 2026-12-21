@echo off
rem ==========================================================================
rem start.bat - Khoi dong toan bo he thong bang mot cu nhap:
rem   PostgreSQL + loi AI (cong 5080) + web chu gia lap (cong 5090).
rem Cac buoc: kiem tra Docker -> chuan bi .env -> docker compose up -> cho san sang -> mo trinh duyet.
rem (Chu thich trong file .bat de khong dau de cmd khong loi bang ma.)
rem ==========================================================================
setlocal
cd /d "%~dp0"

rem ---- 1. Docker da cai va dang chay chua ----
where docker >nul 2>nul
if errorlevel 1 goto LoiChuaCaiDocker
docker info >nul 2>nul
if errorlevel 1 goto LoiDockerChuaChay

rem ---- 2. Chuan bi .env ----
set "THAM_SO_ENV="
if exist .env goto DaCoEnv
copy /y .env.example .env >nul
if errorlevel 1 goto LoiTaoEnv
echo [OK] Da tao .env tu .env.example
rem .env vua tao moi => DB chua co du lieu => duoc sinh mat khau DB ngau nhien
set "THAM_SO_ENV=-DuocDoiMatKhauDb"
:DaCoEnv

rem Sinh khoa JWT (va mat khau DB neu duoc phep) bang scripts\tao-env.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\tao-env.ps1" %THAM_SO_ENV%
if errorlevel 1 echo [CANH BAO] scripts\tao-env.ps1 bao loi, chuyen sang cach du phong cho JWT_SIGNING_KEY.

rem Lop bao ve thu 2: JWT_SIGNING_KEY van la gia tri mau hoac bi thieu => sinh bang cach du phong.
rem Thieu buoc nay loi AI se tu choi khoi dong va trang 5090 bao "tu choi ket noi".
findstr /b /c:"JWT_SIGNING_KEY=change_this" .env >nul 2>nul
if not errorlevel 1 call :SinhJwtDuPhong
findstr /b /c:"JWT_SIGNING_KEY=" .env >nul 2>nul
if errorlevel 1 call :SinhJwtDuPhong

findstr /b /r /c:"AI_BASE_URL=..*" .env >nul 2>nul
if not errorlevel 1 goto CoNguonAi
findstr /b /r /c:"GEMINI_API_KEY=..*" .env >nul 2>nul
if errorlevel 1 echo [THONG TIN] Chua cau hinh AI (AI_BASE_URL va GEMINI_API_KEY deu trong): tro ly chay che do offline, van loc quyen va van co nguon. Chay cai-ai.bat de chon nguon AI.
:CoNguonAi

rem ---- 3. Build va chay 3 container ----
echo.
echo Dang build va khoi dong (lan dau co the mat 5-10 phut de tai image)...
docker compose up -d --build
if errorlevel 1 goto LoiCompose

rem ---- 4. Cho loi AI va web chu tra loi roi moi mo trinh duyet ----
rem Cho bang ping (moi lan ~1 giay) thay vi timeout: timeout thoat ngay khi khong co ban phim
rem (chay tu tac vu, terminal khong tuong tac) lam vong cho 3 phut sup con vai giay.
set "CONG_LOI=5080"
set "CONG_WEB=5090"
for /f "tokens=1,* delims==" %%a in ('findstr /b /c:"CORE_PORT=" .env') do set "CONG_LOI=%%b"
for /f "tokens=1,* delims==" %%a in ('findstr /b /c:"DEMO_HOST_PORT=" .env') do set "CONG_WEB=%%b"

where curl >nul 2>nul
if errorlevel 1 goto KhongCoCurl

echo Dang cho loi AI san sang tai http://localhost:%CONG_LOI%/api/health ...
set /a DEM=0
:ChoLoi
curl -sf -m 3 http://localhost:%CONG_LOI%/api/health >nul 2>nul
if not errorlevel 1 goto LoiDaSanSang
set /a DEM+=1
if %DEM% geq 60 goto LoiKhongLen
ping -n 4 127.0.0.1 >nul
goto ChoLoi
:LoiDaSanSang
echo [OK] Loi AI da san sang.

set /a DEM=0
:ChoWeb
curl -sf -m 3 http://localhost:%CONG_WEB%/ >nul 2>nul
if not errorlevel 1 goto WebDaSanSang
set /a DEM+=1
if %DEM% geq 20 goto LoiKhongLen
ping -n 4 127.0.0.1 >nul
goto ChoWeb
:WebDaSanSang
echo [OK] Web chu da san sang.
goto MoTrinhDuyet

:KhongCoCurl
echo May khong co curl, cho 30 giay roi mo trinh duyet...
ping -n 31 127.0.0.1 >nul

:MoTrinhDuyet
echo.
echo Web chu gia lap : http://localhost:%CONG_WEB%
echo Loi AI (API)    : http://localhost:%CONG_LOI%/api/health
echo Lan dau: chon "Quan tri tich hop" tren web chu, bam "mo /ai-admin", Buoc 6: Chay tu kiem tra, Bat tro ly.
echo Huong dan day du: docs\huong-dan\HUONG_DAN_CHAY_THU.md
start "" http://localhost:%CONG_WEB%
endlocal
exit /b 0

rem ======================= Cac doan xu ly =======================

:SinhJwtDuPhong
rem Khoa 64 ky tu tu 2 GUID (PowerShell 1 bieu thuc, khong co loi ghep dong).
rem Neu PowerShell khong chay duoc thi ghep tu %%RANDOM%% (yeu hon nhung du cho demo tren may).
set "KHOA="
for /f "usebackq delims=" %%k in (`powershell -NoProfile -Command "[guid]::NewGuid().ToString('N')+[guid]::NewGuid().ToString('N')"`) do set "KHOA=%%k"
if not defined KHOA set "KHOA=demo%RANDOM%x%RANDOM%x%RANDOM%x%RANDOM%x%RANDOM%x%RANDOM%x%RANDOM%x%RANDOM%x%RANDOM%x%RANDOM%x%RANDOM%x%RANDOM%"
findstr /v /b /c:"JWT_SIGNING_KEY=" .env > .env.tmp
>>.env.tmp echo JWT_SIGNING_KEY=%KHOA%
move /y .env.tmp .env >nul
echo [OK] Da sinh JWT_SIGNING_KEY ngau nhien (cach du phong)
exit /b 0

:LoiChuaCaiDocker
echo [LOI] Chua cai Docker Desktop. Xem muc 1 trong docs\huong-dan\HUONG_DAN_CHAY_THU.md
pause
exit /b 1

:LoiDockerChuaChay
echo [LOI] Docker Desktop chua chay.
echo       Mo Docker Desktop, cho goc duoi ben trai hien "Engine running" roi chay lai start.bat.
echo       Neu Docker bao thieu WSL: mo PowerShell bang quyen Administrator, go: wsl --install, roi khoi dong lai may.
pause
exit /b 1

:LoiTaoEnv
echo [LOI] Khong tao duoc .env tu .env.example. Kiem tra thu muc co bi khoa/chi doc khong.
pause
exit /b 1

:LoiCompose
echo [LOI] docker compose that bai. Kiem tra Docker Desktop dang chay va xem loi phia tren.
echo       Loi "port is already allocated": doi CORE_PORT / DEMO_HOST_PORT / POSTGRES_PORT trong .env.
pause
exit /b 1

:LoiKhongLen
echo.
echo [LOI] He thong chua tra loi sau vai phut. Trang thai container:
docker compose ps
echo.
echo ---- 40 dong log cuoi cua loi AI (core-api) ----
docker compose logs --tail 40 core-api
echo.
echo Goi y:
echo  - Log co "JWT_SIGNING_KEY": mo .env, sua dong JWT_SIGNING_KEY thanh chuoi ngau nhien tu 32 ky tu, chay lai start.bat.
echo  - Log co "password authentication failed": mat khau DB trong .env khac luc tao du lieu.
echo    Chay reset-du-lieu.bat (xoa du lieu demo) roi chay lai start.bat.
echo  - Xem them bang xu ly loi trong docs\huong-dan\HUONG_DAN_CHAY_THU.md
pause
exit /b 1
