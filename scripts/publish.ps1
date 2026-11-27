param(
    [switch]$SelfContained,
    [string]$OutDir
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $repoRoot 'src\note-overlay\TwinkleStarKnightNoteOverlay.csproj'
$targetOut = if ($OutDir) {
    $OutDir
} elseif ($SelfContained) {
    Join-Path $repoRoot 'dist-sc'
} else {
    Join-Path $repoRoot 'dist'
}

if (Test-Path -LiteralPath $targetOut) {
    Remove-Item -LiteralPath $targetOut -Recurse -Force
}
New-Item -ItemType Directory -Path $targetOut -Force | Out-Null

$selfContainedFlag = if ($SelfContained) { 'true' } else { 'false' }
$pubArgs = @(
    'publish', $proj,
    '-c', 'Release',
    '-r', 'win-x64',
    '--self-contained', $selfContainedFlag,
    '-p:PublishSingleFile=true',
    '-p:DebugType=none',
    '-p:DebugSymbols=false',
    '-o', $targetOut
)

if ($SelfContained) {
    $pubArgs += @(
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true'
    )
}

& dotnet @pubArgs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Get-ChildItem -LiteralPath $targetOut |
    Select-Object Name,
        @{n='SizeKB';e={[math]::Round($_.Length / 1KB, 1)}},
        @{n='SizeMB';e={[math]::Round($_.Length / 1MB, 2)}},
        FullName |
    Format-Table -AutoSize
