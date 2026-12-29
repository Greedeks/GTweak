# Windows PowerShell 5.1 -STA after building Release. No registry access.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
[Runtime.CompilerServices.RuntimeHelpers]::RunModuleConstructor($assembly.ManifestModule.ModuleHandle)
$app = [Windows.Application]::new()
$options = $assembly.GetType('GTweak.Modules.Common.GlobalOptions', $true)
$flags = [Reflection.BindingFlags]'Static,NonPublic'
$resolve = $options.GetMethod('ResolveLanguage', $flags)
$cache = $assembly.GetType('GTweak.Modules.Common.AppOptions').GetField('_cache', $flags).GetValue($null)
$thread = [Threading.Thread]::CurrentThread
$original = $thread.CurrentUICulture
try {
    foreach ($culture in 'pt-BR','sl-SI','zh-CN','zh-TW','fr-FR','ru-RU','be-BY','de-DE') {
        $thread.CurrentUICulture = [Globalization.CultureInfo]::GetCultureInfo($culture)
        $expected = switch ($culture) {
            'fr-FR' { 'fr' }
            'ru-RU' { 'ru' }
            'be-BY' { 'ru' }
            'de-DE' { 'en' }
            default { $culture.ToLowerInvariant() }
        }
        if ($resolve.Invoke($null, @($null)) -cne $expected) { throw "Incorrect default for $culture" }
        $cache['Language'] = 'zh_TW'
        if ($options.GetProperty('Language', $flags).GetValue($null) -cne 'zh-tw') { throw 'Saved choice lost' }
    }
    foreach ($code in $options.GetField('AvailableLangs', $flags).GetValue($null)) {
        if ($resolve.Invoke($null, @($code)) -cne $code) { throw "Cannot select $code" }
        $dictionary = [Windows.ResourceDictionary]::new()
        $dictionary.set_Source([uri]::new("/GTweak;component/Languages/$code/Localize.xaml", [UriKind]::Relative))
        if (!$dictionary.Contains('default_desc')) { throw "Missing dictionary for $code" }
    }
}
finally { $thread.CurrentUICulture = $original }
'PASS: regional and neutral languages, fallback, saved preference and catalog resources.'
