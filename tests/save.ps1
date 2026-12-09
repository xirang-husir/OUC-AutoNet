# Windows PowerShell. Exercise the real installer with a temporary folder and an in-memory task.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$setup = Join-Path $root 'OUC-AutoNet-Setup.exe'
$app = [Reflection.Assembly]::LoadFrom($setup)
$tempParent = [IO.Path]::GetTempPath().TrimEnd('\')
$leaf = 'OUC-AutoNet-save-' + [Guid]::NewGuid().ToString('N')
$work = Join-Path $tempParent $leaf
$dir = Join-Path $work 'installed'
$worker = Join-Path $dir 'Connect.exe'
$backup = $worker + '.old'
$fixture = Join-Path $work 'fixture.exe'
$ready = [Threading.EventWaitHandle]::new($false, 'ManualReset', $leaf)
$stop = [Threading.EventWaitHandle]::new($false, 'ManualReset', ($leaf + '-stop'))
$child = $null

function Assert-That([bool]$ok, [string]$message) {
    if (-not $ok) { throw $message }
}

function Start-OldWorker {
    $null = $ready.Reset()
    $null = $stop.Reset()
    [IO.File]::Copy($fixture, $worker, $true)
    $process = Start-Process -FilePath $worker -ArgumentList $leaf -WindowStyle Hidden -PassThru
    Assert-That ($ready.WaitOne(8000)) 'Test worker did not start'
    return $process
}

try {
    $null = New-Item -ItemType Directory -Path $work
    $fixtureSource = Join-Path $work 'fixture.cs'
    [IO.File]::WriteAllText($fixtureSource, @'
using System.Threading;
class OldWorker {
    static void Main(string[] args) {
        using (var ready = EventWaitHandle.OpenExisting(args[0]))
        using (var stop = EventWaitHandle.OpenExisting(args[0] + "-stop")) {
            ready.Set();
            if (stop.WaitOne(30000)) Thread.Sleep(800);
        }
    }
}
'@)
    $compiler = Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
    & $compiler /nologo /target:winexe ("/out:" + $fixture) $fixtureSource
    if ($LASTEXITCODE) { throw 'Could not build the test worker' }

    Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Threading;
public class SaveTestTask {
    public int State { get; set; }
    public object Definition { get; set; }
    public EventWaitHandle Signal { get; set; }
    public void Stop(int flags) { State = 3; Signal.Set(); }
}
public class SaveTestFolder {
    public SaveTestTask Current { get; set; }
    public bool Reject { get; set; }
    public SaveTestTask GetTask(string name) {
        if (Current == null) throw new FileNotFoundException();
        return Current;
    }
    public void RegisterTaskDefinition(string name, object definition, int flags, string user, object pass, int logon, string acl) {
        if (Reject) throw new InvalidOperationException("simulated registration failure");
        Current = new SaveTestTask { State = 3, Definition = definition };
    }
    public void DeleteTask(string name, int flags) { Current = null; }
}
'@
    $defaults = $app.GetType('OucAutoNet.Defaults')
    $defaults.GetField('EditMutexName').SetValue($null, ('Local\' + $leaf + '-setup'))
    $defaults.GetField('Directory').SetValue($null, $dir)
    $defaults.GetField('Worker').SetValue($null, $worker)
    $defaults.GetField('StatusFile').SetValue($null, (Join-Path $dir 'last-run.txt'))
    $type = $app.GetType('OucAutoNet.Startup')
    $startup = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($type)
    $scheduler = New-Object -ComObject Schedule.Service
    $scheduler.Connect()
    $folder = New-Object SaveTestFolder
    $fields = [Reflection.BindingFlags]'Instance,NonPublic'
    $type.GetField('service', $fields).SetValue($startup, $scheduler)
    $type.GetField('folder', $fields).SetValue($startup, $folder)
    $cfg = [Activator]::CreateInstance($app.GetType('OucAutoNet.Settings'))
    $cfg.Ssid = 'OUC-AUTO'
    $startup.Install($cfg)

    # Stop reports READY immediately; the old executable stays mapped for another 800 ms.
    $child = Start-OldWorker
    $folder.Current.State = 4
    $folder.Current.Signal = $stop
    $cfg.Ssid = 'OUC-WIFI'
    $cfg.PortalHost = 'xha.ouc.edu.cn'
    $cfg.Account = 'fixture'
    $cfg.Password = 'fixture'
    $startup.Install($cfg)
    Assert-That ($startup.Read().Ssid -eq 'OUC-WIFI' -and !(Test-Path -LiteralPath $backup)) 'First reconfiguration did not finish'
    Assert-That ($child.WaitForExit(1500)) 'Old worker still running after save'
    $child.Dispose()
    $child = $null

    # An earlier installer can leave the running image under the .old name.
    $child = Start-OldWorker
    [IO.File]::Copy($setup, $worker + '.new')
    [IO.File]::Replace($worker + '.new', $worker, $backup)
    try { [IO.File]::Delete($backup); throw 'Expected Windows to reject deletion of the running image' }
    catch { if ($_.Exception.GetBaseException() -isnot [UnauthorizedAccessException]) { throw } }
    $null = $stop.Set()
    $startup.Install($cfg)
    Assert-That (!(Test-Path -LiteralPath $backup) -and !(Test-Path -LiteralPath ($worker + '.new'))) 'Legacy backup survived the first save'
    Assert-That ($child.WaitForExit(1500)) 'Retired image was not released'
    $child.Dispose()
    $child = $null

    # A genuine registration failure must still restore the previous program and configuration.
    [IO.File]::Copy($fixture, $worker, $true)
    $folder.Reject = $true
    $cfg.Ssid = 'OUC-AUTO'
    try { $startup.Install($cfg); throw 'Expected task registration to fail' }
    catch { if ($_.Exception.GetBaseException().Message -ne 'simulated registration failure') { throw } }
    Assert-That ($startup.Read().Ssid -eq 'OUC-WIFI') 'Old task data lost on rollback'
    Assert-That ([Collections.StructuralComparisons]::StructuralEqualityComparer.Equals([IO.File]::ReadAllBytes($fixture), [IO.File]::ReadAllBytes($worker))) 'Old program lost on rollback'
    $folder.Reject = $false

    # An actual write denial must not be turned into a successful save.
    $attributes = [IO.File]::GetAttributes($worker)
    try {
        [IO.File]::SetAttributes($worker, $attributes -bor [IO.FileAttributes]::ReadOnly)
        try { $startup.Install($cfg); throw 'Read-only worker unexpectedly replaced' }
        catch { if ($_.Exception.GetBaseException() -isnot [UnauthorizedAccessException]) { throw } }
        Assert-That ($startup.Read().Ssid -eq 'OUC-WIFI') 'Permission failure changed the task'
    } finally { [IO.File]::SetAttributes($worker, $attributes) }

    $child = Start-OldWorker
    $folder.Current.State = 4
    $folder.Current.Signal = $stop
    $startup.Remove()
    Assert-That ($null -eq $folder.Current -and !(Test-Path -LiteralPath $dir)) 'Removal left an active task or files'
    $startup.Remove()
    'First-save replacement, locked legacy backup, rollback, real write denial and running-worker removal passed.'
} finally {
    $null = $stop.Set()
    if ($child) { $null = $child.WaitForExit(8000); $child.Dispose() }
    $ready.Dispose()
    $stop.Dispose()
    $actual = (Resolve-Path -LiteralPath $work).Path
    if ([IO.Path]::GetDirectoryName($actual) -ne $tempParent -or [IO.Path]::GetFileName($actual) -ne $leaf) { throw 'Unexpected test directory' }
    Remove-Item -LiteralPath $actual -Recurse -Force
}
