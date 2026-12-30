# Windows PowerShell 5.1 after building Release. Synthetic sections only; never run reg.exe.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
$type = $assembly.GetType('GTweak.Modules.Maintenance.RegistryExporter', $true)
$write = $type.GetMethod('WriteBackup', [Reflection.BindingFlags]'Static,NonPublic')
$folder = Join-Path $env:TEMP ([guid]::NewGuid().ToString())
$target = Join-Path $folder "Backup $([char]0x03a9).reg"
$header = 'Windows Registry Editor Version 5.00'
$encoding = [Text.Encoding]::Unicode
$parts = [Collections.Generic.List[string]]::new()
$export = [Func[string,string,int]]{
    param($key, $file)
    $parts.Add($file)
    $text = "$header`r`n`r`n[$key]`r`n`"Example`"=`"$key`"`r`n"
    if ($key -eq 'B') {
        switch ($case) {
            'Partial' { [IO.File]::WriteAllText($file, $text, $encoding); return 1 }
            'Missing' { [IO.File]::Delete($file); return 0 }
            'Empty' { return 0 }
            'BadHeader' { $text = 'invalid' }
            'WrongKey' { $text = $text.Replace('[B]', '[Z]') }
            'StartFailure' { throw 'Simulated startup failure' }
        }
    }
    [IO.File]::WriteAllText($file, $text, $encoding)
    return 0
}
function Check-Export($case) {
    $parts.Clear()
    $paths = [string[]]@('A','B','C')
    if ($case -eq 'NoKeys') { $paths = [string[]]@() }
    $lock = $null
    if ($case -eq 'Locked') { $lock = [IO.File]::Open($target, 'Open', 'Read', 'Read') }
    $failure = $null
    try { $write.Invoke($null, @([string]$target, $paths, $export)) }
    catch { $failure = $_ }
    finally { if ($lock) { $lock.Dispose() } }
    if ($case -eq 'Success') {
        if ($failure) { throw $failure }
        $lines = [IO.File]::ReadAllLines($target, $encoding)
        if (@($lines -eq $header).Count -ne 1 -or ($lines -like '`[*' ) -join ',' -ne '[A],[B],[C]') {
            throw 'Unexpected backup structure'
        }
    } elseif (!$failure -or [IO.File]::ReadAllText($target, $encoding) -ne 'PREVIOUS') {
        throw "Backup not protected: $case"
    }
    foreach ($path in $parts) { if ([IO.File]::Exists($path)) { throw 'Section file leaked' } }
    if ([IO.Directory]::GetFiles($folder).Length -ne 1) { throw 'Staging file leaked' }
}
try {
    $null = [IO.Directory]::CreateDirectory($folder)
    [IO.File]::WriteAllText($target, 'PREVIOUS', $encoding)
    foreach ($case in 'Partial','Missing','Empty','BadHeader','WrongKey','StartFailure','NoKeys','Locked','Success') {
        Check-Export $case
    }
    [IO.File]::Delete($target)
    Check-Export Success
    'PASS: incomplete or failed sections, locked destination, cleanup, replacement and new backup.'
}
finally { if (Test-Path -LiteralPath $folder) { Remove-Item -LiteralPath $folder -Recurse -Force } }
