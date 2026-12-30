# Windows PowerShell 5.1 after building Release. No WMI queries or tweaks.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
[Runtime.CompilerServices.RuntimeHelpers]::RunModuleConstructor($assembly.ManifestModule.ModuleHandle)
$os = $assembly.GetType('GTweak.Modules.Configuration.HardwareData').GetProperty('OS',[Reflection.BindingFlags]'Static,NonPublic').GetValue($null)
$type = $assembly.GetType('GTweak.Core.ViewModel.InterfaceViewModel')
$model = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($type)
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$build = $os.GetType().GetProperty('Build', $flags)
$revision = $os.GetType().GetProperty('Revision', $flags)
$compare = $os.GetType().GetMethod('CompareBuild', $flags)
$os.GetType().GetProperty('Name', $flags).SetValue($os, 'Windows 11 Pro')
function Set-Build([int]$b, [int]$r) {
    if ($revision) {
        $build.SetValue($os, $b)
        $revision.SetValue($os, $r)
    } else {
        $build.SetValue($os, [decimal]::Parse("$b.$r", [cultureinfo]::InvariantCulture))
    }
}
function Check-Visibility($property, [int]$minimum, [int]$ubr) {
    foreach ($pair in @(@(($minimum-1),10000), @($minimum,500), @($minimum,($ubr-1)),
        @($minimum,$ubr), @($minimum,10000), @(($minimum+1),0))) {
        $b, $r = $pair
        Set-Build $b $r
        $expected = $b -gt $minimum -or ($b -eq $minimum -and $r -ge $ubr)
        $visible = $type.GetProperty($property).GetValue($model).ToString() -eq 'Visible'
        if ($visible -ne $expected) { throw "$property on $b.$r : expected visible=$expected" }
    }
}
Check-Visibility TaskbarEndTaskAvailable 22621 2361
Check-Visibility TaskbarPositionAvailable 26200 9550
foreach ($pair in @(@(18362,116), @(22621,521), @(22635,3785), @(22621,0))) {
    $b, $r = $pair
    foreach ($value in 0,1,99,116,521,3785,10000) {
        Set-Build $b $value
        $actual = $compare.Invoke($os, @([int]$b,[int]$r))
        if ([Math]::Sign($actual) -ne [Math]::Sign($value - $r)) { throw "Incorrect order at $b.$value" }
    }
}
$os.GetType().GetProperty('Name', $flags).SetValue($os, 'Windows 10 Pro')
Set-Build 19045 500
if ($model.TaskbarPositionAvailable -ne 'Visible' -or $model.TaskbarEndTaskAvailable -ne 'Collapsed') {
    throw 'Windows 10 visibility changed'
}
'PASS: Windows 11 taskbar thresholds, revision ordering and Windows 10 visibility.'
