# Windows PowerShell 5.1 after building Release. Never invoke System Restore.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
$cecil = Get-ChildItem "$PSScriptRoot\..\packages\Fody.*\tasks\net472\Mono.Cecil.dll" | Select-Object -First 1
Add-Type -Path $cecil.FullName
$module = [Mono.Cecil.ModuleDefinition]::ReadModule((Resolve-Path $Exe).Path)
try {
    $service = $module.GetType('GTweak.Modules.Maintenance.SystemRestoreService')
    $create = $service.Methods | Where-Object Name -eq 'CreateRestorePoint'
    if (!$create.HasBody) { throw 'Restore point creation not found' }
    $requestsCreation = $false
    foreach ($method in $service.Methods) {
        if (!$method.HasBody -or $method.Name -eq 'DisableRestorePoint') { continue }
        foreach ($instruction in $method.Body.Instructions) {
            if ($instruction.Operand.Name -eq 'SRRemoveRestorePoint') {
                throw "Unexpected restore point deletion in $($method.Name)"
            }
            if ($instruction.OpCode.Name -eq 'ldstr' -and $instruction.Operand -eq 'CreateRestorePoint') {
                $requestsCreation = $true
            }
        }
    }
    if (!$requestsCreation) { throw 'Missing WMI creation request' }
    'PASS: creation keeps existing restore points.'
}
finally { $module.Dispose() }
