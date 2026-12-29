# Windows PowerShell 5.1 after building Release. Inspect IL without running startup.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
$cecil = Get-ChildItem "$PSScriptRoot\..\packages\Fody.*\tasks\net472\Mono.Cecil.dll" | Select-Object -First 1
Add-Type -Path $cecil.FullName
$module = [Mono.Cecil.ModuleDefinition]::ReadModule((Resolve-Path $Exe).Path)
try {
    $worker = $module.GetType('GTweak.Windows.LoadingWindow').Methods | Where-Object Name -eq 'BackgroundWorker_DoWork'
    if (!$worker.HasBody) { throw 'Loading worker not found' }
    foreach ($type in $module.GetTypes()) {
        if ($type.FullName -notmatch '^GTweak\.(App|Windows\.LoadingWindow|Modules\.Common\.RunGuard)(/|$)') { continue }
        foreach ($method in $type.Methods) {
            if (!$method.HasBody) { continue }
            foreach ($instruction in $method.Body.Instructions) {
                if ([string]$instruction.Operand -match 'CheckingDefenderExclusions|Add-MpPreference|Set-MpPreference') {
                    throw "Defender preference change in $($method.FullName)"
                }
            }
        }
    }
    'PASS: no automatic Defender exclusions in the startup code.'
}
finally { $module.Dispose() }
