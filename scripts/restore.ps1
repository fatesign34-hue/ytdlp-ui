[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$solution = Join-Path $projectRoot 'ytdlp-ui.slnx'
$nugetConfig = Join-Path $projectRoot 'NuGet.config'

& dotnet restore $solution --configfile $nugetConfig --locked-mode
if ($LASTEXITCODE -ne 0) {
    throw "dotnet restore failed with exit code $LASTEXITCODE"
}

Write-Host 'Restore completed.'
