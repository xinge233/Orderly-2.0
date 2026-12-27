#Requires -Version 7.4
param([switch]$Long,[string]$App="$PSScriptRoot/../../output/app")
$ErrorActionPreference='Stop'
$diag = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath("$PSScriptRoot/../../.dev/tests/tray-$([guid]::NewGuid().ToString('N'))")).FullName
$proc=Start-Process -FilePath "$App/Orderly.exe" -ArgumentList '--idle' -WindowStyle Hidden -PassThru -Environment @{
    ORDERLY_DIAGNOSTICS=$diag; ORDERLY_TRAY_TEST='1'; ORDERLY_TRAY_LONG=[int]$Long.IsPresent
}
try {
    for ($i=0;$i -lt 120 -and !$proc.HasExited -and !(Test-Path "$diag/released");$i++) { Start-Sleep -Milliseconds 250 }
    if (!(Test-Path "$diag/released")) { throw "No release. See $diag" }
    Start-Sleep -Seconds ($Long ? 62 : 4)
    $tree=Get-CimInstance Win32_Process -Property ProcessId,ParentProcessId
    $ids=@($proc.Id)
    do {
        $added=@($tree|Where-Object {$_.ParentProcessId -in $ids -and $_.ProcessId -notin $ids})
        $ids+=@($added|ForEach-Object {$_.ProcessId})
    } while ($added.Count)
    $sample=@(Get-CimInstance Win32_PerfRawData_PerfProc_Process|Where-Object {$_.IDProcess -in $ids})
    if ($proc.Id -notin $sample.IDProcess) { throw 'Host not sampled' }
    $mb=[Math]::Round(($sample|Measure-Object WorkingSetPrivate -Sum).Sum / 1MB,2)
    if (!$proc.WaitForExit(40000) -or $proc.ExitCode -ne 0 -or !(Test-Path "$diag/restored")) {throw "No resume. See $diag"}
    Get-Content "$diag/restored"
    "Tray private working set $mb MiB ($($sample.Name -join ', '))"
    if ($sample.Name -match 'msedgewebview2|Orderly.Worker') {throw 'Renderer or worker leaked'}
} finally {
    if (!$proc.HasExited) {$proc.Kill($true)}
    if (Test-Path "$diag/error.log") { Get-Content "$diag/error.log" }
}
