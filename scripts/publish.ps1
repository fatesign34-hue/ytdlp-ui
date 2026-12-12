[CmdletBinding()]
param(
    [ValidateSet('win-x64')]
    [string]$Runtime = 'win-x64',
    [switch]$NoRestore
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $projectRoot 'IDM_UltraV3Pro.csproj'
$profile = Join-Path $projectRoot "Properties\PublishProfiles\$Runtime.pubxml"
$publishDirectory = Join-Path $projectRoot "artifacts\publish\$Runtime"

if (-not (Test-Path -LiteralPath $profile -PathType Leaf)) {
    throw "Publish profile was not found: $profile"
}

if (Test-Path -LiteralPath $publishDirectory) {
    $resolvedPublish = [IO.Path]::GetFullPath($publishDirectory)
    if (-not $resolvedPublish.StartsWith($projectRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to clean outside the project root: $resolvedPublish"
    }

    Remove-Item -LiteralPath $resolvedPublish -Recurse -Force
}

$arguments = @(
    'publish',
    $project,
    '--configuration',
    'Release',
    '--runtime',
    $Runtime,
    ('--property:PublishProfile=' + $profile)
)
if ($NoRestore) {
    $arguments += '--no-restore'
}

& dotnet @arguments
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

if (-not (Test-Path -LiteralPath (Join-Path $publishDirectory 'IDM_UltraV3Pro.exe') -PathType Leaf)) {
    throw "Published executable was not produced in $publishDirectory"
}

# Use the runtime packs selected by this restore, not a hard-coded SDK patch.
$assets = Get-Content -Raw -LiteralPath (Join-Path $projectRoot 'artifacts/obj/IDM_UltraV3Pro/project.assets.json') | ConvertFrom-Json -AsHashtable
$packs = $assets.project.frameworks.Values.downloadDependencies
$notices = New-Item -ItemType Directory -Path (Join-Path $publishDirectory 'Notices')
foreach ($framework in 'NETCore', 'WindowsDesktop') {
    $id = "Microsoft.$framework.App.Runtime.$Runtime"
    $pack = @($packs | Where-Object name -eq $id)
    if ($pack.Count -ne 1 -or $pack[0].version -notmatch '^\[([0-9.]+),\s*\1\]$') {
        throw "Unable to identify runtime license for $id"
    }
    $folder = Join-Path $projectRoot "artifacts/packages/$id/$($Matches[1])"
    $license = if ($framework -eq 'NETCore') { 'LICENSE.TXT' } else { 'LICENSE' }
    Copy-Item -LiteralPath (Join-Path $folder $license) -Destination (Join-Path $notices.FullName "$framework-LICENSE.txt")
    if ($framework -eq 'NETCore') {
        Copy-Item -LiteralPath (Join-Path $folder 'THIRD-PARTY-NOTICES.TXT') -Destination $notices.FullName
    }
}
$dotnetRoot = Split-Path -Parent (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
Copy-Item -LiteralPath (Join-Path $dotnetRoot 'ThirdPartyNotices.txt') -Destination (Join-Path $notices.FullName 'DotNet-Distribution-Notices.txt')

Write-Host "Published $Runtime to $publishDirectory"
