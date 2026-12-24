param([string]$App = "$PSScriptRoot\..\..\output\app", [switch]$FrameworkOnly)
$ErrorActionPreference = 'Stop'
$case = if ($FrameworkOnly) { 'empty' } else { 'calendar' }
$diag = [IO.Path]::GetFullPath("$PSScriptRoot\..\..\.dev\tests\$case-$([guid]::NewGuid().ToString('N'))")
$envVars = @{
    ORDERLY_DIAGNOSTICS = $diag
    ORDERLY_SCENARIO = (Resolve-Path "$PSScriptRoot\..\..\tests\desktop\$case.json").Path
}
$proc = Start-Process -FilePath "$App\Orderly.exe" -ArgumentList '--smoke' -WindowStyle Hidden -PassThru -Environment $envVars
if (!$proc.WaitForExit(45000) -or $proc.ExitCode -ne 0) {
    if (Test-Path "$diag/error.log") { Get-Content "$diag/error.log" }
    throw "Desktop test failed. See $diag"
}
Get-Content "$diag/smoke.txt"
Write-Host "Evidence $diag"
