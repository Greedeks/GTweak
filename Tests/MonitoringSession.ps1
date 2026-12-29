# Windows PowerShell 5.1 -STA after building Release. Controlled tasks, no network or WMI.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
[Runtime.CompilerServices.RuntimeHelpers]::RunModuleConstructor($assembly.ManifestModule.ModuleHandle)
$type = $assembly.GetType('GTweak.View.DataSystemView+MonitorSession', $true)
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
Add-Type -TypeDefinition @'
using System;
using System.Threading;
using System.Threading.Tasks;
public class MonitorProbe {
    public int Samples, Updates, Requests;
    public TaskCompletionSource<bool> Network = new TaskCompletionSource<bool>();
    public Task Local = Task.CompletedTask;
    public Func<Task> Sample { get { return () => { Interlocked.Increment(ref Samples); return Local; }; } }
    public Func<Task> Lookup { get { return () => { Interlocked.Increment(ref Requests); return Network.Task; }; } }
    public Action Refresh { get { return () => Interlocked.Increment(ref Updates); } }
}
'@
$probe = New-Object MonitorProbe
$session = $type.GetConstructors($flags)[0].Invoke(@($probe.Sample,$probe.Lookup,$probe.Refresh))
$tick = $type.GetMethod('Tick',$flags)
function Tick([int]$second) { $tick.Invoke($session, @([TimeSpan]::FromSeconds($second))) }
function Wait-Until([scriptblock]$ready) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while (!(& $ready)) {
        if ($clock.ElapsedMilliseconds -gt 3000) { throw "Timed out: $ready" }
        [Threading.Thread]::Sleep(5)
    }
}
function Local-Task { $type.GetField('_sampling',$flags).GetValue($session) }
function Network-Task { $type.GetField('_lookupTask',[Reflection.BindingFlags]'Static,NonPublic').GetValue($null) }
foreach ($second in 0..8) {
    Tick $second
    Wait-Until { (Local-Task).IsCompleted }
}
Wait-Until { $probe.Requests -eq 1 }
if ($probe.Samples -ne 5 -or $probe.Updates -ne 5) { throw 'IP lookup blocked the hardware refresh' }
$probe.Network.SetResult($true)
Wait-Until { (Network-Task).IsCompleted }
$pending = [Threading.Tasks.TaskCompletionSource[bool]]::new()
$probe.Local = $pending.Task
Tick 10
Wait-Until { $probe.Samples -eq 6 -and $probe.Requests -eq 2 }
Tick 12
$type.GetMethod('Stop',$flags).Invoke($session,$null)
Tick 20
$pending.SetResult($true)
Wait-Until { (Local-Task).IsCompleted -and (Network-Task).IsCompleted }
if ($probe.Samples -ne 6 -or $probe.Updates -ne 5 -or $probe.Requests -ne 2) { throw 'Overlapping or stale refresh' }
'PASS: hardware refreshes continue, busy ticks are skipped and stopping discards late results.'
