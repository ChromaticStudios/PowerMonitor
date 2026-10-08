@echo off
set "PM_EXE=%~dp0PowerMonitor.exe"
if not exist "%PM_EXE%" set "PM_EXE=%~dp0bin\Publish-Desktop\PowerMonitor.exe"
if not exist "%PM_EXE%" set "PM_EXE=%~dp0bin\Release\net10.0-windows10.0.19041.0\win-x64\PowerMonitor.exe"
if not exist "%PM_EXE%" set "PM_EXE=%~dp0bin\Release\net10.0-windows10.0.19041.0\PowerMonitor.exe"
if not exist "%PM_EXE%" set "PM_EXE=%ProgramFiles%\PowerMonitor\PowerMonitor.exe"

if "%~1"=="" (
    start "" "%PM_EXE%"
    exit /b 0
)

"%PM_EXE%" %*
exit /b %ERRORLEVEL%
