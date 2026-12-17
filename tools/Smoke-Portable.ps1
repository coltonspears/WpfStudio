<#
.SYNOPSIS
Starts the published Windows application with isolated settings, measures its first idle shell, and closes it.
.DESCRIPTION
Exercises the real executable, App.OnStartup, DI composition, XAML resources, and shutdown. Fails if the application
wrote a startup, shutdown or unhandled-exception log.
No workspace, debugger, terminal session, or SQL connection is opened. Timing includes process startup
but does not assert a cold OS file cache, first-ever .NET initialization, or completed semantic analysis.

Two start times are reported. ProcessStartToIdleShellMs is this script's: from starting the process until its main
window exists and answers a message, found by looking every 50 ms. WindowShownMs and ShellInitializedMs are the
application's own, from the report it writes as it closes: the time since its process started at which showing the
window returned, and at which the shell had finished initializing. They are empty for a build that writes no report.
#>
[CmdletBinding()]
param(
    [string]$ApplicationDirectory = (Join-Path $PSScriptRoot '../artifacts/WpfStudio'),
    [string]$OutputPath = (Join-Path $PSScriptRoot '../artifacts/performance/portable-smoke.json'),
    [ValidateRange(5, 120)][int]$StartupTimeoutSeconds = 30,
    [ValidateRange(5, 60)][int]$ShutdownTimeoutSeconds = 15,
    # Where to keep the report the application writes about its own session as it closes: its start times and what its
    # UI thread ran, by name. The report is in the isolated profile, which this script removes.
    [string]$PerformanceLogPath
)

$ErrorActionPreference = 'Stop'
$applicationRoot = [IO.Path]::GetFullPath($ApplicationDirectory)
$executable = Join-Path $applicationRoot 'WpfStudio.exe'
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) { throw "Published application missing: $executable. Run tools/Publish.ps1 first." }
$reportPath = [IO.Path]::GetFullPath($OutputPath)
$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar)
$profileDirectory = [IO.Path]::GetFullPath((Join-Path $temporaryRoot ('WpfStudio-portable-smoke-' + [Guid]::NewGuid().ToString('N'))))
New-Item -ItemType Directory -Path $profileDirectory | Out-Null

# EnumWindows includes hidden HWNDs; Process.MainWindowHandle can exclude a hidden launch.
if (-not ('WpfStudio.PortableSmoke.Native' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
namespace WpfStudio.PortableSmoke
{
    public sealed class WindowInfo
    {
        public IntPtr Handle { get; set; }
        public string Title { get; set; }
    }
    public static class Native
    {
        private delegate bool Callback(IntPtr window, IntPtr parameter);
        [DllImport("user32.dll")] private static extern bool EnumWindows(Callback callback, IntPtr parameter);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint milliseconds, out IntPtr result);
        public static WindowInfo[] Windows(int processId)
        {
            var result = new List<WindowInfo>();
            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out uint owner);
                if (owner == processId)
                {
                    var title = new StringBuilder(2048);
                    GetWindowText(window, title, title.Capacity);
                    result.Add(new WindowInfo { Handle = window, Title = title.ToString() });
                }
                return true;
            }, IntPtr.Zero);
            return result.ToArray();
        }
        // WM_NULL does nothing, and is answered only when the window's thread next reads its messages. The window exists
        // from early in showing it, while its thread is still laying it out, so its existence alone says too little.
        public static bool Answers(IntPtr window, int milliseconds)
        {
            IntPtr result;
            return SendMessageTimeout(window, 0x0000, IntPtr.Zero, IntPtr.Zero, 0x0002, (uint)milliseconds, out result) != IntPtr.Zero;
        }
        public static bool RequestClose(IntPtr window, int processId)
        {
            GetWindowThreadProcessId(window, out uint owner);
            return owner == processId && PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
        }
    }
}
'@
}

function Test-OwnedProcessIdentity([datetime]$ParentStartedUtc, [datetime]$ObservedChildStartedUtc, [datetime]$ActualChildStartedUtc) {
    # Win32_Process retains a dead parent's numeric ID. A newer process can inherit
    # that ID without owning any of its old children. CIM timestamps truncate to
    # microseconds; compare with the pinned handle at that exact precision.
    $actualTicks = $ActualChildStartedUtc.ToUniversalTime().Ticks
    $observedTicks = $ObservedChildStartedUtc.ToUniversalTime().Ticks
    return $actualTicks -ge $ParentStartedUtc.ToUniversalTime().Ticks -and
        ($actualTicks - ($actualTicks % 10)) -eq ($observedTicks - ($observedTicks % 10))
}

