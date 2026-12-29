# Windows PowerShell 5.1, after building Release. Uses only loopback and temporary text files.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
[Runtime.CompilerServices.RuntimeHelpers]::RunModuleConstructor($assembly.ManifestModule.ModuleHandle)
$type = $assembly.GetType('GTweak.Core.Services.ToolsetDownloadService')
$download = $type.GetMethod('DownloadFile', [Reflection.BindingFlags]'Static,NonPublic')
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$dir = [IO.Directory]::CreateDirectory((Join-Path $env:TEMP ([guid]::NewGuid().ToString()))).FullName
$file = [IO.Path]::Combine($dir, 'sample.txt')

function Start-Download {
    $download.Invoke($null, @($url, $file, $null, $null, [Threading.CancellationToken]::None))
}

function Reply($status, $headers, $body, $resume) {
    $accept = $listener.AcceptTcpClientAsync()
    if (!$accept.Wait(5000)) { throw 'No HTTP request received' }
    $client = $accept.Result
    try {
        $stream = $client.GetStream()
        $stream.ReadTimeout = 5000
        $reader = [IO.StreamReader]::new($stream)
        $lines = @()
        while ($line = $reader.ReadLine()) { $lines += $line }
        if ($resume) {
            if ($lines -notcontains 'Range: bytes=8192-' -or $lines -notcontains 'If-Range: "v1"') {
                throw "Expected a validated range request: $lines"
            }
        } elseif ($lines -match '^(Range|If-Range):') { throw "Expected a fresh request: $lines" }
        $response = "HTTP/1.1 $status`r`nConnection: close`r`n$headers`r`n`r`n$body"
        $bytes = [Text.Encoding]::ASCII.GetBytes($response)
        $stream.Write($bytes, 0, $bytes.Length)
    } finally { $client.Dispose() }
}

function Finish($task, $expected) {
    if (![Threading.SpinWait]::SpinUntil([Func[bool]]{ $task.IsCompleted }, 5000)) { throw 'Timeout' }
    if ($expected -eq $null) {
        if (!$task.IsFaulted) { throw 'Incomplete download succeeded' }
        return
    }
    $task.GetAwaiter().GetResult() | Out-Null
    if ([IO.File]::ReadAllText($file) -ne $expected) { throw "Expected $expected" }
    if ([IO.Directory]::GetFiles($dir).Length -ne 1) { throw 'Temporary files left after success' }
}

function Interrupt($validator = '"v1"') {
    $task = Start-Download
    Reply '200 OK' "Content-Length: 8197`r`nETag: $validator" $prefix $false
    Finish $task $null
    if ([IO.File]::ReadAllText("$file.download") -ne $prefix) { throw 'No partial data to resume' }
}

try {
    $listener.Start()
    $url = "http://127.0.0.1:$($listener.LocalEndpoint.Port)/sample.txt"
    $prefix = 'X' * 8192
    $full = "Content-Length: 8`r`nETag: `"v2`""
    $partial = "Content-Length: 5`r`nContent-Range: bytes 8192-8196/8197`r`nETag: `"v1`""
    [IO.File]::WriteAllText("$file.download", 'OLD')
    $task = Start-Download
    Reply '200 OK' $full 'NEW-FILE' $false
    Finish $task 'NEW-FILE'

    Interrupt
    $task = Start-Download
    Reply '206 Partial Content' $partial '-FILE' $true
    Finish $task ($prefix + '-FILE')

    Interrupt
    $task = Start-Download
    Reply '200 OK' $full 'NEW-FILE' $true
    Finish $task 'NEW-FILE'

    $invalidResponses = @(
        $partial.Replace('v1', 'v2')
        $partial.Replace('8192-8196/8197', '8191-8195/8197')
        $partial.Replace('8192-8196/8197', '8192-8199/8200')
    )
    foreach ($invalid in $invalidResponses) {
        Interrupt
        $task = Start-Download
        Reply '206 Partial Content' $invalid '-FILE' $true
        Reply '200 OK' $full 'NEW-FILE' $false
        Finish $task 'NEW-FILE'
    }

    Interrupt
    $task = Start-Download
    Reply '416 Range Not Satisfiable' 'Content-Length: 0' '' $true
    Reply '200 OK' $full 'NEW-FILE' $false
    Finish $task 'NEW-FILE'

    Interrupt 'W/"v1"'
    $task = Start-Download
    Reply '200 OK' $full 'NEW-FILE' $false
    Finish $task 'NEW-FILE'

    Interrupt
    $url += '?version=2'
    $task = Start-Download
    Reply '200 OK' $full 'NEW-FILE' $false
    Finish $task 'NEW-FILE'

    $task = Start-Download
    Reply '204 No Content' 'Content-Length: 0' '' $false
    Finish $task $null
    if ([IO.File]::ReadAllText($file) -ne 'NEW-FILE') { throw 'Empty response replaced the file' }
    'PASS: fresh, interrupted, resumed, changed version, wrong range and empty response.'
}
finally {
    $listener.Stop()
    Remove-Item -LiteralPath $dir -Recurse -Force
}
