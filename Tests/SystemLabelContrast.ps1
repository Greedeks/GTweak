# Windows PowerShell 5.1 -STA after building Release. Read the compiled theme resources.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
[Runtime.CompilerServices.RuntimeHelpers]::RunModuleConstructor($assembly.ManifestModule.ModuleHandle)
$app = [Windows.Application]::new()
function Luminance([Windows.Media.Color]$color) {
    if ($color.A -ne 255) { throw 'Composite translucent colors before checking contrast.' }
    # WPF exposes linear RGB alongside the encoded sRGB bytes.
    return 0.2126 * $color.ScR + 0.7152 * $color.ScG + 0.0722 * $color.ScB
}
foreach ($theme in 'Dark','Light') {
    $palette = [Windows.ResourceDictionary]::new()
    $palette.set_Source([uri]::new("/GTweak;component/Styles/Themes/$theme/Colors.xaml", [UriKind]::Relative))
    $background = Luminance $palette['Brush_Background_Card'].Color
    $label = Luminance $palette['Brush_Inactive'].Color
    $value = Luminance $palette['Brush_Highlighted'].Color
    $ratio = ([Math]::Max($label, $background) + 0.05) / ([Math]::Min($label, $background) + 0.05)
    if ($ratio -lt 4.5) { throw "$theme label contrast $ratio is below 4.5:1" }
    if (($label - $background) * ($value - $label) -le 0) { throw "Lost the $theme label/value hierarchy" }
}
'PASS: normal text contrast and label/value hierarchy on dark and light cards.'
