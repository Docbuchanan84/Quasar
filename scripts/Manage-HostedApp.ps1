#Requires -Version 7.4
[CmdletBinding()]
param(
    [ValidateSet('Update', 'Rebuild', 'Start', 'Stop', 'Restart', 'Status', 'Verify')]
    [string]$Action = 'Update',
    [string]$HostRoot = (Join-Path $env:LOCALAPPDATA 'Quasar\host'),
    [string]$DataRoot = $(if ($env:Persistence__DataRoot) { $env:Persistence__DataRoot } else {
        Join-Path $env:LOCALAPPDATA 'Quasar\saves'
    }),
    [ValidateRange(1024, 65535)][int]$LocalPort = 5080
)

$ErrorActionPreference = 'Stop'
$HostRoot = [IO.Path]::GetFullPath($HostRoot)
$DataRoot = [IO.Path]::GetFullPath($DataRoot)
$repository = 'https://github.com/Docbuchanan84/Quasar.git'
$sourceRoot = Join-Path $HostRoot 'source'
$metadataPath = Join-Path $HostRoot 'deployment.json'
. (Join-Path $PSScriptRoot 'Use-DevEnvironment.ps1')
. (Join-Path $PSScriptRoot 'HostedProcess.ps1')

function Get-BuildCommit([string]$AssemblyPath) {
    ((Get-Item -LiteralPath $AssemblyPath).VersionInfo.ProductVersion -split '\+', 2)[1]
}

function Read-Deployment {
    if (Test-Path -LiteralPath $metadataPath) {
        $deployment = Get-Content -LiteralPath $metadataPath -Raw | ConvertFrom-Json
        if ($deployment.localPort -ne $LocalPort) {
            throw "This deployment uses port $($deployment.localPort). Pass its port with -LocalPort."
        }
        return $deployment
    }
}

function Get-LatestSource {
    if (-not (Test-Path -LiteralPath $sourceRoot)) {
        Invoke-QuasarCommand git clone --single-branch --branch main $repository $sourceRoot | Out-Host
    }
    Push-Location -LiteralPath $sourceRoot
    try {
        $origin = Invoke-QuasarCommand git remote get-url origin
        if ($origin -ne $repository) { throw "Unexpected Git origin at $sourceRoot." }
        if (Invoke-QuasarCommand git status --porcelain) {
            throw "Local changes at $sourceRoot must be resolved before updating."
        }
        Invoke-QuasarCommand git fetch origin main | Out-Host
        $commit = Invoke-QuasarCommand git rev-parse FETCH_HEAD
        Invoke-QuasarCommand git switch --detach $commit | Out-Host
        return $commit
    } finally {
        Pop-Location
    }
}

function Wait-Quasar([int]$Port, $Process, [string]$LogDirectory) {
    $url = "http://127.0.0.1:$Port"
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt 35 -and -not $Process.HasExited) {
        try {
            $health = Invoke-RestMethod "$url/api/health" -TimeoutSec 2
            if ($health.application -eq 'Quasar' -and $health.status -eq 'ready') {
                if ((Get-QuasarListener $Port).ProcessId -ne $Process.Id) {
                    throw "A different process owns port $Port."
                }
                return
            }
        } catch {
            if ($_.Exception -isnot [System.Net.Http.HttpRequestException] -and
                $_.Exception -isnot [System.Threading.Tasks.TaskCanceledException]) { throw }
        }
        Start-Sleep -Milliseconds 250
    }
    throw "Quasar did not become ready at $url. See $LogDirectory\managed.log and managed.error.log."
}

function Start-ActiveRelease($Deployment) {
    if (-not $Deployment) { throw 'No published release. Run Update first.' }
    $listener = Get-QuasarListener $LocalPort
    if ($listener) {
        Assert-QuasarListener $listener
        if ($listener.CommandLine.IndexOf($Deployment.assemblyPath, [StringComparison]::OrdinalIgnoreCase) -lt 0) {
            throw 'A different Quasar release is running. Use Restart to switch to the selected release.'
        }
        return
    }
    $process = Start-QuasarProcess $Deployment $LocalPort $DataRoot $HostRoot
    try {
        Wait-Quasar $LocalPort $process $HostRoot
    } catch {
        Stop-QuasarProcess $process
        throw
    }
}

function Stop-ActiveRelease {
    $listener = Get-QuasarListener $LocalPort
    if ($listener) {
        Assert-QuasarListener $listener
        Stop-QuasarProcess (Get-Process -Id $listener.ProcessId)
    }
}

