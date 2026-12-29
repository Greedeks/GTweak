# Windows PowerShell 5.1, after building Release. All files are temporary.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
[Runtime.CompilerServices.RuntimeHelpers]::RunModuleConstructor($assembly.ManifestModule.ModuleHandle)
$type = $assembly.GetType('GTweak.Modules.Managers.JsonConfigManager')
$flags = [Reflection.BindingFlags]'Static,NonPublic'
$save = $type.GetMethod('Save', $flags)
$dir = [IO.Directory]::CreateDirectory((Join-Path $env:TEMP ([guid]::NewGuid().ToString()))).FullName

function ExpectWriteFailure($path) {
    try { $save.Invoke($null, @($root, [string]$path)) }
    catch {
        if ($_.Exception.GetBaseException() -is [IO.IOException]) { return }
        throw
    }
    throw "Save returned normally for an unwritable path: $path"
}

try {
    $source = Join-Path $dir 'input.json'
    $target = Join-Path $dir ("Preset $([char]0x8BBE).json")
    [IO.File]::WriteAllText($source, '{"Software":"GTweak","Author":"Greedeks","System":{"KeyboardDelay":2}}')
    $root = $type.GetMethod('Load', $flags).Invoke($null, @([string]$source))
    ExpectWriteFailure (Join-Path $dir 'missing\export.json')
    $save.Invoke($null, @($root, [string]$target))
    if ([IO.File]::ReadAllText($target) -ne $root.ToString()) { throw 'New export is incomplete' }

    [IO.File]::WriteAllText($target, 'previous preset')
    $lock = [IO.File]::Open($target, 'Open', 'Read', 'None')
    try { ExpectWriteFailure $target } finally { $lock.Dispose() }
    if ([IO.File]::ReadAllText($target) -ne 'previous preset') { throw 'Lost the previous export' }
    if ([IO.Directory]::GetFiles($dir).Length -ne 2) { throw 'Temporary file left behind' }

    $save.Invoke($null, @($root, [string]$target))
    if ([IO.File]::ReadAllText($target) -ne $root.ToString()) { throw 'Retry failed' }
    'PASS: create, missing directory, locked destination, cleanup and retry.'
}
finally { Remove-Item -LiteralPath $dir -Recurse -Force }
