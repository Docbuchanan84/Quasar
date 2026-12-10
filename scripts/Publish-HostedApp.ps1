[CmdletBinding()]
param(
    [ValidateRange(1024, 65535)][int]$LocalPort = 5080,
    [string]$SourceRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$HostRoot = (Join-Path $env:LOCALAPPDATA 'Quasar\host'),
    [switch]$PrepareOnly
)

. (Join-Path $PSScriptRoot 'Use-DevEnvironment.ps1')
$releaseName = '{0}-{1}' -f (Get-Date -Format 'yyyyMMdd-HHmmss'), ([guid]::NewGuid().ToString('N').Substring(0, 8))
$release = Join-Path $HostRoot "releases\$releaseName"
Push-Location -LiteralPath $SourceRoot
try {
    Push-Location 'src/Quasar.Client'
    try {
        Invoke-QuasarCommand npm.cmd ci | Out-Host
        Invoke-QuasarCommand npm.cmd run build | Out-Host
    } finally { Pop-Location }
    Invoke-QuasarCommand dotnet restore Quasar.slnx --locked-mode | Out-Host
    Invoke-QuasarCommand dotnet publish src/Quasar.Server/Quasar.Server.csproj --no-restore --configuration Release --output $release | Out-Host
    $webRoot = Join-Path $release 'wwwroot'
    New-Item -ItemType Directory -Path $webRoot -Force | Out-Null
    Copy-Item -Path 'src/Quasar.Client/dist/*' -Destination $webRoot -Recurse
    $assembly = Join-Path $release 'Quasar.Server.dll'
    $productVersion = (Get-Item -LiteralPath $assembly).VersionInfo.ProductVersion
    $deployment = [ordered]@{
        publishDirectory = $release
        assemblyPath = $assembly
        dotnetPath = (Get-Command dotnet).Source
        localPort = $LocalPort
        publishedAtUtc = [DateTimeOffset]::UtcNow.ToString('o')
        sourceCommit = ($productVersion -split '\+', 2)[1]
    }
    if ($PrepareOnly) {
        return [pscustomobject]$deployment
    }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Run-HostedApp.ps1') -Destination (Join-Path $HostRoot 'Run-HostedApp.ps1') -Force
    $deployment | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $HostRoot 'deployment.json') -Encoding utf8
    Write-Host "Published Quasar to $release"
    Write-Host 'Stop the previous host if running, then run .\scripts\Start-HostedApp.ps1. Keep that terminal open.'
} finally { Pop-Location }
