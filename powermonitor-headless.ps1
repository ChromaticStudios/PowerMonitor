$exe = Join-Path $PSScriptRoot "bin\Publish-Headless\PowerMonitor.Headless.exe"
if (-not (Test-Path $exe)) {
    $exe = Join-Path $PSScriptRoot "PowerMonitor.Headless.exe"
}
if (-not (Test-Path $exe)) {
    $exe = Join-Path ${env:ProgramFiles} "PowerMonitor Headless\PowerMonitor.Headless.exe"
}

if ($args.Count -eq 0) {
    & $exe
} else {
    & $exe @args
}
