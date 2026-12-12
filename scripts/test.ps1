[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [ValidateRange(1, 100000)]
    [int]$MinimumExpectedTests = 79,
    [switch]$NoRestore,
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$solution = Join-Path $projectRoot 'IDM_UltraV3Pro.slnx'
$testExecutable = Join-Path $projectRoot "artifacts\bin\IDM_UltraV3Pro.Tests\$Configuration\net10.0-windows\IDM_UltraV3Pro.Tests.exe"

$resultDirectory = Join-Path $projectRoot "artifacts\test-results\$Configuration"
New-Item -ItemType Directory -Path $resultDirectory -Force | Out-Null

if (-not $NoBuild) {
    $buildArguments = @(
        'build',
        $solution,
        '--configuration',
        $Configuration,
        '--nologo'
    )

    if ($NoRestore) {
        $buildArguments += '--no-restore'
    }

    & dotnet @buildArguments
    if ($LASTEXITCODE -ne 0) {
        throw "Test build failed with exit code $LASTEXITCODE"
    }
}

if (-not (Test-Path -LiteralPath $testExecutable -PathType Leaf)) {
    throw "Microsoft Testing Platform executable was not found: $testExecutable"
}

& $testExecutable `
    --minimum-expected-tests $MinimumExpectedTests `
    --report-trx `
    --results-directory $resultDirectory
if ($LASTEXITCODE -ne 0) {
    throw "Microsoft Testing Platform failed with exit code $LASTEXITCODE"
}

Write-Host "Tests completed with a minimum expected count of $MinimumExpectedTests."
