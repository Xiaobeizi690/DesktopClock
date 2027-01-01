$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $root
try {
    Write-Host "正在还原依赖并构建 Release..."
    dotnet build -c Release
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    $exe = Join-Path $root 'bin\Release\net48\DesktopClock.exe'
    if (Test-Path -LiteralPath $exe) {
        $f = Get-Item -LiteralPath $exe
        Write-Host ("构建成功: {0} ({1:N0} KB)" -f $f.FullName, ($f.Length / 1KB))
        Write-Host "可直接复制该 exe 到任意可写目录运行（Windows 10 1903+ / Windows 11 自带 .NET Framework 4.8）。"
    } else {
        Write-Error "构建完成但未找到产物: $exe"
    }
} finally {
    Pop-Location
}
