@echo off
cd /d "%~dp0"
dotnet publish src\RF.Assistant -c Release -r win-x64 --self-contained true -p:PublishAot=true -o dist
set "rc=%errorlevel%"
pause
exit /b %rc%
