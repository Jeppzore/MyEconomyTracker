param([switch]$SkipChecks)
$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location -LiteralPath $repoRoot
$env:DOTNET_CLI_HOME = Join-Path $repoRoot '.artifacts\dotnet-home'
$env:NUGET_PACKAGES = Join-Path $repoRoot '.packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $repoRoot '.artifacts\nuget-http'
$env:NUGET_SCRATCH = Join-Path $repoRoot '.artifacts\nuget-scratch'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if (-not $SkipChecks) {
    dotnet build MyEconomyTracker.sln -c Release -m:1 -nr:false --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    dotnet run --project tests/MyEconomyTracker.Checks -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw 'Checks failed.' }
    dotnet run --project tests/MyEconomyTracker.DesktopChecks -c Release --no-build -- .artifacts/desktop-checks
    if ($LASTEXITCODE -ne 0) { throw 'Desktop checks failed.' }
}
$releaseDirectory = Join-Path $repoRoot 'dist\MyEconomyTracker-win-x64'
if (Test-Path -LiteralPath (Join-Path $releaseDirectory 'Data')) {
    throw 'The release folder contains user data. Move that whole folder to a safe location before publishing again.'
}
dotnet publish src/MyEconomyTracker.App/MyEconomyTracker.App.csproj -c Release -r win-x64 --self-contained true -p:RuntimeFrameworkVersion=10.0.15 -p:PublishSingleFile=false -m:1 -nr:false -o $releaseDirectory --verbosity minimal
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
Copy-Item -LiteralPath (Join-Path $repoRoot 'README.md') -Destination (Join-Path $releaseDirectory 'README.md')
Copy-Item -LiteralPath (Join-Path $repoRoot 'LICENSE') -Destination (Join-Path $releaseDirectory 'LICENSE')
$releaseDocs = Join-Path $releaseDirectory 'docs'
New-Item -ItemType Directory -Path $releaseDocs -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repoRoot 'docs\VALIDATION.md') -Destination (Join-Path $releaseDocs 'VALIDATION.md')
$archivePath = Join-Path $repoRoot 'dist\MyEconomyTracker-win-x64.zip'
Compress-Archive -Path $releaseDirectory -DestinationPath $archivePath -Force
if (-not $SkipChecks) {
    dotnet run --project tests/MyEconomyTracker.DesktopChecks -c Release --no-build -- --portable-smoke $archivePath
    if ($LASTEXITCODE -ne 0) { throw 'Portable launch checks failed.' }
}
Get-Item -LiteralPath $archivePath | Select-Object FullName, Length
