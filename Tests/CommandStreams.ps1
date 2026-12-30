# Windows PowerShell 5.1 after building Release. Use a short-lived, self-terminating test writer.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
$type = $assembly.GetType('GTweak.Modules.Helpers.CommandExecutor', $true)
$read = $type.GetMethod('ReadOutputAsync', [Reflection.BindingFlags]'Static,NonPublic')
$folder = Join-Path $env:TEMP ([guid]::NewGuid().ToString())
$writer = Join-Path $folder 'Pipe writer.exe'
function Run-Writer($mode, $seconds = 10) {
    $info = [Diagnostics.ProcessStartInfo]::new($writer, $mode)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.StandardOutputEncoding = [Text.Encoding]::UTF8
    $info.StandardErrorEncoding = [Text.Encoding]::UTF8
    $task = $read.Invoke($null, @($info, [TimeSpan]::FromSeconds($seconds)))
    $task.GetAwaiter().GetResult()
}
try {
    $null = [IO.Directory]::CreateDirectory($folder)
    Add-Type -OutputAssembly $writer -OutputType ConsoleApplication -TypeDefinition @'
using System;
using System.Threading;
public class PipeWriter {
    public static int Main(string[] args) {
        new Thread(() => { Thread.Sleep(5000); Environment.Exit(9); }) { IsBackground = true }.Start();
        if (args[0] == "Wait") Thread.Sleep(4000);
        if (args[0] == "Fail") return 1;
        if (args[0] == "Large") Console.WriteLine(new string('x', 1048576));
        var buffer = new byte[1048576];
        Console.OpenStandardError().Write(buffer, 0, buffer.Length);
        Console.WriteLine();
        Console.WriteLine("done");
        return 0;
    }
}
'@
    if ((Run-Writer ErrorFirst) -ne 'done') { throw 'Failed to drain stderr' }
    if ((Run-Writer Large) -ne (('x' * 1048576) + "`r`ndone")) { throw 'Large output was lost' }
    if ((Run-Writer Fail) -ne '') { throw 'Unexpected nonzero exit result' }
    try { $null = Run-Writer Wait 1; throw 'Timeout ignored' }
    catch { if ($_.Exception.GetBaseException() -isnot [TimeoutException]) { throw } }
    if ((Run-Writer ErrorFirst) -ne 'done') { throw 'Retry failed' }
    'PASS: large stderr, large stdout, empty lines, nonzero exit, timeout and retry.'
}
finally { if (Test-Path -LiteralPath $folder) { Remove-Item -LiteralPath $folder -Recurse -Force } }
