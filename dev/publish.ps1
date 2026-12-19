# Publishes self-contained builds (no .NET installation needed on the target machine).
# Usage: dev/publish.ps1 [-Rids win-x64,osx-arm64]
param([string[]]$Rids = @("win-x64", "linux-x64", "osx-arm64", "osx-x64"))
$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")
foreach ($rid in $Rids) {
    Write-Host "== $rid"
    dotnet publish src/MovingMovies.App -c Release -r $rid --self-contained true -o "publish/$rid"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
