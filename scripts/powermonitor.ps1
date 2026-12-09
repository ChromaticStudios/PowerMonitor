$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$cli = Join-Path $scriptDir "powermonitor-cli.exe"
if (-not (Test-Path $cli)) {
    $cli = Join-Path ${env:ProgramFiles} "PowerMonitor\powermonitor-cli.exe"
}

$exe = Join-Path $scriptDir "PowerMonitor.exe"
if (-not (Test-Path $exe)) {
    $exe = Join-Path $scriptDir "bin\Publish-Desktop\PowerMonitor.exe"
}
if (-not (Test-Path $exe)) {
    $exe = Join-Path $scriptDir "bin\Release\net10.0-windows10.0.19041.0\win-x64\PowerMonitor.exe"
}
if (-not (Test-Path $exe)) {
    $exe = Join-Path $scriptDir "bin\Release\net10.0-windows10.0.19041.0\PowerMonitor.exe"
}
if (-not (Test-Path $exe)) {
    $exe = Join-Path ${env:ProgramFiles} "PowerMonitor\PowerMonitor.exe"
}

if ($args.Count -eq 0) {
    Start-Process -FilePath $exe
} else {
    $cliCmds = @("get_watts","get-watts","watts","status","all","info","summary","battery","bat","bateria","solar","sol","weather","clima","obtain","get","help","-h","--help")
    if ((Test-Path $cli) -and ($cliCmds -contains $args[0].ToLowerInvariant())) {
        & $cli @args
    } else {
        & $exe @args
    }
}