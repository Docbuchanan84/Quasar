[CmdletBinding()]
param([Parameter(Mandatory)][int]$TargetId)

$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class QuasarConsoleSignal
{
    [DllImport("kernel32.dll")] public static extern bool FreeConsole();
    [DllImport("kernel32.dll")] public static extern bool AttachConsole(uint processId);
    [DllImport("kernel32.dll")] public static extern uint GetConsoleProcessList(uint[] processList, uint capacity);
    [DllImport("kernel32.dll")] public static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);
    [DllImport("kernel32.dll")] public static extern bool GenerateConsoleCtrlEvent(uint signal, uint group);
}
'@

$null = [QuasarConsoleSignal]::FreeConsole()
if (-not [QuasarConsoleSignal]::AttachConsole($TargetId)) { exit 1 }
try {
    $members = [uint32[]]::new(3)
    # Only signal a console occupied by the server and this helper.
    if ([QuasarConsoleSignal]::GetConsoleProcessList($members, $members.Length) -ne 2 -or
        $members -notcontains $PID -or $members -notcontains $TargetId) { exit 1 }
    if (-not [QuasarConsoleSignal]::SetConsoleCtrlHandler([IntPtr]::Zero, $true) -or
        -not [QuasarConsoleSignal]::GenerateConsoleCtrlEvent(0, 0)) { exit 1 }
    exit 0
} finally {
    $null = [QuasarConsoleSignal]::FreeConsole()
}
