# Run in a fresh Windows PowerShell 5.1 process after building GTweak (Release).
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
[Runtime.CompilerServices.RuntimeHelpers]::RunModuleConstructor($assembly.ManifestModule.ModuleHandle)

# Use the shipped WPF resources without running App_Startup or loading a window.
$app = [Windows.Application]::new()
[xml]$xaml = Get-Content "$PSScriptRoot\..\.Source\GTweak\App.xaml" -Raw
foreach ($node in $xaml.SelectNodes('//*[@Source]')) {
    $dictionary = [Windows.ResourceDictionary]::new()
    $dictionary.set_Source([uri]::new("/GTweak;component/$($node.Source)", [UriKind]::Relative))
    $app.Resources.MergedDictionaries.Add($dictionary)
}

$model = $assembly.CreateInstance('GTweak.Core.ViewModel.PackagesViewModel')
$handler = $assembly.GetType('GTweak.Modules.Tweaks.AppxPackageHandler')
$eventField = $handler.GetField('DataChanged', 'Static,NonPublic')
$initial = $eventField.GetValue($null).GetInvocationList().Count
$presenter = [Windows.Controls.ContentPresenter]::new()
$cache = $handler.GetField('InstalledPackagesCache', 'Static,NonPublic').GetValue($null)
$notify = $handler.GetMethod('OnPackagesChanged', [Reflection.BindingFlags]'Static,NonPublic')

foreach ($visit in 1..100) {
    # Queue a package update before recreating the page. Only the in-memory cache changes.
    $installed = $visit % 2 -eq 1
    $cache.Clear()
    if ($installed) { [void]$cache.Add('Microsoft.WindowsAlarms_Test') }
    $notify.Invoke($null, $null)
    $size = [Windows.Size]::new((620 + 6 * $visit), 500)
    $presenter.Content = $model
    $presenter.Measure($size)
    $presenter.Dispatcher.Invoke([Action]{}, [Windows.Threading.DispatcherPriority]::SystemIdle)
    $view = [Windows.Media.VisualTreeHelper]::GetChild($presenter, 0)
    if ($view.GetType().Name -ne 'PackagesView' -or ![object]::ReferenceEquals($view.DataContext, $model)) {
        throw "Visit $visit did not reuse the navigation model"
    }
    if ($view.FindName('Alarms').IsChecked -ne $installed) {
        throw "Package state was stale on visit $visit"
    }
    $presenter.Content = 'Other page'
    $presenter.Measure($size)
}

$count = $eventField.GetValue($null).GetInvocationList().Count
if ($count -ne $initial) { throw "DataChanged grew from $initial to $count subscribers" }
'PASS: 100 visits reused the same model with a stable subscriber count.'
