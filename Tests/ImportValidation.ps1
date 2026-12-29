# Windows PowerShell 5.1, after building Release. Never applies any tweaks.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
[Runtime.CompilerServices.RuntimeHelpers]::RunModuleConstructor($assembly.ManifestModule.ModuleHandle)
$type = $assembly.GetType('GTweak.Modules.Managers.JsonConfigManager')
$flags = [Reflection.BindingFlags]'Static,NonPublic'
$load = $type.GetMethod('Load', $flags)
$validate = $type.GetMethod('Validate', $flags)
$file = [IO.Path]::GetTempFileName()

function Check($fields, $expected, $key = $null) {
    $text = '{"Software":"GTweak","Author":"Greedeks",' + $fields + '}'
    [IO.File]::WriteAllText($file, $text)
    $root = $load.Invoke($null, @($file))
    $arguments = [object[]]@($root, $null)
    # Also exercise the original file-based validator when running against a pre-fix build.
    if ($validate.GetParameters().Length -eq 1) { $status = $validate.Invoke($null, @($file)) }
    else { $status = $validate.Invoke($null, $arguments) }
    if ($status.ToString() -ne $expected -or $arguments[1] -ne $key) {
        throw "$fields returned $status ($($arguments[1])), expected $expected ($key)"
    }
}

try {
    foreach ($value in '"abc"', 'null', 'true', '[]', '{}', '1.5', '-1', '999', '4294967296') {
        Check ('"System":{"MouseSensitivity":' + $value + '}') Invalid 'System.MouseSensitivity'
    }
    Check '"System":{"NoSuchTweak":true}' Invalid 'System.NoSuchTweak'
    Check '"System":{"0":true}' Invalid 'System.0'
    Check '"System":{}' Empty
    Check '"System":{"KeyboardDelay":2},"Unknown":{}' Invalid 'Unknown'
    Check '"Interface":{"TaskbarPosition":"0"},"System":{"PointerPrecision":true}' Valid
    Check '"System":null' Invalid 'System'
    Check '"System":{"MouseSensitivity":0,"KeyboardDelay":0,"KeyboardSpeed":0}' Valid
    Check '"System":{"MouseSensitivity":20,"KeyboardDelay":3,"KeyboardSpeed":31}' Valid
    Check '"Interface":{"HiddenFiles":true},"System":{"KeyboardDelay":4}' Invalid 'System.KeyboardDelay'
    Check '"System":{"KeyboardSpeed":32}' Invalid 'System.KeyboardSpeed'
    Check '"Interface":{"Tooltip":"0 0 256"}' Invalid 'Interface.Tooltip'
    Check '"Interface":{"TaskbarPosition":"4"}' Invalid 'Interface.TaskbarPosition'
    Check '"Interface":{"FileExtensions":"true"}' Invalid 'Interface.FileExtensions'
    Check '"Interface":{"CursorSelection":"0 120 215","TaskbarPosition":"3","Tooltip":"255 255 225"}' Valid
    Check '"Packages":{"EdgeWebView":true}' Empty
    Check '"Packages":{"Edge":true,"EdgeWebView":true,"OneDrive":false}' Valid
    Check '"Packages":{"Unknown":true}' Invalid 'Packages.Unknown'
    Check '"Services":{"WindowsSearch":false},"Confidentiality":{"TargetedAdvertising":true}' Valid
    Check '"Services":{"WindowsSearch":0}' Invalid 'Services.WindowsSearch'
    Check '"Confidentiality":{"TargetedAdvertising":null}' Invalid 'Confidentiality.TargetedAdvertising'
    'PASS: invalid values, boundaries, mixed sections and exported types.'
}
finally { Remove-Item -LiteralPath $file -Force }
