param([string]$App = "$PSScriptRoot\..\..\output\app",
    [ValidateRange(10,300)][int]$Seconds = 300)
$ErrorActionPreference = 'Stop'
$diag = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath("$PSScriptRoot/../../.dev/tests/idle")).FullName
$root = (Resolve-Path $App).Path
function Get-OrderlySample([int]$RootId) {
    $tree = Get-CimInstance Win32_Process -Property Name,ProcessId,ParentProcessId
    $ids = @($RootId)
    do {
        $extra = @($tree | Where-Object { $_.ParentProcessId -in $ids -and $_.ProcessId -notin $ids })
        $ids += @($extra | ForEach-Object { $_.ProcessId })
    } while ($extra.Count -gt 0)
    $perf = @(Get-CimInstance Win32_PerfRawData_PerfProc_Process | Where-Object { $_.IDProcess -in $ids })
    $details = @($perf | ForEach-Object {
        $process = Get-Process -Id $_.IDProcess -ErrorAction Stop
        [pscustomobject]@{
            name = $process.ProcessName
            pid = $process.Id
            privateMiB = [math]::Round($_.WorkingSetPrivate / 1MB, 2)
            cpuSeconds = $process.TotalProcessorTime.TotalSeconds
        }
    })
    if ('Calendar' -notin $details.name -or 'msedgewebview2' -notin $details.name -or 'Orderly' -notin $details.name) {
        throw 'Incomplete process sample'
    }
    [pscustomobject]@{
        time = [datetime]::UtcNow
        processes = $details
        privateMiB = ($details | Measure-Object -Property privateMiB -Sum).Sum
        cpuSeconds = ($details | Measure-Object -Property cpuSeconds -Sum).Sum
    }
}
$appProcess = Start-Process -FilePath "$root\Orderly.exe" -ArgumentList '--idle' -WindowStyle Hidden -PassThru -Environment @{ ORDERLY_DIAGNOSTICS = $diag }
try {
    Start-Sleep -Seconds 63
    $first = Get-OrderlySample $appProcess.Id
    $first | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$diag\first.json"
    "Initial private working set $($first.privateMiB) MiB"
    Start-Sleep -Seconds $Seconds
    $last = Get-OrderlySample $appProcess.Id
    if (Compare-Object $first.processes.pid $last.processes.pid) { throw 'Process tree changed during measurement' }
    $cpu = ($last.cpuSeconds - $first.cpuSeconds) * 100 / ($last.time - $first.time).TotalSeconds / [Environment]::ProcessorCount
    [pscustomobject]@{ first = $first; last = $last; cpuPercent = $cpu } |
        ConvertTo-Json -Depth 6 | Tee-Object -FilePath "$diag\idle.json"
} finally {
    if (!$appProcess.HasExited) {
        if (!$appProcess.CloseMainWindow()) {
            # The diagnostic window can have no shell handle. Stop only our --idle instance.
            if (!$appProcess.HasExited) { Stop-Process -InputObject $appProcess }
        }
        if (!$appProcess.WaitForExit(10000)) { throw 'Idle benchmark process did not exit.' }
    }
}