function Show-HostedStatus($Deployment) {
    $listener = Get-QuasarListener $LocalPort
    if (-not $listener) {
        Write-Host "Quasar is stopped (port $LocalPort)."
        return
    }
    Assert-QuasarListener $listener
    $baseUrl = "http://127.0.0.1:$LocalPort"
    $health = Invoke-RestMethod "$baseUrl/api/health" -TimeoutSec 6
    if ($health.application -ne 'Quasar' -or $health.status -ne 'ready') { throw "Quasar is not ready at $baseUrl." }
    Write-Host "Quasar ready at $baseUrl (PID $($listener.ProcessId))."
    if ($Deployment -and $listener.CommandLine.IndexOf($Deployment.assemblyPath, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
        Write-Host "Build $(Get-BuildCommit $Deployment.assemblyPath)"
    }
    if ($LocalPort -ne 5080) { return }

    $serve = & tailscale serve status --json
    if ($LASTEXITCODE -ne 0) { throw 'Could not read Tailscale Serve status.' }
    $routes = $serve | ConvertFrom-Json -AsHashtable
    $route = @($routes.Web.Keys) | Where-Object {
        $_ -and $_.EndsWith(':9443') -and $routes.Web[$_].Handlers['/'].Proxy -eq $baseUrl
    } | Select-Object -First 1
    if (-not $route -or ($routes.AllowFunnel -and $routes.AllowFunnel[$route])) {
        throw 'Expected a private Tailscale Serve route from HTTPS 9443 to Quasar on port 5080.'
    }
    $phoneUrl = "https://$route"
    $phoneHealth = Invoke-RestMethod "$phoneUrl/api/health" -TimeoutSec 12
    if ($phoneHealth.application -ne 'Quasar' -or $phoneHealth.status -ne 'ready') {
        throw "Quasar is not ready over Tailscale at $phoneUrl."
    }
    Write-Host "Phone: $phoneUrl"
}

function Get-SaveHashes([string]$Root) {
    $hashes = @{}
    if (Test-Path -LiteralPath $Root) {
        foreach ($file in Get-ChildItem -LiteralPath $Root -Force -File -Recurse) {
            $relative = [IO.Path]::GetRelativePath($Root, $file.FullName)
            $hashes[$relative] = (Get-FileHash -LiteralPath $file.FullName).Hash
        }
    }
    return $hashes
}

function Test-SaveHashes($Expected, [string]$Root) {
    $actual = Get-SaveHashes $Root
    if ($actual.Count -ne $Expected.Count) { return $false }
    foreach ($file in $Expected.Keys) {
        if ($actual[$file] -ne $Expected[$file]) { return $false }
    }
    return $true
}

function Test-PreparedRelease($Deployment, [string]$Backup) {
    $copy = Join-Path $Backup 'preflight'
    Copy-Item -LiteralPath (Join-Path $Backup 'saves') -Destination $copy -Recurse -Force
    $allocated = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $allocated.Start()
    $port = $allocated.LocalEndpoint.Port
    $allocated.Stop()
    $url = "http://127.0.0.1:$port"
    $process = Start-QuasarProcess $Deployment $port $copy $Backup
    try {
        Wait-Quasar $port $process $Backup
        $page = Invoke-WebRequest "$url/" -TimeoutSec 10
        $asset = [regex]::Match($page.Content, '<script\b[^>]*\bsrc="(/assets/[^"]+)"')
        if (-not $asset.Success) { throw 'The published page does not reference a built JavaScript entry point.' }
        $null = Invoke-WebRequest "$url$($asset.Groups[1].Value)" -TimeoutSec 15
        $shell = Invoke-RestMethod "$url/api/shell/state" -TimeoutSec 20
        $target = $shell.continueTarget
        if (-not $target.available -and @($shell.storedCampaigns).Count -gt 0) {
            throw "No saved campaign could be opened by the prepared release. $($target.reason)"
        }
        if ($target.available) {
            $session = $shell.($target.family)
            $saved = $shell.storedCampaigns | Where-Object id -EQ $target.campaignId
            if ($target.mode -eq 'load-checkpoint') {
                $endpoint = if ($target.family -eq 'seeded') { '/api/universe/campaigns/load' } else { '/api/campaigns/continue' }
                $body = @{
                    instanceId = $session.instanceId
                    revision = $session.revision
                    campaignId = $target.campaignId
                } | ConvertTo-Json -Compress
                $session = Invoke-RestMethod "$url$endpoint" -Method Post -Headers @{ Origin = $url } -ContentType 'application/json' -Body $body -TimeoutSec 35
            }
            $sequence = $session.campaign.headSequence
            if ($target.family -eq 'legacy') {
                $sequence = (Invoke-RestMethod "$url/api/campaigns/status" -TimeoutSec 10).lastCheckpoint.sequence
            }
            if ($session.campaign.id -ne $target.campaignId -or $session.running -or $session.dirty -or
                ($saved.headSequence -and $sequence -ne $saved.headSequence)) {
                throw "The prepared release did not recover the expected paused checkpoint for $($target.displayName)."
            }
            Write-Host "Verified a copy of $($target.displayName), checkpoint $sequence."
        }
    } finally {
        Stop-QuasarProcess $process
    }
    # The copy is disposable. The sibling verified backup is retained.
    $expectedCopy = [IO.Path]::GetFullPath((Join-Path $Backup 'preflight'))
    if ((Resolve-Path -LiteralPath $copy).ProviderPath -eq $expectedCopy) {
        Remove-Item -LiteralPath $expectedCopy -Recurse -Force
    }
}

function Update-HostedRelease($Previous, [string]$Commit) {
    if ($Action -ne 'Rebuild' -and $Previous -and (Test-Path -LiteralPath $Previous.assemblyPath) -and
        (Get-BuildCommit $Previous.assemblyPath) -eq $Commit) {
        Write-Host 'The selected release already matches GitHub main.'
        Start-ActiveRelease $Previous
        return $Previous
    }

    $publish = @{
        SourceRoot = $sourceRoot
        HostRoot = $HostRoot
        LocalPort = $LocalPort
        PrepareOnly = $true
    }
    $next = & (Join-Path $PSScriptRoot 'Publish-HostedApp.ps1') @publish
    if ($next.sourceCommit -ne $Commit) { throw "The prepared assembly does not match GitHub commit $Commit." }

    Stop-ActiveRelease
    $backup = Join-Path $HostRoot ('backups\' + (Split-Path -Leaf $next.publishDirectory))
    $expected = $null
    $openedLiveSaves = $false
    try {
        New-Item -ItemType Directory -Path $backup -Force | Out-Null
        if ($Previous) { Copy-Item -LiteralPath $metadataPath -Destination $backup }
        $expected = Get-SaveHashes $DataRoot
        $backupSaves = Join-Path $backup 'saves'
        if (Test-Path -LiteralPath $DataRoot) {
            Copy-Item -LiteralPath $DataRoot -Destination $backupSaves -Recurse -Force
        } else {
            New-Item -ItemType Directory -Path $backupSaves | Out-Null
        }
        if (-not (Test-SaveHashes $expected $backupSaves)) { throw "Campaign backup verification failed at $backup." }
        Test-PreparedRelease $next $backup
        $openedLiveSaves = $true
        Start-ActiveRelease $next
        $temporaryMetadata = "$metadataPath.new"
        $next | ConvertTo-Json | Set-Content -LiteralPath $temporaryMetadata -Encoding utf8
        [IO.File]::Move($temporaryMetadata, $metadataPath, $true)
        Write-Host "Campaign backup: $backup"
    } catch {
        $failure = $_
        if ($openedLiveSaves) { Stop-ActiveRelease }
        if ($Previous -and (-not $openedLiveSaves -or (Test-SaveHashes $expected $DataRoot))) {
            Start-ActiveRelease $Previous
            Write-Host 'Restarted the previous published release.'
        }
        throw "Update failed. Backup and preflight location: $backup. $failure"
    }
    return $next
}

if ($HostRoot.StartsWith($DataRoot.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) -or $HostRoot -eq $DataRoot) {
    throw 'The save directory cannot contain the host directory.'
}
New-Item -ItemType Directory -Path $HostRoot -Force | Out-Null
if ($Action -eq 'Status') {
    Show-HostedStatus (Read-Deployment)
    return
}
try {
    $operationLock = [IO.File]::Open((Join-Path $HostRoot 'launcher.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
} catch [IO.IOException] {
    throw "Another launcher operation is active, or the lock file is inaccessible at $HostRoot."
}
try {
    $deployment = Read-Deployment
    switch ($Action) {
        'Stop' { Stop-ActiveRelease }
        'Start' { Start-ActiveRelease $deployment }
        'Restart' {
            if (-not $deployment) { throw 'No published release. Run Update first.' }
            Stop-ActiveRelease
            Start-ActiveRelease $deployment
        }
        'Verify' {
            $commit = Get-LatestSource
            Write-Host "Verifying GitHub main at $commit"
            & (Join-Path $sourceRoot 'scripts\Setup.ps1')
            & (Join-Path $sourceRoot 'scripts\Verify.ps1')
            return
        }
        default { $deployment = Update-HostedRelease $deployment (Get-LatestSource) }
    }
    Show-HostedStatus $deployment
} finally {
    $operationLock.Dispose()
}
