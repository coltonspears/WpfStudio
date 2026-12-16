<#
.SYNOPSIS
Starts published packages several times each and reports what their performance logs say about the start.
.DESCRIPTION
Every start gets a new, empty data folder (WPFSTUDIO_DATA_DIRECTORY) and no workspace, so starts are alike. The packages
take turns, and the order of the turns alternates between rounds, so that neither always starts on a machine the other
has just used. The first round is listed but left out of the summary: it reads the package's files for the first time.

The figures are the application's own: the `startup` lines of Logs/performance.log, each the time since the process
started, and the longest `ui wait` of the start. See docs/performance-tracing.md.
.EXAMPLE
./tools/Measure-Startup.ps1
Starts artifacts/WpfStudio nine times.
.EXAMPLE
./tools/Measure-Startup.ps1 -Package 'Before=C:\packages\before', 'After=artifacts\WpfStudio' -Rounds 15
Compares two packages.
#>
[CmdletBinding()]
param(
    # One or more packages as Name=Folder; a folder alone is named after itself.
    [string[]]$Package = @('WpfStudio=' + (Join-Path $PSScriptRoot '../artifacts/WpfStudio')),
    [ValidateRange(2, 50)][int]$Rounds = 9,
    # How long a start is left alone after it reported itself initialized, so that what it began in the background is over before the next start.
    [ValidateRange(0, 60)][int]$SettleSeconds = 4,
    [ValidateRange(10, 600)][int]$TimeoutSeconds = 120,
    # Where to write every start's figures as JSON. Nothing is written without it.
    [string]$OutputPath
)
$ErrorActionPreference = 'Stop'

$packages = [ordered]@{}
foreach ($entry in $Package) {
    $name, $folder = if ($entry -match '^([^=\\/:]+)=(.+)$') { $Matches[1], $Matches[2] } else { (Split-Path $entry -Leaf), $entry }
    $executable = Join-Path ([IO.Path]::GetFullPath($folder)) 'WpfStudio.exe'
    if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) { throw "Published application missing: $executable. Run tools/Publish.ps1 first." }
    $packages[$name] = $executable
}
$root = Join-Path ([IO.Path]::GetTempPath()) ('WpfStudio-startup-' + [Guid]::NewGuid().ToString('N'))

function ConvertTo-Milliseconds([string]$Number, [string]$Unit) {
    [double]::Parse($Number, [Globalization.CultureInfo]::InvariantCulture) * $(switch ($Unit) { 'ms' { 1 } 's' { 1000 } default { 60000 } })
}

# The startup lines by stage, and the longest wait of the UI thread, of one performance log.
function Read-Start([string]$Log) {
    $stages = [ordered]@{}
    $wait = $null
    $lines = @()
    if (Test-Path -LiteralPath $Log) {
        # The application is still writing: read without keeping it from doing so.
        try {
            $stream = [IO.FileStream]::new($Log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]'ReadWrite, Delete')
            try { $lines = [IO.StreamReader]::new($stream).ReadToEnd() -split "`r?`n" } finally { $stream.Dispose() }
        } catch [IO.IOException] { }
    }
    foreach ($line in $lines) {
        # Only the lines written as things happened; the report at the end repeats them as a table.
        if ($line -notmatch '^\d{4}-\d\d-\d\d ') { continue }
        if ($line -match '\sstartup\s+([\d.]+) (ms|s|min)\s+(.+), since the process started') { $stages[$Matches[3]] = ConvertTo-Milliseconds $Matches[1] $Matches[2] }
        elseif ($line -match '\sui wait\s+([\d.]+) (ms|s|min)\s+UI thread ·') {
            $value = ConvertTo-Milliseconds $Matches[1] $Matches[2]
            if ($null -eq $wait -or $value -gt $wait) { $wait = $value }
        }
    }
    [pscustomobject]@{ Stages = $stages; UiWait = $wait; Lines = $lines }
}

