[CmdletBinding()]
param(
    [switch]$SkipPublish,
    [string]$IsccPath,
    [string]$SignToolName
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$installerScript = Join-Path $projectRoot 'installer\IDM_UltraV3Pro.iss'

if (-not $SkipPublish) {
    & (Join-Path $PSScriptRoot 'publish.ps1') -Runtime win-x64
    if ($LASTEXITCODE -ne 0) {
        throw "Publish failed with exit code $LASTEXITCODE"
    }
}

$candidates = @(
    $IsccPath,
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -First 1),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }

$compiler = $candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($compiler)) {
    throw 'Inno Setup 6 compiler (ISCC.exe) was not found. Install Inno Setup 6 and retry.'
}

if (-not (Test-Path -LiteralPath $installerScript -PathType Leaf)) {
    throw "Installer script was not found: $installerScript"
}

$arguments = @($installerScript)
$chineseLanguageFile = Join-Path (Split-Path -Parent $compiler) 'Languages\ChineseSimplified.isl'
if (Test-Path -LiteralPath $chineseLanguageFile -PathType Leaf) {
    $arguments = @('/DChineseLanguageAvailable=1') + $arguments
}
else {
    Write-Warning 'ChineseSimplified.isl was not found; standard installer messages will use English.'
}

if (-not [string]::IsNullOrWhiteSpace($SignToolName)) {
    $arguments = @("/DSignToolName=$SignToolName") + $arguments
}

New-Item -ItemType Directory -Path (Join-Path $projectRoot 'artifacts\installer') -Force | Out-Null
& $compiler @arguments
if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup compilation failed with exit code $LASTEXITCODE"
}

$installer = Join-Path $projectRoot 'artifacts\installer\IDM_UltraV3Pro_Setup_3.0.3.exe'
if (-not (Test-Path -LiteralPath $installer -PathType Leaf)) {
    throw "Installer output was not produced: $installer"
}

Write-Host "Installer created at $installer"
