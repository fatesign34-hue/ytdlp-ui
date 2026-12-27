[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version = '3.1.0',
    [string]$FileList
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$outputDirectory = Join-Path $projectRoot 'artifacts\source'
$packagePath = Join-Path $outputDirectory "ytdlp-ui-$Version-source.zip"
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
[string[]]$orderedPaths = @($paths | ForEach-Object { $_.Replace('\', '/') })
[Array]::Sort($orderedPaths, [StringComparer]::Ordinal)
$files = foreach ($relative in $orderedPaths) {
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
    [pscustomobject]@{ Path = $path; Entry = 'ytdlp-ui/' + ($segments -join '/') }
}
if (!$seen.Contains('ytdlp-ui.csproj') -or !$seen.Contains('ytdlp-ui.slnx') -or !$seen.Contains('Resources/dependencies.json')) {
    throw 'Required source inputs are missing.'
}
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
$archive = [IO.Compression.ZipFile]::Open($packagePath, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $files) {
        # Use fixed ZIP metadata rather than timestamps/attributes from the local checkout.
        $entry = $archive.CreateEntry($file.Entry, [IO.Compression.CompressionLevel]::Optimal)
        $entry.LastWriteTime = [DateTimeOffset]::new(1980, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
        $source = [IO.File]::OpenRead($file.Path)
        try {
            $destination = $entry.Open()
            try { $source.CopyTo($destination) }
            finally { $destination.Dispose() }
        }
        finally { $source.Dispose() }
    }
}
finally {
    $archive.Dispose()
}

Write-Host "Source package created at $packagePath"
