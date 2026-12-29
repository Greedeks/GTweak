# Windows PowerShell 5.1 after building Release. No downloads or icon requests.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
[Runtime.CompilerServices.RuntimeHelpers]::RunModuleConstructor($assembly.ManifestModule.ModuleHandle)
$search = $assembly.CreateInstance('GTweak.Core.Services.FuzzySearchService')
$catalog = Get-Content "$PSScriptRoot\..\.Source\GTweak\Resources\ToolsetStore.json" -Raw -Encoding UTF8 | ConvertFrom-Json
foreach ($item in $catalog) {
    foreach ($field in $item.name, $item.author) {
        foreach ($letter in 'q','Q','z','x','2','-') {
            $exact = $field.IndexOf($letter, [StringComparison]::OrdinalIgnoreCase) -ge 0
            if ($search.IsMatch($field, " $letter ") -ne $exact) { throw "Unexpected match result: '$letter' in '$field'" }
        }
    }
}
# Cyrillic ya maps to the Z key; a longer typo should still match.
if (!$search.IsMatch('CPU-Z', [string][char]0x044f) -or !$search.IsMatch('Rufus', 'Rufux') -or
    $search.IsMatch('CPU-Z', ' ') -or $search.IsMatch('CPU-Z', 'qq')) { throw 'Search regression' }
'PASS: exact one-character matches in names and authors, layout correction and longer typos.'
