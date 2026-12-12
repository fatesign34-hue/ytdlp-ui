[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$targets = @(
    (Join-Path $projectRoot 'artifacts'),
    (Join-Path $projectRoot 'bin'),
    (Join-Path $projectRoot 'obj'),
    (Join-Path $projectRoot '.vs')
)

foreach ($target in $targets) {
    $fullTarget = [IO.Path]::GetFullPath($target)
    if (-not $fullTarget.StartsWith($projectRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to clean outside the project root: $fullTarget"
    }

    if (Test-Path -LiteralPath $fullTarget) {
        if ($PSCmdlet.ShouldProcess($fullTarget, 'Remove generated content')) {
            Remove-Item -LiteralPath $fullTarget -Recurse -Force
            Write-Host "Removed $fullTarget"
        }
    }
}

Write-Host 'Clean completed.'
