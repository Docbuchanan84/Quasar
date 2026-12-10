@echo off
setlocal
set "controller=%~dp0Manage-HostedApp.ps1"
if not exist "%controller%" set "controller=%LOCALAPPDATA%\Quasar\launcher\Manage-HostedApp.ps1"
if not exist "%controller%" (
    echo Quasar's hosting scripts could not be found.
    pause
    exit /b 1
)
echo.
echo Quasar private hosting
echo   U  Update from GitHub and serve on Tailscale
echo   S  Start the installed build
echo   T  Stop Quasar
echo   R  Restart the installed build
echo   B  Rebuild GitHub main and serve on Tailscale
echo   V  Verify GitHub main
echo   C  Check status
echo   Q  Quit
echo.
choice /C USTRBVCQ /N /T 8 /D U /M "Choose an action [U by default in 8 seconds]: "
set "selected=%ERRORLEVEL%"
if "%selected%"=="8" exit /b 0
if "%selected%"=="7" set "action=Status"
if "%selected%"=="6" set "action=Verify"
if "%selected%"=="5" set "action=Rebuild"
if "%selected%"=="4" set "action=Restart"
if "%selected%"=="3" set "action=Stop"
if "%selected%"=="2" set "action=Start"
if "%selected%"=="1" set "action=Update"
if not defined action exit /b 1
pwsh.exe -NoLogo -NoProfile -File "%controller%" -Action %action%
set "result=%ERRORLEVEL%"
echo.
pause
exit /b %result%
