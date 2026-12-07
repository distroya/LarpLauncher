@echo off
setlocal
cd /d "%~dp0"
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
if errorlevel 1 exit /b %errorlevel%
copy /y "Assets\background.jpg" "publish\background.jpg" >nul
copy /y "Assets\larp.ico" "publish\larp.ico" >nul
echo.
echo Launcher gerado em: %~dp0publish\LarpLauncher.exe
pause