@echo off
set "PM_EXE=%~dp0PowerMonitor.exe"
if not exist "%PM_EXE%" set "PM_EXE=%~dp0bin\Publish\PowerMonitor.exe"
if not exist "%PM_EXE%" set "PM_EXE=%~dp0bin\Release\net10.0-windows10.0.19041.0\PowerMonitor.exe"
if not exist "%PM_EXE%" set "PM_EXE=%ProgramFiles%\PowerMonitor\PowerMonitor.exe"

start /wait /b "" "%PM_EXE%" %*
exit /b %ERRORLEVEL%
