[CmdletBinding()]
param(
    [ValidateSet('Codex', 'Antigravity')]
    [string[]]$Clients = @('Codex', 'Antigravity'),
    [uri]$LiveUrl
)

. (Join-Path $PSScriptRoot 'Use-DevEnvironment.ps1')
if ($LiveUrl -and (!$LiveUrl.IsAbsoluteUri -or $LiveUrl.Scheme -ne 'https' -or
    !$LiveUrl.IdnHost.EndsWith('.ts.net', [StringComparison]::OrdinalIgnoreCase) -or
    $LiveUrl.AbsolutePath -ne '/' -or $LiveUrl.UserInfo -or $LiveUrl.Query -or $LiveUrl.Fragment)) {
    throw 'Pass the HTTPS origin of your private Tailscale Quasar host, including its port if needed.'
}

$codexCommand = if ('Codex' -in $Clients) { (Get-Command codex).Source }
$agyCommand = if ('Antigravity' -in $Clients) {
    $agyOnPath = Get-Command agy -ErrorAction SilentlyContinue
    if ($agyOnPath) { $agyOnPath.Source }
    else {
        $agyInstalled = Join-Path $env:USERPROFILE '.gemini\bin\agy.exe'
        if (!(Test-Path -LiteralPath $agyInstalled -PathType Leaf)) {
            throw 'Install Antigravity CLI (agy) or add its executable to PATH.'
        }
        $agyInstalled
    }
}
$dotnetCommand = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source

# Publish a new directory so a running agent can finish with the files it opened.
$buildId = [guid]::NewGuid().ToString('N')
$publishRoot = Join-Path $env:LOCALAPPDATA "Quasar\mcp\$buildId"
$assembly = Join-Path $publishRoot 'Quasar.Mcp.dll'
Push-Location $quasarRoot
try {
    Invoke-QuasarCommand dotnet restore src/Quasar.Mcp --locked-mode
    Invoke-QuasarCommand dotnet publish src/Quasar.Mcp --configuration Release --no-restore --output $publishRoot
} finally { Pop-Location }

$connections = [ordered]@{ quasar = @() }
if ($LiveUrl) { $connections['quasar-live'] = @('--live-url', $LiveUrl.AbsoluteUri) }
$skill = Join-Path $quasarRoot '.agents\skills\quasar-playtest\SKILL.md'
foreach ($client in $Clients | Select-Object -Unique) {
    foreach ($name in $connections.Keys) {
        $arguments = $connections[$name]
        if ($client -eq 'Codex') {
            & $codexCommand mcp add $name '--' $dotnetCommand $assembly @arguments | Out-Null
        } else {
            & $agyCommand mcp add '--' $name $dotnetCommand $assembly @arguments | Out-Null
        }
        if ($LASTEXITCODE -ne 0) { throw "Could not register $name with $client (exit code $LASTEXITCODE)." }
    }
    $skillRoot = if ($client -eq 'Codex') { Join-Path $env:USERPROFILE '.agents\skills\quasar-playtest' }
        else { Join-Path $env:USERPROFILE '.gemini\config\skills\quasar-playtest' }
    New-Item -ItemType Directory -Path $skillRoot -Force | Out-Null
    Copy-Item -LiteralPath $skill -Destination (Join-Path $skillRoot 'SKILL.md')
    Write-Host "Installed $($connections.Keys -join ', ') and the quasar-playtest skill for $client."
}
Write-Host "Published $assembly"
Write-Host 'Open a fresh agent session to discover the tools.'
