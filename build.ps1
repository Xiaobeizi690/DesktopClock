$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $root
try {
    Write-Host 'Restoring and building Release...'
    dotnet build -c Release
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    $exe = Join-Path $root 'bin\Release\net48\DesktopClock.exe'
    if (Test-Path -LiteralPath $exe) {
        $f = Get-Item -LiteralPath $exe
        Write-Host ("Build succeeded: {0} ({1:N0} KB)" -f $f.FullName, ($f.Length / 1KB))
        Write-Host 'Copy this exe to any writable folder and run it (Windows 10 1903+ / Windows 11 include .NET Framework 4.8).'
    } else {
        Write-Error "Build finished but output not found: $exe"
    }
} finally {
    Pop-Location
}