function Get-OwnedDescendants([Diagnostics.Process]$ParentProcess, [Collections.Generic.HashSet[int]]$Visited = $null, [int]$Depth = 0) {
    if ($ParentProcess.HasExited) { return }
    if (-not $Visited) { $Visited = [Collections.Generic.HashSet[int]]::new() }
    if (-not $Visited.Add($ParentProcess.Id)) { return }
    if ($Depth -gt 64 -or $Visited.Count -gt 4096) { throw 'Process ownership discovery exceeded its depth or process limit.' }
    [void]$ParentProcess.Handle
    $parentStarted = $ParentProcess.StartTime.ToUniversalTime()
    $parentId = $ParentProcess.Id
    foreach ($child in @(Get-CimInstance -ClassName Win32_Process -Filter "ParentProcessId = $parentId")) {
        if (-not $child.CreationDate -or $child.CreationDate.ToUniversalTime() -lt $parentStarted) { continue }
        $ownedProcess = $null
        $accepted = $false
        try {
            $ownedProcess = [Diagnostics.Process]::GetProcessById([int]$child.ProcessId)
            # Pin the process object before checking identity or retaining it for cleanup.
            [void]$ownedProcess.Handle
            $started = $ownedProcess.StartTime.ToUniversalTime()
            if ($ownedProcess.HasExited -or -not (Test-OwnedProcessIdentity $parentStarted $child.CreationDate $started)) { continue }
            $record = [pscustomobject]@{ Process = $ownedProcess; Id = $ownedProcess.Id; Name = $ownedProcess.ProcessName; StartedUtc = $started }
            $accepted = $true
            $record
            Get-OwnedDescendants -ParentProcess $ownedProcess -Visited $Visited -Depth ($Depth + 1)
        } catch [ArgumentException] { } catch [InvalidOperationException] { } catch [ComponentModel.Win32Exception] { }
        finally { if ($ownedProcess -and -not $accepted) { $ownedProcess.Dispose() } }
    }
}

function Get-ReportedStartupMs([string]$LogPath, [string]$Name) {
    # The application's line for it reads "... shell  startup          1.91 s  window shown, since the process started".
    $line = Select-String -LiteralPath $LogPath -Pattern ('startup\s+([0-9.]+) (ms|s|min)\s+' + [regex]::Escape($Name)) | Select-Object -First 1
    if (-not $line) { return $null }
    $value = [double]::Parse($line.Matches[0].Groups[1].Value, [Globalization.CultureInfo]::InvariantCulture)
    $scale = switch ($line.Matches[0].Groups[2].Value) { 'ms' { 1 } 's' { 1000 } default { 60000 } }
    return [int][Math]::Round($value * $scale)
}

