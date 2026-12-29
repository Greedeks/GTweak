# Windows PowerShell 5.1 -STA after building Release. No utility actions are attached.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, UIAutomationProvider, UIAutomationTypes
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
[Runtime.CompilerServices.RuntimeHelpers]::RunModuleConstructor($assembly.ManifestModule.ModuleHandle)
$app = [Windows.Application]::new()
[xml]$xaml = Get-Content "$PSScriptRoot\..\.Source\GTweak\App.xaml" -Raw
foreach ($node in $xaml.SelectNodes('//*[@Source]')) {
    $dictionary = [Windows.ResourceDictionary]::new()
    $dictionary.set_Source([uri]::new("/GTweak;component/$($node.Source)", [UriKind]::Relative))
    $app.Resources.MergedDictionaries.Add($dictionary)
}
$card = $assembly.CreateInstance('GTweak.Assets.UserControls.Card')
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$actions = [Collections.Generic.List[string]]::new()
foreach ($suffix in '','Secondary') {
    $key = if ($suffix) { 'btn_recovery' } else { 'btn_save' }
    $content = [Windows.DynamicResourceExtension]::new($key)
    $card.GetType().GetProperty("BtnContent$suffix",$flags).SetValue($card,$content)
    $event = $card.GetType().GetEvent("ClickButton$suffix",$flags)
    $listener = [EventHandler]{ $actions.Add("Action$suffix") }.GetNewClosure()
    $event.GetAddMethod($true).Invoke($card, @($listener))
}
foreach ($suffix in '','Secondary') {
    $button = $card.FindName("CardButton$suffix")
    $peer = [Windows.Automation.Peers.ButtonAutomationPeer]::new($button)
    $invoke = [Windows.Automation.Provider.IInvokeProvider]$peer.GetPattern('Invoke')
    $invoke.Invoke()
    $card.Dispatcher.Invoke([Action]{}, [Windows.Threading.DispatcherPriority]::SystemIdle)
    if ($actions.Count -ne 1 -or $actions[0] -ne "Action$suffix") { throw "Incorrect Invoke action: $suffix" }
    $actions.Clear()
    $button.GetType().GetMethod('OnClick',$flags).Invoke($button,$null)
    if ($actions.Count -ne 1 -or $actions[0] -ne "Action$suffix") { throw "Incorrect Click action: $suffix" }
    $actions.Clear()
    if (!$button.Focusable -or !$button.IsTabStop -or !$button.FocusVisualStyle -or
        [Windows.Input.KeyboardNavigation]::GetTabNavigation($card) -eq 'None') { throw 'No keyboard focus' }
}
'PASS: both buttons accept focus and dispatch exactly one action per Click or UI Automation Invoke.'
