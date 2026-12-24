param([ValidateRange(1,100)][int]$Count = 30)
$ErrorActionPreference = 'Stop'
$out = (Resolve-Path "$PSScriptRoot\..\artifacts\Orderly-P0").Path
$previous = $env:ORDERLY_FRESH_PROFILE
try {
    foreach ($mode in 'warm','fresh') {
        $env:ORDERLY_FRESH_PROFILE = if ($mode -eq 'fresh') { '1' } else { '0' }
        $samples = foreach($i in 1..$Count) {
            $p = Start-Process -FilePath "$out\Orderly.exe" -ArgumentList '--measure' -WindowStyle Hidden -PassThru
            if (!$p.WaitForExit(30000) -or $p.ExitCode -ne 0) { throw "Failed $mode round $i" }
            $sample = Get-Content -Tail 1 -LiteralPath "$out\diagnostics\startup.jsonl" | ConvertFrom-Json
            if ($sample.pid -ne $p.Id -or $sample.startupMs -le 0) { throw 'Measurement missing' }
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
        } | ConvertTo-Json | Tee-Object -FilePath "$out\diagnostics\$mode.json"
    }
} finally { $env:ORDERLY_FRESH_PROFILE = $previous }
