# Windows PowerShell 5.1 after building Release. Never open a registry hive or invoke WMI.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
$type = $assembly.GetType('GTweak.Modules.Maintenance.SystemRestoreService', $true)
$interval = $type.GetMethod('WithTemporaryInterval', [Reflection.BindingFlags]'Static,NonPublic')
if (!$interval) { throw 'No scoped interval override; creation can discard the existing value.' }

# RegistryKey derives from MarshalByRefObject on .NET Framework. Keep all calls in memory.
Add-Type -TypeDefinition @'
using System;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using Microsoft.Win32;

public sealed class IntervalKey : RealProxy {
    const string Name = "SystemRestorePointCreationFrequency";
    public object Value;
    public RegistryValueKind Kind;
    public IntervalKey() : base(typeof(RegistryKey)) {}
    public override IMessage Invoke(IMessage request) {
        var call = (IMethodCallMessage)request;
        object result = null;
        if (call.ArgCount > 0 && !Name.Equals(call.Args[0])) throw new Exception("Unexpected value name");
        switch (call.MethodName) {
            case "GetType": result = typeof(RegistryKey); break;
            case "GetValueNames": result = Value == null ? new string[0] : new[] { Name }; break;
            case "GetValueKind": result = Kind; break;
            case "GetValue":
                if ((RegistryValueOptions)call.Args[2] != RegistryValueOptions.DoNotExpandEnvironmentNames)
                    throw new Exception("Raw value required");
                result = Value; break;
            case "SetValue": Value = call.Args[1]; Kind = (RegistryValueKind)call.Args[2]; break;
            case "DeleteValue": Value = null; break;
            default: throw new NotSupportedException(call.MethodName);
        }
        return new ReturnMessage(result, null, 0, call.LogicalCallContext, call);
    }
}
'@
foreach ($initial in @($null, 0, 60, [long]900, '%TEMP%')) {
    $key = New-Object IntervalKey
    $key.Value = $initial
    $key.Kind = if ($initial -is [string]) { 'ExpandString' } elseif ($initial -is [long]) { 'QWord' } else { 'DWord' }
    $kind = $key.Kind
    foreach ($case in 'Success','Failure','Exception','Success') {
        $create = [Func[bool]]{
            if (![object]::Equals($key.Value, 0) -or $key.Kind -ne 'DWord') { throw 'Missing temporary DWORD' }
            if ($case -eq 'Exception') { throw 'Simulated WMI exception' }
            return $case -eq 'Success'
        }
        try {
            $result = $interval.Invoke($null, @($key.GetTransparentProxy(), $create))
            if ($case -eq 'Exception' -or $result -ne ($case -eq 'Success')) { throw 'Unexpected result' }
        } catch {
            if ($case -ne 'Exception' -or $_.Exception.GetBaseException().Message -ne 'Simulated WMI exception') { throw }
        }
        if (![object]::Equals($key.Value, $initial) -or ($null -ne $initial -and $key.Kind -ne $kind)) {
            throw "Interval changed: initial=$initial, case=$case"
        }
    }
}
'PASS: missing, zero, custom DWORD, QWORD and unexpanded string on success, failure, exception and retry.'
