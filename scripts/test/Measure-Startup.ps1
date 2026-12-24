param([ValidateRange(1,100)][int]$Count = 30)
$ErrorActionPreference = 'Stop'
$diag = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath("$PSScriptRoot/../../.dev/tests/startup")).FullName
$out = (Resolve-Path "$PSScriptRoot\..\..\output\app").Path
$previous = $env:ORDERLY_FRESH_PROFILE
try {
    foreach ($mode in 'warm','fresh') {
        $env:ORDERLY_FRESH_PROFILE = if ($mode -eq 'fresh') { '1' } else { '0' }
        $samples = foreach($i in 1..$Count) {
            $p = Start-Process -FilePath "$out\Orderly.exe" -ArgumentList '--measure' -WindowStyle Hidden -PassThru -Environment @{ ORDERLY_DIAGNOSTICS = $diag }
            if (!$p.WaitForExit(30000) -or $p.ExitCode -ne 0) { throw "Failed $mode round $i" }
            $sample = Get-Content -Tail 1 -LiteralPath "$diag\startup.jsonl" | ConvertFrom-Json
            if ($sample.pid -ne $p.Id -or $sample.startupMs -le 0 -or $sample.Current.Edition -ne '1.0') { throw 'Measurement missing' }
            $sample.startupMs
            Start-Sleep -Milliseconds 450
        }
        $sorted = @($samples | Sort-Object)
        [pscustomobject]@{
            mode=$mode
            count=$Count
            medianMs=($sorted[[math]::Floor(($Count-1)/2)] + $sorted[[math]::Floor($Count/2)])/2
            p95Ms=$sorted[[math]::Ceiling(0.95*$Count)-1]
            samples=$samples
        } | ConvertTo-Json | Tee-Object -FilePath "$diag\$mode.json"
    }
} finally { $env:ORDERLY_FRESH_PROFILE = $previous }
