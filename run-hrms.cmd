@echo off
rem Starts the HRMS on this computer and opens it in the default browser.
setlocal
set "URL=http://localhost:5080"
set "APP=%~dp0src\Host\Hrms.WebApi"
set "EXE=%APP%\bin\Debug\net10.0\Hrms.WebApi.exe"

curl.exe -s -f -o nul --max-time 3 %URL%/health && goto open

if not exist "%EXE%" (
  echo The program is not built yet. Run "dotnet build" in this folder first.
  pause
  exit /b 1
)

set "ASPNETCORE_ENVIRONMENT=Development"
set "ASPNETCORE_URLS=%URL%"
start "HRMS" /min /d "%APP%" "%EXE%"

for /l %%i in (1,1,30) do (
  curl.exe -s -f -o nul --max-time 2 %URL%/health && goto open
  ping -n 2 127.0.0.1 >nul
)
echo The HRMS did not start. Look at the minimised HRMS window, and check that SQL Server is running.
pause
exit /b 1

:open
start "" %URL%
