#Requires -Version 7.4
param([string]$App="output/app")
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
Push-Location "$PSScriptRoot/../.."
try {
    . ./scripts/build/Environment.ps1
    $source="$PSScriptRoot/notes"
    $temp=New-Item -Type Directory -Path ".dev/tests/third-$([guid]::NewGuid().ToString('N'))"
    $out="$temp/app"
    Copy-Item -LiteralPath $App -Destination $out -Recurse
    dotnet restore $source --locked-mode
    dotnet publish $source -c Release --no-restore -o "$temp/publish"
    $target="$out/ui/extensions/notes"
    $null=New-Item -Type Directory "$target/default" -Force
    Copy-Item "$temp/publish/notes.dll" "$out/features"
    Copy-Item "$source/actions.json" "$out/features/notes.json"
    Copy-Item "$source/controller.js" "$target/view.js"
    Copy-Item "$source/view.*" "$target/default"
    foreach ($step in 'with','without') {
        if ($step -eq 'without') {
            Move-Item -LiteralPath $target -Destination "$temp/removed"
            Move-Item -LiteralPath "$out/features/notes.dll","$out/features/notes.json" -Destination $temp.FullName
        }
        $diag="$temp/$step"
        $p=Start-Process "$out/Orderly.exe" -ArgumentList '--smoke' -WindowStyle Hidden -PassThru -Environment @{
            ORDERLY_DIAGNOSTICS=$diag;ORDERLY_SCENARIO="$source/$step.json"
        }
        if (!$p.WaitForExit(45000) -or $p.ExitCode) {
            if (Test-Path "$diag/error.log") { Get-Content "$diag/error.log" }
            throw "Extra module test failed $diag"
        }
        "PASS $step test module"
    }
} finally { Pop-Location }
