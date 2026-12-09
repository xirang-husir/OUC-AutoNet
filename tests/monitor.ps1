# Windows PowerShell. Runs against the release EXE using a simulated clock and portal.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Web,System.Web.Extensions
$root = Split-Path -Parent $PSScriptRoot
$app = [Reflection.Assembly]::LoadFrom((Join-Path $root 'OUC-AutoNet-Setup.exe'))
$static = [Reflection.BindingFlags]'Static,Public,NonPublic'
$settingsType = $app.GetType('OucAutoNet.Settings')
$portalType = $app.GetType('OucAutoNet.Portal')
$connect = $app.GetType('OucAutoNet.Connect')
$run = $connect.GetMethod('RunLoop', $static)
$check = $connect.GetMethod('CheckAccess', $static)

function Assert-That([bool]$ok, [string]$message) {
    if (-not $ok) { throw $message }
}

# An installation made before monitoring existed gets the new default when reconfigured.
$json = New-Object System.Web.Script.Serialization.JavaScriptSerializer
$config = $json.Deserialize('{"Ssid":"OUC-AUTO"}', $settingsType)
Assert-That $config.Monitor 'Legacy configuration lost the monitoring default'
$config.Monitor = $false
$saved = $settingsType.GetMethod('Unpack').Invoke($null, @($config.Pack()))
Assert-That (!$saved.Monitor) 'Explicit one-shot setting was not preserved'

$online = [Func[bool]]{ return $true }
$offline = [Func[bool]]{ return $false }
$noProbe = [Func[bool]]{ throw 'One-shot mode probed after success' }
$noWait = [Action[int]]{ throw 'One-shot mode waited after success' }
$messages = New-Object 'Collections.Generic.List[string]'
$report = [Action[string]]{ param($line) $messages.Add($line) }
$null = $run.Invoke($null, @($config, $online, $noProbe, $noWait, $report))

# A single failed probe recovers by itself. Two later outages each trigger recovery.
$config.Monitor = $true
$sim = [pscustomobject]@{ Recoveries = 0; Seconds = 0; Page = 1; Submits = 0; Reads = 0; Reply = '' }
$samples = New-Object 'Collections.Generic.Queue[bool]'
foreach ($value in @($true, $false, $true, $false, $false, $false, $false)) { $samples.Enqueue($value) }
$waits = New-Object 'Collections.Generic.List[int]'
$wait = [Action[int]]{ param($seconds) $waits.Add($seconds) }
$probe = [Func[bool]]{ return $samples.Dequeue() }
$recover = [Func[bool]]{
    $sim.Recoveries++
    if ($sim.Recoveries -eq 4) { throw [OperationCanceledException]::new('End of simulated monitoring') }
    return $sim.Recoveries -ne 2
}
try {
    $null = $run.Invoke($null, @($config, $recover, $probe, $wait, $report))
    throw 'Monitoring exited after recovering'
} catch {
    if ($_.Exception.GetBaseException().Message -ne 'End of simulated monitoring') { throw }
}
Assert-That ($samples.Count -eq 0 -and $sim.Recoveries -eq 4) 'Incorrect recovery sequence'
Assert-That (($waits -join ',') -eq '60,60,5,60,5,60,60,5') 'Incorrect probe, confirmation or recovery intervals'

$clock = [Func[TimeSpan]]{ return [TimeSpan]::FromSeconds($sim.Seconds) }
$portal = [Activator]::CreateInstance($portalType, @($clock))
$ip = [Net.IPAddress]::Parse('192.0.2.10')
$neverRead = [Func[Uri,string]]{ throw 'Unexpected portal request' }
$state = $check.Invoke($null, @($config, $ip, $offline, $neverRead, $portal))
Assert-That ($state -eq 'NeedsBinding') 'Passwordless OUC-AUTO should use device binding'
$config.Ssid = 'OUC-WIFI'
try {
    $null = $check.Invoke($null, @($config, $ip, $offline, $neverRead, $portal))
    throw 'Missing OUC-WIFI credentials were accepted'
} catch {
    if ($_.Exception.GetBaseException() -isnot [IO.InvalidDataException]) { throw }
}
$config.PortalHost = 'xha.ouc.edu.cn'
$config.Account = 'sample+lab'
$config.Password = '00+& test'
$state = $check.Invoke($null, @($config, $ip, $online, $neverRead, $portal))
Assert-That ($state -eq 'Online') 'Working internet should not trigger authentication'

