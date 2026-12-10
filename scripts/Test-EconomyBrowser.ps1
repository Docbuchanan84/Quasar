[CmdletBinding()]
param()

. (Join-Path $PSScriptRoot 'Use-DevEnvironment.ps1')
$assembly = Join-Path $quasarRoot 'src/Quasar.Server/bin/Release/net10.0/Quasar.Server.dll'
$dist = Join-Path $quasarRoot 'src/Quasar.Client/dist'
if (!(Test-Path -LiteralPath $assembly) -or !(Test-Path -LiteralPath (Join-Path $dist 'index.html'))) {
    throw 'Run scripts/Verify.ps1 to build the server and client first.'
}

$run = [IO.Directory]::CreateTempSubdirectory('quasar-economy-browser-').FullName
$settings = Join-Path $run 'settings.json'
'{"autosave":{"enabled":false},"saveOnShutdown":false}' | Set-Content -LiteralPath $settings
$saves = Join-Path $run 'saves'
$stdout = Join-Path $run 'host.log'
$stderr = Join-Path $run 'host-error.log'
$session = Split-Path -Leaf $run
$cli = @('--yes', '--package', '@playwright/cli@0.1.23', 'playwright-cli', "-s=$session")
$scenario = Join-Path $PSScriptRoot 'playwright/economy.js'
Write-Host "Disposable economy browser artifacts: $run"

$server = Start-Process -FilePath (Get-Command dotnet).Source -PassThru -WindowStyle Hidden `
    -WorkingDirectory $run -RedirectStandardOutput $stdout -RedirectStandardError $stderr `
    -ArgumentList @(
        ('"{0}"' -f $assembly), '--urls', 'http://127.0.0.1:0',
        '--webroot', ('"{0}"' -f $dist),
        '--Persistence:DataRoot', ('"{0}"' -f $saves),
        '--Persistence:SettingsFile', ('"{0}"' -f $settings)
    )
try {
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    do {
        $line = Select-String -LiteralPath $stdout -Pattern 'Now listening on: (http://127\.0\.0\.1:\d+)' |
            Select-Object -First 1
        if ($line -or $server.HasExited) { break }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    if (!$line) { throw "Disposable host did not start. See $stdout and $stderr." }
    $address = $line.Matches[0].Groups[1].Value
    Invoke-QuasarCommand npx.cmd @cli open $address
    $result = & npx.cmd @cli run-code --filename $scenario
    if ($LASTEXITCODE -or !($result | Select-String -SimpleMatch '"ECONOMY_BROWSER_OK"')) {
        $result | Write-Host
        throw 'Economy browser regression failed.'
    }
    Write-Host 'Economy browser regression passed.'
} finally {
    & npx.cmd @cli close | Out-Null
    if (!$server.HasExited) { $server.Kill() }
    $server.Dispose()
}
