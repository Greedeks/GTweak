# Run with Windows PowerShell 5.1 -STA. Exercise the actual bindings without
# constructing SystemView: its handlers write to the registry and BackupConfig.json.
param([string]$View = "$PSScriptRoot\..\.Source\GTweak\View\SystemView.xaml")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
[xml]$xaml = Get-Content $View -Raw
$sliders = $xaml.SelectNodes('//*[local-name()="Slider"]')
if ($sliders.Count -ne 3) { throw 'Expected three input settings' }

foreach ($node in $sliders) {
    $name = $node.GetAttribute('Name', 'http://schemas.microsoft.com/winfx/2006/xaml')
    $markup = '<Slider xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" ' +
        "IsSnapToTickEnabled='$($node.IsSnapToTickEnabled)' Minimum='$($node.Minimum)' " +
        "Maximum='$($node.Maximum)' Value='$($node.Value)' />"
    $slider = [Windows.Markup.XamlReader]::Parse($markup)
    $writes = [Collections.Generic.List[double]]::new()
    if ($node.ValueChanged) { $slider.add_ValueChanged({ $writes.Add($slider.Value) }) }
    if ($node.SourceUpdated) {
        $slider.add_SourceUpdated({
            $source = $slider.GetBindingExpression([Windows.Controls.Slider]::ValueProperty).ResolvedSource
            $writes.Add($source.Value)
        })
    }

    $setting = [Windows.Controls.Slider]::new()
    $setting.Maximum = $slider.Maximum
    $setting.Value = 1
    $slider.DataContext = @{ $name = $setting }
    $slider.Measure([Windows.Size]::new(200, 30))
    $slider.Dispatcher.Invoke([Action]{}, [Windows.Threading.DispatcherPriority]::SystemIdle)
    if ($slider.Value -ne 1) { throw "$name failed to bind" }
    if ($writes.Count) { throw "$name wrote on initial binding" }

    $setting.Value = 2
    $slider.GetBindingExpression([Windows.Controls.Slider]::ValueProperty).UpdateTarget()
    if ($slider.Value -ne 2 -or $writes.Count) { throw "$name wrote on refresh" }

    [Windows.Controls.Slider]::DecreaseSmall.Execute($null, $slider)
    $slider.Dispatcher.Invoke([Action]{}, [Windows.Threading.DispatcherPriority]::SystemIdle)
    if ($setting.Value -ne 1 -or $writes.Count -ne 1 -or $writes[0] -ne 1) {
        throw "$name did not apply exactly one user change"
    }
    [Windows.Controls.Slider]::IncreaseSmall.Execute($null, $slider)
    if ($setting.Value -ne 2 -or $writes.Count -ne 2 -or $writes[1] -ne 2) {
        throw "$name did not apply the new value on the reverse step"
    }
    [Windows.Controls.Slider]::MaximizeValue.Execute($null, $slider)
    [Windows.Controls.Slider]::IncreaseSmall.Execute($null, $slider)
    if ($setting.Value -ne $slider.Maximum -or $writes.Count -ne 3) {
        throw "$name wrote again at the upper limit"
    }
    $slider.DataContext = $null
    $slider.DataContext = @{ $name = $setting }
    $slider.Dispatcher.Invoke([Action]{}, [Windows.Threading.DispatcherPriority]::SystemIdle)
    if ($writes.Count -ne 3) { throw "$name wrote on rebind" }
    "PASS: $name initialization, refresh, command and rebind."
}
