@echo off
set "EXE=%ProgramFiles%\PowerMonitor Headless\PowerMonitor.Headless.exe"
if not exist "%EXE%" set "EXE=%~dp0bin\Publish-Headless\PowerMonitor.Headless.exe"
if not exist "%EXE%" set "EXE=%~dp0PowerMonitor.Headless.exe"

"%EXE%" %*
exit /b %ERRORLEVEL%
