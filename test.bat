@echo off
cd /d "%~dp0"
dotnet run --project src\RF.Assistant -- selftest
set "rc=%errorlevel%"
pause
exit /b %rc%