$appProcess = $null
$trackedChildren = @()
$mainWindow = $null
$idle = $false
$failure = $null
try {
    $start = [Diagnostics.ProcessStartInfo]::new($executable)
    $start.WorkingDirectory = $applicationRoot
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    # Child-only override: no mutation, backup, or restoration of the user's existing profile.
    $start.Environment['WPFSTUDIO_DATA_DIRECTORY'] = $profileDirectory
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $appProcess = [Diagnostics.Process]::Start($start)
    [void]$appProcess.Handle
    while ($clock.Elapsed.TotalSeconds -lt $StartupTimeoutSeconds) {
        if ($appProcess.HasExited) { throw "WpfStudio exited during startup with code $($appProcess.ExitCode)." }
        $windows = @([WpfStudio.PortableSmoke.Native]::Windows($appProcess.Id))
        if ($windows.Title -contains 'WpfStudio could not start') { throw 'The actual application displayed its startup error dialog.' }
        $mainWindow = $windows | Where-Object Title -EQ 'WpfStudio' | Select-Object -First 1
        # WaitForInputIdle is true from the first time the process waited for input, which is before its window exists.
        $idle = $mainWindow -and $appProcess.WaitForInputIdle(100) -and [WpfStudio.PortableSmoke.Native]::Answers($mainWindow.Handle, 100)
        if ($idle) { break }
        Start-Sleep -Milliseconds 50
    }
    if (-not $idle) { throw "No idle WpfStudio main window appeared within $StartupTimeoutSeconds seconds." }
    $startupMs = [Math]::Round($clock.Elapsed.TotalMilliseconds)
    # Allow asynchronous empty-profile initialization to settle before checking errors and memory.
    Start-Sleep -Milliseconds 250
    $appProcess.Refresh()
    if ($appProcess.HasExited) { throw 'WpfStudio exited immediately after showing its shell.' }
    $startupError = Join-Path $profileDirectory 'startup-error.log'
    if (Test-Path -LiteralPath $startupError) { throw (Get-Content -LiteralPath $startupError -Raw) }
    $workingSet = $appProcess.WorkingSet64
    $privateBytes = $appProcess.PrivateMemorySize64
    $trackedChildren = @(Get-OwnedDescendants -ParentProcess $appProcess)
    $shutdown = [Diagnostics.Stopwatch]::StartNew()
    if (-not [WpfStudio.PortableSmoke.Native]::RequestClose($mainWindow.Handle, $appProcess.Id)) { throw 'Could not request graceful closure of the main window.' }
    if (-not $appProcess.WaitForExit($ShutdownTimeoutSeconds * 1000)) { throw "WpfStudio did not close gracefully within $ShutdownTimeoutSeconds seconds." }
    $shutdownMs = [Math]::Round($shutdown.Elapsed.TotalMilliseconds)
    if ($appProcess.ExitCode -ne 0) { throw "WpfStudio exited with code $($appProcess.ExitCode)." }
    $shutdownError = Join-Path $profileDirectory 'shutdown-error.log'
    if (Test-Path -LiteralPath $shutdownError) { throw (Get-Content -LiteralPath $shutdownError -Raw) }
    # An exception nothing handled is reported in the status bar and written here, and the application carries on.
    # Starting and closing with an empty profile must not cause one.
    $unhandledError = Get-ChildItem -LiteralPath $profileDirectory -Recurse -File -Filter 'unhandled-error.log' | Select-Object -First 1
    if ($unhandledError) { throw ("The application reported an unhandled exception:`n" + (Get-Content -LiteralPath $unhandledError.FullName -Raw)) }
    foreach ($child in $trackedChildren) {
        if (-not $child.Process.WaitForExit(5000)) { throw "Owned child process did not exit: $($child.Name) ($($child.Id))." }
    }
    if (-not (Test-Path -LiteralPath (Join-Path $profileDirectory 'settings.json'))) {
        throw 'The isolated profile was not saved. Confirm this package supports WPFSTUDIO_DATA_DIRECTORY and completed normal shutdown.'
    }
    $performanceLog = Get-ChildItem -LiteralPath $profileDirectory -Recurse -File -Filter 'performance.log' | Select-Object -First 1
    $windowShownMs = if ($performanceLog) { Get-ReportedStartupMs $performanceLog.FullName 'window shown, since the process started' }
    $shellInitializedMs = if ($performanceLog) { Get-ReportedStartupMs $performanceLog.FullName 'shell initialized, since the process started' }
    if ($PerformanceLogPath) {
        if (-not $performanceLog) { throw 'The application wrote no performance report as it closed.' }
        $performanceTarget = [IO.Path]::GetFullPath($PerformanceLogPath)
        New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($performanceTarget)) -Force | Out-Null
        Copy-Item -LiteralPath $performanceLog.FullName -Destination $performanceTarget -Force
    }
    $report = [ordered]@{
        Label = 'Actual portable executable: process start to a main-window HWND that answers a message; isolated empty profile. OS/.NET caches may be warm; no workspace or optional feature initialized. WindowShownMs and ShellInitializedMs are the application''s own times since its process started.'
        Executable = $executable
        ProcessId = $appProcess.Id
        MainWindowTitle = $mainWindow.Title
        ProcessStartToIdleShellMs = $startupMs
        WindowShownMs = $windowShownMs
        ShellInitializedMs = $shellInitializedMs
        ShellWorkingSetBytes = $workingSet
        ShellPrivateBytes = $privateBytes
        GracefulShutdownMs = $shutdownMs
        ExitCode = $appProcess.ExitCode
        OwnedChildrenObserved = @($trackedChildren | ForEach-Object { [ordered]@{ Id = $_.Id; Name = $_.Name; StartedUtc = $_.StartedUtc } })
        OwnedChildrenExited = $true
        IsolatedProfileSaved = $true
        CapturedUtc = [DateTime]::UtcNow
    }
    New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($reportPath)) -Force | Out-Null
    $report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $reportPath -Encoding utf8
    [pscustomobject]$report
    Write-Host "Portable smoke passed. Report: $reportPath"
} catch {
    $failure = $_
} finally {
    # Cleanup is restricted to this invocation's process handles and randomly named temporary profile.
    if ($appProcess) {
        if (-not $appProcess.HasExited) {
            foreach ($ownedWindow in [WpfStudio.PortableSmoke.Native]::Windows($appProcess.Id)) { [void][WpfStudio.PortableSmoke.Native]::RequestClose($ownedWindow.Handle, $appProcess.Id) }
            if (-not $appProcess.WaitForExit(3000)) {
                $trackedChildren += @(Get-OwnedDescendants -ParentProcess $appProcess)
                $appProcess.Kill(); [void]$appProcess.WaitForExit(5000)
            }
        }
        $appProcess.Dispose()
    }
    foreach ($child in $trackedChildren) {
        try { if (-not $child.Process.HasExited) { $child.Process.Kill(); [void]$child.Process.WaitForExit(5000) } }
        finally { $child.Process.Dispose() }
    }
    $resolvedProfile = [IO.Path]::GetFullPath($profileDirectory)
    $allowedPrefix = $temporaryRoot + [IO.Path]::DirectorySeparatorChar
    if (-not $resolvedProfile.StartsWith($allowedPrefix, [StringComparison]::OrdinalIgnoreCase) -or -not ([IO.Path]::GetFileName($resolvedProfile)).StartsWith('WpfStudio-portable-smoke-', [StringComparison]::Ordinal)) {
        throw "Refusing cleanup outside the owned smoke profile: $resolvedProfile"
    }
    if (Test-Path -LiteralPath $resolvedProfile) { Remove-Item -LiteralPath $resolvedProfile -Recurse -Force }
}
if ($failure) { throw $failure }
