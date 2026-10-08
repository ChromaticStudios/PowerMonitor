$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $scriptDir "PowerMonitor.exe"
if (-not (Test-Path $exe)) {
    $exe = Join-Path $scriptDir "bin\Publish\PowerMonitor.exe"
}
if (-not (Test-Path $exe)) {
    $exe = Join-Path $scriptDir "bin\Release\net10.0-windows10.0.19041.0\PowerMonitor.exe"
}
if (-not (Test-Path $exe)) {
    $exe = Join-Path ${env:ProgramFiles} "PowerMonitor\PowerMonitor.exe"
}

if ($args.Count -eq 0) {
    & $exe
} else {
    & $exe @args
}