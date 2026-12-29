# Windows PowerShell 5.1 -STA after building Release. No DNS or external requests.
param([string]$Exe = "$PSScriptRoot\..\.Source\GTweak\bin\Release\GTweak.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, System.Net.Http
Add-Type -ReferencedAssemblies System.Net.Http -TypeDefinition @'
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
public sealed class IpReplies : HttpMessageHandler {
    public string Mode;
    public int Calls;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
        ++Calls;
        if (Mode == "Exception") throw new HttpRequestException();
        bool fallback = Mode == "Fallback" && Calls == 2;
        bool ok = Mode == "Valid" || Mode == "Invalid" || fallback;
        string body = Mode == "Valid" ? "{\"ip\":\"192.0.2.1\",\"country_code\":\"US\"}" :
            fallback ? "{\"ip\":\"198.51.100.2\",\"country_code\":\"CA\"}" : "{}";
        return Task.FromResult(new HttpResponseMessage(ok ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable) {
            Content = new StringContent(body)
        });
    }
}
'@
$app = [Windows.Application]::new()
foreach ($state in 'block','limited','lose') { $app.Resources["connection_${state}_sysinfo"] = $state }
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)
[Runtime.CompilerServices.RuntimeHelpers]::RunModuleConstructor($assembly.ManifestModule.ModuleHandle)
$provider = $assembly.GetType('GTweak.Modules.Configuration.NetworkProvider')
$data = $assembly.GetType('GTweak.Modules.Configuration.HardwareData')
$flags = [Reflection.BindingFlags]'Static,NonPublic'
$refresh = $provider.GetMethod('RefreshIpAddressAsync', $flags)
$handler = New-Object IpReplies
$client = [Net.Http.HttpClient]::new($handler)
function Check($mode, $state, $ip, $country) {
    $handler.Mode = $mode
    $handler.Calls = 0
    $task = $refresh.Invoke($null, @($client, ($mode -ne 'Offline')))
    $null = $task.GetAwaiter().GetResult()
    if ($data.GetField('CurrentConnection', $flags).GetValue($null).ToString() -ne $state -or
        $data.GetProperty('UserIPAddress', $flags).GetValue($null) -ne $ip -or
        $data.GetProperty('UserCountryCode', $flags).GetValue($null) -ne $country -or
        $provider.GetField('isIPAddressFormatValid', $flags).GetValue($null) -ne ($state -eq 'Available')) {
        throw "Unexpected IP state after $mode"
    }
    if ($mode -eq 'Offline' -and $handler.Calls) { throw 'Offline lookup contacted a provider' }
    if ($mode -eq 'Fallback' -and $handler.Calls -ne 2) { throw 'Expected the second provider to succeed' }
}
try {
    Check Unavailable Block block ''
    foreach ($case in 'Unavailable','Invalid','Exception','Offline') {
        Check Valid Available '192.0.2.1' US
        $state = if ($case -eq 'Exception') { 'Limited' } elseif ($case -eq 'Offline') { 'Lose' } else { 'Block' }
        Check $case $state $state ''
        Check Fallback Available '198.51.100.2' CA
    }
    'PASS: fresh failure, success, 503, invalid JSON object, exception, offline and recovery.'
}
finally { $client.Dispose() }
