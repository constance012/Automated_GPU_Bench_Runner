<#
.SYNOPSIS
    Builds the release zip: runs the tests, publishes a self-contained single-file GpuBenchRunner.exe, and zips it
    with the example config.

.DESCRIPTION
    Output: artifacts\GpuBenchRunner-v<Version>-win-x64.zip containing
        GpuBenchRunner.exe            (.NET runtime bundled; runs as administrator)
        config\config.example.json
        LICENSE, THIRD-PARTY-NOTICES.txt
    The bench PC's settings (config.local.json, form-history.json) live in %LocalAppData%\GpuBenchRunner and are
    never in the zip, so the runner folder can be replaced or deleted without losing them.

    Test this exact zip before publishing it; the GitHub release must upload this file, not a rebuild.

.EXAMPLE
    .\publish.ps1 -Version 0.1.0
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,

    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$repo = $PSScriptRoot
$artifacts = Join-Path $repo 'artifacts'
$publishDir = Join-Path $artifacts "publish\v$Version"
$zipPath = Join-Path $artifacts "GpuBenchRunner-v$Version-win-x64.zip"

function Invoke-Checked([string]$what, [scriptblock]$command) {
    Write-Host "==> $what" -ForegroundColor Cyan
    & $command
    if ($LASTEXITCODE -ne 0) { throw "$what failed (exit code $LASTEXITCODE)." }
}

if (-not $SkipTests) {
    Invoke-Checked 'Running tests' { dotnet test (Join-Path $repo 'GpuBenchRunner.sln') -c Release --nologo }
}

if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }

Invoke-Checked "Publishing v$Version" {
    dotnet publish (Join-Path $repo 'src\GpuBenchRunner.App\GpuBenchRunner.App.csproj') `
        -c Release -r win-x64 --self-contained true --nologo `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none `
        -p:Version=$Version `
        -o $publishDir
}

# Stage exactly what ships: the exe, the example config and the license files. Anything else in the publish folder (a
# dev machine's config.local.json, history) stays out of the zip.
$stage = Join-Path $artifacts "stage\v$Version"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force (Join-Path $stage 'config') | Out-Null
Copy-Item (Join-Path $publishDir 'GpuBenchRunner.exe') $stage
Copy-Item (Join-Path $repo 'config\config.example.json') (Join-Path $stage 'config')
Copy-Item (Join-Path $repo 'LICENSE'), (Join-Path $repo 'THIRD-PARTY-NOTICES.txt') $stage

if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zipPath
Remove-Item $stage -Recurse -Force

$zip = Get-Item $zipPath
$exeSize = (Get-Item (Join-Path $publishDir 'GpuBenchRunner.exe')).Length
$hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash
Write-Host ''
Write-Host "Built $($zip.FullName)" -ForegroundColor Green
Write-Host ("  zip {0:N1} MB, exe {1:N1} MB" -f ($zip.Length / 1MB), ($exeSize / 1MB))
Write-Host "  SHA256 $hash"
Write-Host "Test this zip on this PC before publishing the v$Version release."
