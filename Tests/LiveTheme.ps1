# Windows PowerShell 5.1 -STA after building Release. Never start the application or write preferences.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
[Runtime.CompilerServices.RuntimeHelpers]::RunModuleConstructor($assembly.ManifestModule.ModuleHandle)
$app = [Windows.Application]::new()
$src = "$PSScriptRoot\..\.Source\GTweak"
[xml]$main = Get-Content "$src\Windows\MainWindow.xaml" -Raw
$switch = $main.SelectSingleNode('//*[@IsChecked="{Binding ThemeState}"]')
if (!$switch -or $switch.HasAttribute('Click')) { throw 'Theme changes should use the binding alone' }
[xml]$resources = Get-Content "$src\App.xaml" -Raw
foreach ($node in $resources.SelectNodes('//*[@Source]')) {
    $dictionary = [Windows.ResourceDictionary]::new()
    $dictionary.set_Source([uri]::new("/GTweak;component/$($node.Source)", [UriKind]::Relative))
    $app.Resources.MergedDictionaries.Add($dictionary)
}
$theme = $assembly.GetType('GTweak.App').GetProperty('Theme', [Reflection.BindingFlags]'Static,NonPublic')
$card = $assembly.CreateInstance('GTweak.Assets.UserControls.InfoCard')
$toggle = $assembly.CreateInstance('GTweak.Assets.UserControls.ToggleButton')
$toggle.GetType().GetProperty('State',[Reflection.BindingFlags]'Instance,NonPublic').SetValue($toggle,$true)
$box = [Windows.Controls.CheckBox]::new()
$box.IsChecked = $true
$panel = [Windows.Controls.StackPanel]::new()
$panel.Background = $app.Resources['Brush_Background']
foreach ($control in $card, $toggle, $box) { $null = $panel.Children.Add($control) }
$window = [Windows.Window]::new()
$window.ShowInTaskbar = $false
$window.Opacity = 0
$window.ShowActivated = $false
$window.Content = $panel
try {
    $window.Show()
    foreach ($name in 'Light','Dark','Light','Light','Dark') {
        $theme.SetValue($null,$name)
        $window.Dispatcher.Invoke([Action]{}, [Windows.Threading.DispatcherPriority]::SystemIdle)
        $palettes = @($app.Resources.MergedDictionaries | Where-Object { $_.get_Source() -like '*/Styles/Themes/*' })
        if (!$window.IsVisible -or $window.Content -ne $panel -or !$box.IsChecked -or
            $palettes.Count -ne 1 -or $palettes[0].get_Source() -notlike "*/$name/Colors.xaml") { throw 'Window or palette changed unexpectedly' }
        if ($panel.Background.Color -ne $app.Resources['Color_Background']) { throw 'Stale background' }
        if ($card.Content.Children[1].Background.Color -ne $app.Resources['Brush_Background_Card'].Color) { throw 'Stale card' }
        if ($toggle.FindName('Back').Fill.Color -ne $app.Resources['Color_ToggleBG_On']) { throw 'Stale toggle' }
        if ($box.Template.FindName('Box',$box).Background.Color -ne $app.Resources['Color_Background_CheckBox']) { throw 'Stale check box' }
    }
    'PASS: repeated theme changes on the same window and controls, one palette and preserved state.'
}
finally { $window.Close() }
