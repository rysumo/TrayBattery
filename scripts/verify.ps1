$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = Split-Path -Parent $PSScriptRoot
$solutionPath = Join-Path $repoRoot 'TrayBattery.sln'

if (-not (Test-Path -LiteralPath $solutionPath)) {
    Write-Error "Solution file not found at '$solutionPath'."
    exit 1
}

Write-Host "[verify] Building $solutionPath (-warnaserror)..." -ForegroundColor Cyan
& dotnet build $solutionPath --nologo -warnaserror
if ($LASTEXITCODE -ne 0) {
    Write-Host "[verify] Build failed with exit code $LASTEXITCODE." -ForegroundColor Red
    exit $LASTEXITCODE
}

Write-Host "[verify] Running tests for $solutionPath (--no-build)..." -ForegroundColor Cyan
& dotnet test $solutionPath --nologo --no-build
if ($LASTEXITCODE -ne 0) {
    Write-Host "[verify] Tests failed with exit code $LASTEXITCODE." -ForegroundColor Red
    exit $LASTEXITCODE
}

Write-Host "[verify] Build and tests passed with zero warnings and zero errors." -ForegroundColor Green
exit 0
