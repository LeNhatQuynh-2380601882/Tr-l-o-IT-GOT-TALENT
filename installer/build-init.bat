@echo off
rem build-init.bat - build installer\bin\init.exe neu chua co hoac da cu hon ma nguon src\InitTool.
rem Uu tien .NET SDK 8+ co san tren may; neu khong co thi build bang Docker (image dotnet/sdk:8.0).
rem Tham so "nopause": khong pause khi loi (dung khi file khac goi).
rem (Chu thich va thong bao de ASCII khong dau de cmd khong loi bang ma.)
setlocal
chcp 65001 >nul
for %%I in ("%~dp0..") do set "REPO=%%~fI"
set "INIT_EXE=%REPO%\installer\bin\init.exe"
set "SRC_DIR=%REPO%\src\InitTool"
set "KHONG_PAUSE="
if /i "%~1"=="nopause" set "KHONG_PAUSE=1"

if not exist "%INIT_EXE%" goto CanBuild

rem init.exe da co: cu hon file moi nhat trong src\InitTool (bo qua bin, obj) thi build lai
powershell -NoProfile -ExecutionPolicy Bypass -Command "$e=Get-Item -LiteralPath $env:INIT_EXE; $n=Get-ChildItem -LiteralPath $env:SRC_DIR -Recurse -File | Where-Object { $_.FullName.Substring($env:SRC_DIR.Length) -notmatch '\\(bin|obj)\\' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1; if ($n -and $n.LastWriteTime -gt $e.LastWriteTime) { exit 1 } else { exit 0 }"
if errorlevel 1 goto CanBuild
echo [OK] init.exe da co
exit /b 0

:CanBuild
echo Dang build init.exe (lan dau co the mat vai phut)...
where dotnet >nul 2>nul
if errorlevel 1 goto ThuDocker
dotnet --list-sdks 2>nul | findstr /r /c:"^[89]\." /c:"^[1-9][0-9]\." >nul
if errorlevel 1 goto ThuDocker

echo Dung .NET SDK tren may.
dotnet publish "%SRC_DIR%\InitTool.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o "%REPO%\installer\bin"
if errorlevel 1 goto LoiBuild
goto XongBuild

:ThuDocker
where docker >nul 2>nul
if errorlevel 1 goto LoiKhongCoCongCu
docker info >nul 2>nul
if errorlevel 1 goto LoiKhongCoCongCu

echo Dung Docker (mcr.microsoft.com/dotnet/sdk:8.0).
docker run --rm -v "%REPO%:/src" -w /src mcr.microsoft.com/dotnet/sdk:8.0 dotnet publish src/InitTool/InitTool.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o installer/bin
if errorlevel 1 goto LoiBuild

:XongBuild
if not exist "%INIT_EXE%" goto LoiBuild
echo [OK] Da build installer\bin\init.exe
exit /b 0

:LoiKhongCoCongCu
echo [LOI] Khong co cong cu de build init.exe.
echo       Cai .NET 8 SDK (https://dotnet.microsoft.com/download/dotnet/8.0) hoac mo Docker Desktop roi chay lai.
if not defined KHONG_PAUSE pause
exit /b 1

:LoiBuild
echo [LOI] Build init.exe that bai. Xem loi phia tren.
echo       Kiem tra mang (can tai goi NuGet) va Docker Desktop neu dang dung Docker.
if not defined KHONG_PAUSE pause
exit /b 1
