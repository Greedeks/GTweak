# Windows PowerShell 5.1 after building Release. Never launch the downloaded file.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
$path = (Resolve-Path $Exe).Path
$assembly = [Reflection.Assembly]::LoadFrom($path)
$installer = $assembly.GetType('GTweak.Core.Services.UpdateInstaller', $true)
$install = $installer.GetMethod('InstallAsync', [Reflection.BindingFlags]'Static,NonPublic')
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo($path).ProductVersion -replace '^Build: ', ''
$bytes = [IO.File]::ReadAllBytes($path)
$dir = [IO.Directory]::CreateDirectory((Join-Path $env:TEMP ([guid]::NewGuid().ToString()))).FullName
$target = Join-Path $dir "Update & $([char]0x8BBE).exe"

# File I/O continuations may run outside the PowerShell runspace.
Add-Type -TypeDefinition @'
using System;
using System.Threading;
public class UpdateProbe {
    public int Attempts;
    public bool FailStart;
    public bool Cancel;
    public CancellationTokenSource Stop = new CancellationTokenSource();
    public Action<long, long> Progress { get { return (n, size) => { if (Cancel) Stop.Cancel(); }; } }
    public Action Start { get { return () => { Attempts++; if (FailStart) throw new Exception("Launch failed"); }; } }
}
'@

function Check-Update($case, $status, [byte[]]$body, $expectedVersion = $version) {
    $response = [Net.Http.HttpResponseMessage]::new($status)
    $response.Content = [Net.Http.ByteArrayContent]::new($body)
    if ($case -eq 'Truncated') { $response.Content.Headers.ContentLength = $body.Length + 1 }
    $probe = New-Object UpdateProbe
    $probe.Cancel = $case -eq 'Cancel'
    $probe.FailStart = $case -eq 'Rollback'
    $failed = $false
    try {
        $task = $install.Invoke($null, @($response, [string]$target, [string]$expectedVersion, $probe.Progress, $probe.Start, $probe.Stop.Token))
        try { $null = $task.GetAwaiter().GetResult() }
        catch { $failed = $true; if ($case -eq 'Success') { throw } }
    } finally { $response.Dispose(); $probe.Stop.Dispose() }
    if ($failed -ne ($case -ne 'Success')) { throw "Unexpected result: $case" }
    if ($probe.Attempts -ne [int]($case -in 'Rollback','Success')) { throw "Incorrect restart count: $case" }
    if ($case -eq 'Success') {
        if ((Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $path).Hash) { throw 'Incorrect replacement' }
    } elseif ([IO.File]::ReadAllText($target) -ne 'working') { throw "Original lost: $case" }
    foreach ($file in [IO.Directory]::GetFiles($dir)) {
        if ($file -ne $target -and (!$file.EndsWith('.bak') -or [IO.File]::ReadAllText($file) -ne 'working')) {
            throw "Unexpected file after $case"
        }
    }
}

try {
    [IO.File]::WriteAllText($target, 'working')
    Check-Update NotFound 404 $bytes
    Check-Update NoContent 204 @()
    Check-Update Partial 206 $bytes
    Check-Update Empty 200 @()
    Check-Update Invalid 200 @(1,2,3)
    Check-Update WrongVersion 200 $bytes '0.0.0'
    Check-Update Truncated 200 $bytes
    Check-Update Cancel 200 $bytes
    $lock = [IO.File]::Open($target, 'Open', 'Read', 'Read')
    try { Check-Update Locked 200 $bytes } finally { $lock.Dispose() }
    Check-Update Rollback 200 $bytes
    Check-Update Success 200 $bytes
    'PASS: rejected responses, invalid files, cancellation, locked destination, rollback and retry.'
}
finally { Remove-Item -LiteralPath $dir -Recurse -Force }
