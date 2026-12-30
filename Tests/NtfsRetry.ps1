# Windows PowerShell 5.1 after building Release. Only touch a new temporary directory.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
$type = $assembly.GetType('GTweak.Modules.Maintenance.NTFSCompressor', $true)
$compressor = [Activator]::CreateInstance($type)
$method = $type.GetMethod('ManageCompression', [Reflection.BindingFlags]'Instance,NonPublic')
$dir = Join-Path $env:TEMP ([guid]::NewGuid().ToString())
$free = Join-Path $dir 'free.txt'
$held = Join-Path $dir "locked $([char]0x03a9).txt"
function Apply([bool]$compress, [Threading.CancellationToken]$token = [Threading.CancellationToken]::None) {
    $task = $method.Invoke($compressor, @([string]$dir, $compress, $token))
    $task.GetAwaiter().GetResult()
}
function Check-Flag($path, $expected) {
    if ([IO.File]::GetAttributes($path).HasFlag([IO.FileAttributes]::Compressed) -ne $expected) {
        throw "Unexpected compression state: $path"
    }
}
try {
    $null = [IO.Directory]::CreateDirectory($dir)
    $support = $type.GetMethod('IsSupportNtfs', [Reflection.BindingFlags]'Instance,NonPublic')
    if (!$support.Invoke($compressor, @([string]$dir)).GetAwaiter().GetResult()) {
        'SKIP: the temporary volume does not support compression.'
        return
    }
    $null = Apply $false
    foreach ($path in $free,$held) { [IO.File]::WriteAllText($path, ('x' * 131072)) }
    foreach ($compress in $true,$false) {
        $lock = [IO.File]::Open($held, 'Open', 'Read', 'None')
        try {
            $failed = $false
            try { $null = Apply $compress }
            catch {
                if ($_.Exception.GetBaseException() -isnot [IO.IOException]) { throw }
                $failed = $true
            }
            if (!$failed) { throw 'A locked file was reported as success.' }
        } finally { $lock.Dispose() }
        Check-Flag $dir $compress
        Check-Flag $free $compress
        Check-Flag $held (!$compress)
        if (!(Apply $compress)) { throw 'Retry missed the unlocked file.' }
        Check-Flag $held $compress
        if (Apply $compress) { throw 'A third run should not change anything.' }
    }
    try { $null = Apply $true ([Threading.CancellationToken]::new($true)); throw 'Cancellation ignored' }
    catch { if ($_.Exception.GetBaseException() -isnot [OperationCanceledException]) { throw } }
    Check-Flag $dir $false
    'PASS: locked files, partial failure, retry, no-op and cancellation on a compression-capable volume.'
}
finally { if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force } }