function Start-Once([string]$Name, [int]$Round) {
    $data = Join-Path $root "$Name-$Round"
    $log = Join-Path $data 'Logs/performance.log'
    $start = [Diagnostics.ProcessStartInfo]::new($packages[$Name])
    $start.WorkingDirectory = Split-Path $packages[$Name] -Parent
    $start.UseShellExecute = $false
    # For the child only: the data folder of the person measuring is neither read nor changed.
    $start.Environment['WPFSTUDIO_DATA_DIRECTORY'] = $data
    $process = [Diagnostics.Process]::Start($start)
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
        $read = Read-Start $log
        while ([DateTime]::UtcNow -lt $deadline -and -not $process.HasExited -and -not $read.Stages.Contains('shell initialized')) {
            Start-Sleep -Milliseconds 250
            $read = Read-Start $log
        }
        Start-Sleep -Seconds $SettleSeconds
        $read = Read-Start $log
        $end = 'had exited'
        if (-not $process.HasExited) {
            $process.Refresh()
            if ($process.CloseMainWindow() -and $process.WaitForExit(30000)) { $end = 'closed' } else { $process.Kill($true); $process.WaitForExit(10000) | Out-Null; $end = 'killed' }
        }
    } finally { $process.Dispose() }
    Start-Sleep -Seconds 1
    [pscustomobject]@{ Name = $Name; Round = $Round; Stages = $read.Stages; UiWait = $read.UiWait; End = $end; Lines = $read.Lines; Data = $data }
}

function Get-Median([double[]]$Values) {
    $sorted = @($Values | Sort-Object)
    if ($sorted.Count -eq 0) { return $null }
    if ($sorted.Count % 2) { return $sorted[($sorted.Count - 1) / 2] }
    ($sorted[$sorted.Count / 2 - 1] + $sorted[$sorted.Count / 2]) / 2
}

$results = @()
try {
    foreach ($round in 1..$Rounds) {
        $names = @($packages.Keys)
        if ($round % 2 -eq 0) { [array]::Reverse($names) }
        foreach ($name in $names) {
            $result = Start-Once $name $round
            $results += $result
            $stages = ($result.Stages.GetEnumerator() | ForEach-Object { "$($_.Key) $([int]$_.Value)" }) -join ', '
            Write-Host ("start {0} round {1}: {2}; longest UI wait {3} ms ({4})" -f $name, $round, $stages, $result.UiWait, $result.End)
            if (-not $result.Stages.Contains('window shown')) {
                $result.Lines | Select-Object -First 60 | Write-Host
                $fault = Join-Path $result.Data 'startup-error.log'
                if (Test-Path -LiteralPath $fault) { Get-Content -LiteralPath $fault -TotalCount 60 | Write-Host }
                throw "$name did not report its start."
            }
            if ($round -eq 1) { Write-Host "---- $name, the first start's log"; $result.Lines | Select-Object -First 60 | Write-Host; Write-Host '----' }
        }
    }
} finally {
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue }
}

$summary = foreach ($name in $packages.Keys) {
    $later = @($results | Where-Object { $_.Name -eq $name -and $_.Round -gt 1 })
    $stageNames = @($later | ForEach-Object { $_.Stages.Keys } | Select-Object -Unique)
    foreach ($stage in $stageNames + 'longest UI wait') {
        $values = [double[]]@($later | ForEach-Object { if ($stage -eq 'longest UI wait') { $_.UiWait } else { $_.Stages[$stage] } } | Where-Object { $null -ne $_ })
        if ($values.Count -eq 0) { continue }
        [pscustomobject]@{ Package = $name; Measure = $stage; Starts = $values.Count; MedianMs = [int](Get-Median $values); LeastMs = [int]($values | Measure-Object -Minimum).Minimum; MostMs = [int]($values | Measure-Object -Maximum).Maximum }
    }
}
Write-Host "Starts 2 to $Rounds of each package, milliseconds since the process started:"
$summary | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
if ($OutputPath) {
    $report = [ordered]@{
        machine = [ordered]@{ processors = [Environment]::ProcessorCount; os = [Environment]::OSVersion.VersionString; runtime = [Runtime.InteropServices.RuntimeInformation]::FrameworkDescription }
        rounds = $Rounds
        starts = @($results | ForEach-Object { [ordered]@{ package = $_.Name; round = $_.Round; stages = $_.Stages; longestUiWaitMs = $_.UiWait; end = $_.End } })
        summary = @($summary)
    }
    $target = [IO.Path]::GetFullPath($OutputPath)
    New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
    [IO.File]::WriteAllText($target, ($report | ConvertTo-Json -Depth 6), [Text.UTF8Encoding]::new($false))
}
