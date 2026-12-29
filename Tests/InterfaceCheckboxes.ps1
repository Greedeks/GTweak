# Run in Windows PowerShell 5.1 after building GTweak (Release).
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
[Runtime.CompilerServices.RuntimeHelpers]::RunModuleConstructor($assembly.ManifestModule.ModuleHandle)
$type = $assembly.GetType('GTweak.Modules.Tweaks.InterfaceTweaks')
$tweaks = [Activator]::CreateInstance($type)
$apply = $type.GetMethod('Apply', 'Instance,NonPublic', $null, [type[]]@([string], [bool]), $null)

# Replace every action before invoking Apply. No Windows settings are changed.
$maps = @{}
foreach ($group in 'checkbox', 'toggle') {
    $map = $type.GetField("_${group}Mappings", 'Instance,NonPublic').GetValue($tweaks)
    $map.Clear()
    $maps[$group] = $map
}

foreach ($group in 'checkbox', 'toggle') {
    $map = $maps[$group]
    $keys = [Enum]::GetValues($map.GetType().GetGenericArguments()[0])
    foreach ($key in $keys) {
        foreach ($state in $true, $false) {
            $result = [Threading.Tasks.TaskCompletionSource[bool]]::new()
            $record = [Delegate]::CreateDelegate([Action[bool]], $result, 'SetResult')
            $map[$key] = [ValueTuple[Func[bool],Action[bool]]]::new($null, $record)
            $apply.Invoke($tweaks, @($key.ToString(), $state))
            $expected = if ($group -eq 'checkbox') { !$state } else { $state }
            if (!$result.Task.Wait(3000) -or $result.Task.Result -ne $expected) {
                throw "$group $key with state $state did not apply $expected"
            }
        }
    }
    "PASS: both states for $($keys.Length) $group mappings."
}
