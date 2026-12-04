[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [ValidateSet('codex', 'agy')]
    [string]$Agent,

    [Parameter(Mandatory)]
    [ValidatePattern('^[a-z0-9][a-z0-9-]*$')]
    [string]$Task,

    [string]$BaseRef = 'origin/main',

    [string]$Root,

    [switch]$NoFetch
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'Use-DevEnvironment.ps1')

$worktreeRoot = if ($Root) {
    $Root
} elseif ($env:QUASAR_WORKTREE_ROOT) {
    $env:QUASAR_WORKTREE_ROOT
} else {
    Join-Path $env:LOCALAPPDATA 'Quasar\worktrees'
}

$branchName = "$Agent/$Task"
$worktreePath = Join-Path $worktreeRoot "$Agent-$Task"

if (Test-Path -LiteralPath $worktreePath) {
    throw "Worktree path already exists: $worktreePath"
}

Push-Location $quasarRoot
try {
    if (-not $NoFetch) {
        if ($PSCmdlet.ShouldProcess('origin', 'git fetch origin')) {
            Invoke-QuasarCommand git fetch origin
        }
    }

    & git show-ref --verify --quiet "refs/heads/$branchName"
    if ($LASTEXITCODE -eq 0) {
        throw "Local branch already exists: $branchName"
    }

    & git rev-parse --verify --quiet "$BaseRef^{commit}" | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Base ref not found: $BaseRef"
    }

    if ($PSCmdlet.ShouldProcess($worktreePath, "Create worktree on branch $branchName from $BaseRef")) {
        if (-not (Test-Path -LiteralPath $worktreeRoot)) {
            New-Item -ItemType Directory -Path $worktreeRoot -Force | Out-Null
        }
        Invoke-QuasarCommand git worktree add -b $branchName $worktreePath $BaseRef
        Write-Host "Created worktree: $worktreePath"
        Write-Host "Branch: $branchName (from $BaseRef)"
        Write-Host 'Next commands:'
        Write-Host "  Set-Location `"$worktreePath`""
        Write-Host '  pwsh -NoProfile -File .\scripts\Setup.ps1'
        Write-Host '  pwsh -NoProfile -File .\scripts\Verify.ps1'
    }
} finally {
    Pop-Location
}
