$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$project = Join-Path $root 'tests\ConverterTests.csproj'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'dotnet was not found. Install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0 first.'
}

$dataDir = Join-Path $root ('.test-output\' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $dataDir | Out-Null

$oldTemp = $env:TEMP
$oldTmp = $env:TMP
$env:TEMP = $dataDir
$env:TMP = $dataDir

Push-Location $root
try {
    & dotnet run --project $project -c Release -- $dataDir
    if ($LASTEXITCODE -ne 0) {
        throw "Tests failed (exit code $LASTEXITCODE)."
    }
}
finally {
    Pop-Location
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
    if (Test-Path -LiteralPath $dataDir) {
        Remove-Item -LiteralPath $dataDir -Recurse -Force
    }
}
