[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [ValidateRange(1, 100000)]
    [int]$MinimumExpectedTests = 179,
    [switch]$NoRestore,
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$solution = Join-Path $projectRoot 'IDM_UltraV3Pro.slnx'
$testExecutable = Join-Path $projectRoot "artifacts\bin\IDM_UltraV3Pro.Tests\$Configuration\net10.0-windows\IDM_UltraV3Pro.Tests.exe"

$runId = [Guid]::NewGuid().ToString('N')
$resultDirectory = Join-Path $projectRoot "artifacts\test-results\$Configuration\$runId"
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

$reports = @(Get-ChildItem -LiteralPath $resultDirectory -File -Filter '*.trx')
if ($reports.Count -ne 1) { throw 'Expected exactly one fresh test report.' }
[xml]$report = Get-Content -Raw -LiteralPath $reports[0].FullName
$counts = $report.TestRun.ResultSummary.Counters
if ([int]$counts.total -lt $MinimumExpectedTests -or [int]$counts.passed -ne [int]$counts.total -or
    [int]$counts.failed -ne 0 -or [int]$counts.notExecuted -ne 0) {
    throw "Not all discovered tests passed. See $($reports[0].FullName)"
}
Write-Host "Verified $($counts.passed)/$($counts.total) tests in $($reports[0].FullName)."
