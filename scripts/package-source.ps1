[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version = '3.0.3',
    [string]$FileList
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$outputDirectory = Join-Path $projectRoot 'artifacts\source'
$packagePath = Join-Path $outputDirectory "IDM_UltraV3Pro-$Version-source.zip"
$excludedDirectories = @(
    '.git',
    '.vs',
    'artifacts',
    'bin',
    'obj',
    'publish',
    'WpfApp1',
    'TestResults',
    'test-results',
    'Logs',
    'Temp',
    'Cache',
    'UserData'
)
$excludedExtensions = @('.user', '.suo', '.bak', '.7z', '.db', '.sqlite', '.sqlite3', '.part', '.trx',
    '.partial', '.zip', '.pfx', '.pem', '.key', '.log', '.exe', '.dll', '.pdb', '.snk', '.p12')
$excludedFileNames = @(
    'baseline-audit.md',
    'cookies.txt',
    '_cookies.txt',
    'settings.json',
    'download-history.json',
    'download_history.json',
    'history.json',
    'statistics.json'
)
$excludedNameFragments = @('.broken-backup', '.corrupted.', 'codex-backup-', 'youtube-cookies')

if ($FileList) {
    $paths = Get-Content -LiteralPath $FileList -Encoding utf8
}
else {
    $changes = git -C $projectRoot status --porcelain --untracked-files=no
    if ($LASTEXITCODE -ne 0 -or $changes) {
        throw 'Packaging requires a clean Git checkout or a reviewed -FileList.'
    }
    $paths = git -C $projectRoot -c core.quotePath=false ls-files
    if ($LASTEXITCODE -ne 0) { throw 'Could not enumerate tracked files.' }
}

$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$files = foreach ($relative in $paths) {
    $segments = $relative -split '[\\/]'
    $name = $segments[-1]
    if ([IO.Path]::IsPathRooted($relative) -or $relative.Contains(':') -or
        @($segments | Where-Object { $_ -in @('', '.', '..') -or $_ -in $excludedDirectories }).Count -or
        [IO.Path]::GetExtension($name) -in $excludedExtensions -or $name -in $excludedFileNames -or
        @($excludedNameFragments | Where-Object { $name.Contains($_, [StringComparison]::OrdinalIgnoreCase) }).Count -or
        $name -match '(^\.env($|\.)|cookie.*\.(txt|json)$)' -or !$seen.Add($segments -join '/')) {
        throw "Unexpected source entry: $relative"
    }
    $path = $projectRoot
    foreach ($part in $segments) {
        $path = Join-Path $path $part
        if ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Refusing linked source entry: $relative"
        }
    }
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing source: $relative" }
    [pscustomobject]@{ Path = $path; Entry = 'IDM_UltraV3Pro/' + ($segments -join '/') }
}
if (!$seen.Contains('IDM_UltraV3Pro.csproj') -or !$seen.Contains('Resources/dependencies.json')) {
    throw 'Required source inputs are missing.'
}
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
$archive = [IO.Compression.ZipFile]::Open($packagePath, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $files) {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.Path, $file.Entry) | Out-Null
    }
}
finally {
    $archive.Dispose()
}

Write-Host "Source package created at $packagePath"
