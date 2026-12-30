# Windows PowerShell 5.1 -STA after building Release. Never execute an addon.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$app = [Windows.Application]::new()
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
[Runtime.CompilerServices.RuntimeHelpers]::RunModuleConstructor($assembly.ManifestModule.ModuleHandle)
$cache = $assembly.GetType('GTweak.Modules.Common.AppOptions').GetField('_cache', 'Static,NonPublic').GetValue($null)
$root = Join-Path $env:TEMP ([guid]::NewGuid().ToString())
$folder = Join-Path $root "Addons $([char]0x03A9)"
$moved = Join-Path $root 'renamed'
function Check([int]$count, [bool]$missing) {
    $vm.UpdateCommand.Execute($null)
    if ($vm.Addons.Count -ne $count -or [bool]$vm.IsFolderUnavailable -ne $missing) {
        throw "Expected count=$count, unavailable=$missing; got $($vm.Addons.Count), $($vm.IsFolderUnavailable)"
    }
    foreach ($item in $vm.Addons) {
        if (![IO.File]::Exists($item.FilePath)) { throw 'Stale addon entry' }
    }
}
try {
    $null = [IO.Directory]::CreateDirectory($folder)
    foreach ($ext in 'ps1','CMD','bat','reg','txt') { [IO.File]::WriteAllText("$folder\sample.$ext", '') }
    $cache['AddonsPath'] = [string]$folder
    $vm = $assembly.CreateInstance('GTweak.Core.ViewModel.AddonsViewModel')
    Check 4 $false
    [IO.Directory]::Move($folder, $moved)
    Check 0 $true
    Check 0 $true
    [IO.File]::Delete("$moved\sample.ps1")
    [IO.Directory]::Move($moved, $folder)
    Check 3 $false
    [IO.Directory]::Delete($folder, $true)
    Check 0 $true
    $null = [IO.Directory]::CreateDirectory($folder)
    Check 0 $false
    [IO.File]::WriteAllText("$folder\new.cmd", '')
    Check 1 $false
    $cache['AddonsPath'] = ''
    Check 0 $true
    'PASS: rename, repeated scans, recovery, removal, empty folder, new file and blank path.'
}
finally { if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force } }