$read = [Func[Uri,string]]{
    param($uri)
    $sim.Reads++
    Assert-That ($uri.Scheme -eq 'https' -and $uri.Host -eq $config.PortalHost) 'Wrong campus endpoint'
    switch ($uri.AbsolutePath) {
        '/' { return "<!-- Dr.COMWebLoginID_$($sim.Page).htm -->" }
        '/a41.js' { return "var enHTTPSPort=802; var campus={name:'fixture'};" }
        '/eportal/portal/page/loadConfig' { return '{"data":{"login_method":1}}' }
        '/eportal/portal/login' {
            $query = [Web.HttpUtility]::ParseQueryString($uri.Query)
            Assert-That ($query['user_account'] -ceq $config.Account -and $query['user_password'] -ceq $config.Password) 'Bad credential encoding'
            $sim.Submits++
            if ($sim.Reply -eq 'timeout') { throw [Net.WebException]::new('Simulated lost login reply') }
            return $sim.Reply
        }
        default { throw 'Unexpected request path' }
    }
}
function Check-OfflineAccess {
    return $check.Invoke($null, @($config, $ip, $offline, $read, $portal))
}
Assert-That ((Check-OfflineAccess) -eq 'PortalOnline' -and $sim.Submits -eq 0) 'An active portal session was disturbed'

$sim.Page = 0
# JSON text: "online device count has reached the limit".
$sim.Reply = 'dr1003({"result":0,"msg":"\u5728\u7ebf\u8bbe\u5907\u6570\u5df2\u8fbe\u4e0a\u9650"});'
Assert-That ((Check-OfflineAccess) -eq 'DeviceLimit' -and $sim.Submits -eq 1) 'Missed the device-limit reply'
$sim.Seconds = 299
Assert-That ((Check-OfflineAccess) -eq 'DeviceLimit' -and $sim.Submits -eq 1) 'Submitted before a slot could be retried'
$sim.Seconds = 300
$sim.Reply = '{"result":1}'
Assert-That ((Check-OfflineAccess) -eq 'Submitted' -and $sim.Submits -eq 2) 'Did not retry after the device limit'
$sim.Seconds = 301
Assert-That ((Check-OfflineAccess) -eq 'CoolingDown' -and $sim.Submits -eq 2) 'An immediate second eviction caused another login'

$sim.Seconds = 600
$sim.Reply = '{"result":0,"msg":"service temporarily unavailable"}'
Assert-That ((Check-OfflineAccess) -eq 'CoolingDown') 'A temporary portal error permanently blocked sign-in'
$sim.Seconds = 899
$count = $sim.Submits
Assert-That ((Check-OfflineAccess) -eq 'CoolingDown' -and $sim.Submits -eq $count) 'Temporary portal error lost its cooldown'
$sim.Seconds = 900
$sim.Reply = '{"result":0,"msg":"password_error"}'
Assert-That ((Check-OfflineAccess) -eq 'Rejected') 'Missed a rejected account'
$sim.Seconds = 1500
$calls = $sim.Reads
Assert-That ((Check-OfflineAccess) -eq 'Rejected' -and $sim.Reads -eq $calls) 'Retried a rejected account'
$state = $check.Invoke($null, @($config, $ip, $online, $neverRead, $portal))
Assert-That ($state -eq 'Online') 'A manually restored connection was ignored'

# Saving a new configuration starts a new worker. AUTO may now explicitly use credentials.
$config.Ssid = 'OUC-AUTO'
$config.PortalHost = 'wxrz.ouc.edu.cn'
$portal = [Activator]::CreateInstance($portalType, @($clock))
$sim.Reply = 'timeout'
try {
    $null = Check-OfflineAccess
    throw 'Expected a lost login reply'
} catch {
    if ($_.Exception.GetBaseException().Message -ne 'Simulated lost login reply') { throw }
}
$count = $sim.Submits
Assert-That ((Check-OfflineAccess) -eq 'CoolingDown' -and $sim.Submits -eq $count) 'Lost reply caused an immediate repeat login'
$sim.Seconds += 300
$sim.Reply = '{"result":1}'
Assert-That ((Check-OfflineAccess) -eq 'Submitted' -and $sim.Submits -eq ($count + 1)) 'Optional AUTO credentials failed'

$scheduler = New-Object -ComObject Schedule.Service
$scheduler.Connect()
$task = $app.GetType('OucAutoNet.Startup').GetMethod('Definition', $static).Invoke($null, @($scheduler, $config))
[xml]$definition = $task.XmlText
Assert-That ($null -ne $definition.Task.Triggers.BootTrigger -and $definition.Task.Principals.Principal.UserId -eq 'S-1-5-18') 'Monitor must start before sign-in'
Assert-That ($task.Settings.ExecutionTimeLimit -eq 'PT0S' -and $task.Settings.MultipleInstances -eq 2) 'Monitor must remain single-instance and untimed'
'All offline monitoring checks passed.'
