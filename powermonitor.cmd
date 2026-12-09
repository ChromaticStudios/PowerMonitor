@echo off
set "PM_CLI=%~dp0powermonitor-cli.exe"
if not exist "%PM_CLI%" set "PM_CLI=%ProgramFiles%\PowerMonitor\powermonitor-cli.exe"

set "PM_EXE=%~dp0PowerMonitor.exe"
if not exist "%PM_EXE%" set "PM_EXE=%~dp0bin\Publish-Desktop\PowerMonitor.exe"
if not exist "%PM_EXE%" set "PM_EXE=%~dp0bin\Release\net10.0-windows10.0.19041.0\win-x64\PowerMonitor.exe"
if not exist "%PM_EXE%" set "PM_EXE=%~dp0bin\Release\net10.0-windows10.0.19041.0\PowerMonitor.exe"
if not exist "%PM_EXE%" set "PM_EXE=%ProgramFiles%\PowerMonitor\PowerMonitor.exe"

if "%~1"=="" (
    start "" "%PM_EXE%"
    exit /b 0
)

if exist "%PM_CLI%" (
    for %%C in (get_watts get-watts watts status all info summary battery bat bateria solar sol weather clima obtain get help -h --help) do (
        if /I "%~1"=="%%C" (
            "%PM_CLI%" %*
            exit /b %ERRORLEVEL%
        )
    )
)

"%PM_EXE%" %*
exit /b %ERRORLEVEL%
