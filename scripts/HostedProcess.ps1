# Broadcast Ctrl+C only within a dedicated server console so ASP.NET Core saves on shutdown.
function Get-QuasarListener([int]$Port) {
    $listener = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($listener) {
        Get-CimInstance Win32_Process -Filter "ProcessId = $($listener.OwningProcess)"
    }
}

function Assert-QuasarListener($Listener) {
    $releasePrefix = [regex]::Escape((Join-Path $HostRoot 'releases') + '\')
    $assemblyPattern = '"{0}[^"]+\\Quasar\.Server\.dll"|{0}\S+\\Quasar\.Server\.dll(?=\s|$)' -f $releasePrefix
    if ($Listener.Name -ne 'dotnet.exe' -or $Listener.CommandLine -notmatch $assemblyPattern) {
        throw "The port is owned by an unexpected process (PID $($Listener.ProcessId))."
    }
}

function Start-QuasarProcess($Deployment, [int]$Port, [string]$CampaignRoot, [string]$LogDirectory) {
    if (Get-QuasarListener $Port) { throw "Port $Port is already listening." }
    $log = Join-Path $LogDirectory 'managed.log'
    $errors = Join-Path $LogDirectory 'managed.error.log'
    foreach ($file in $log, $errors) {
        if (Test-Path -LiteralPath $file) { Move-Item -LiteralPath $file -Destination "$file.previous" -Force }
    }
    $environment = @{
        ASPNETCORE_ENVIRONMENT = 'Production'
        DOTNET_ENVIRONMENT = 'Production'
        DOTNET_ROOT = Split-Path -Parent $Deployment.dotnetPath
        Persistence__DataRoot = $CampaignRoot
        Logging__LogLevel__Default = 'Warning'
        'Logging__LogLevel__Microsoft.Hosting.Lifetime' = 'Information'
    }
    $start = @{
        FilePath = $Deployment.dotnetPath
        ArgumentList = '"{0}" --urls http://127.0.0.1:{1}' -f $Deployment.assemblyPath, $Port
        WorkingDirectory = $Deployment.publishDirectory
        Environment = $environment
        WindowStyle = 'Hidden'
        RedirectStandardOutput = $log
        RedirectStandardError = $errors
        PassThru = $true
    }
    Start-Process @start
}

function Stop-QuasarProcess($Process) {
    if (-not $Process -or $Process.HasExited) { return }
    & (Join-Path $PSHOME 'pwsh.exe') -NoLogo -NoProfile -File (Join-Path $PSScriptRoot 'Send-HostedStop.ps1') -TargetId $Process.Id
    if ($LASTEXITCODE -ne 0) {
        throw "Could not signal Quasar (PID $($Process.Id)). If it runs in a foreground window, press Ctrl+C there."
    }
    if (-not $Process.WaitForExit(35000)) {
        throw "Quasar did not finish shutting down (PID $($Process.Id)). Check the host logs."
    }
}
