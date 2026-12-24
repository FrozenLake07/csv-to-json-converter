[CmdletBinding()]
param(
    [switch]$SelfContained
)

$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$project = Join-Path $root 'CsvJsonConverter.csproj'
$outDir = Join-Path $root 'bin\publish'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'dotnet was not found. Install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0 first.'
}

if (Test-Path -LiteralPath $outDir) {
    Remove-Item -LiteralPath $outDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$publishArgs = @(
    'publish', $project,
    '-c', 'Release',
    '-r', 'win-x64',
    '-o', $outDir,
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:DebugType=None',
    '-p:DebugSymbols=false',
    '--nologo',
    '-v:minimal'
)

if ($SelfContained) {
    $publishArgs += @(
        '--self-contained', 'true',
        '-p:EnableCompressionInSingleFile=true'
    )
}
else {
    $publishArgs += @('--self-contained', 'false')
}

Push-Location $root
try {
    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Build failed (dotnet exit code $LASTEXITCODE)."
    }
}
finally {
    Pop-Location
}

$exe = Join-Path $outDir 'CsvToJson.exe'
if (-not (Test-Path -LiteralPath $exe)) {
    throw "Build output was not found: $exe"
}

$sizeMb = [math]::Round((Get-Item -LiteralPath $exe).Length / 1MB, 1)
Write-Host "Built $exe ($sizeMb MB)"
if ($SelfContained) {
    Write-Host 'Self-contained publish: no .NET runtime needs to be installed.'
}
else {
    Write-Host 'Framework-dependent publish: requires the .NET 10 Runtime on the target machine.'
}
