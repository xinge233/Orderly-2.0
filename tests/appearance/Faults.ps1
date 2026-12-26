#Requires -Version 7.4
param([string]$App='output/app')
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
Push-Location (Resolve-Path "$PSScriptRoot/../..")
try {
    . ./scripts/build/Environment.ps1
    $source=(Resolve-Path $App).Path
    $fixture=[IO.Directory]::CreateDirectory("$PWD/.dev/tests/damaged-$([guid]::NewGuid().ToString('N'))").FullName
    # Omit the bundled runtime. Only mutate fresh copies of trusted application resources.
    Get-ChildItem $source | Where-Object Name -ne 'runtime' | Copy-Item -Destination $fixture -Recurse
    $view=Join-Path $fixture 'ui/extensions/schedule/alternate'
    $hostHash=(Get-FileHash "$fixture/Orderly.exe").Hash
    $uiHash=(Get-FileHash "$fixture/ui/extensions/schedule/view.js").Hash
    foreach($mode in 'missing','incompatible','throws','controller') {
        $diag=[IO.Directory]::CreateDirectory("$fixture/test-$mode").FullName
        $steps=@(
            @{expect=@{'#review'=1}}
            @{click='#schedule';expect=@{'#new-event'=1}}
            @{click='#toggle-tone';expect=@{"[data-variant='default']"=1;'#new-event'=1;'.layout[data-tone=night]'=1;'[role=alert]'=1}}
            @{click='#files';expect=@{"[data-variant='alternate']"=1;'#pick-root'=1}}
        )
        if($mode -eq 'missing'){
            Rename-Item -LiteralPath "$view/view.css" -NewName 'unavailable.css'
        }
        if($mode -eq 'incompatible'){
            Copy-Item -LiteralPath "$source/ui/extensions/schedule/alternate/view.css" -Destination $view
            "export const contract={source:'schedule',variant:'alternate',viewApi:99};export default {}" |
                Set-Content "$view/view.js" -Encoding utf8
        }
        if($mode -eq 'throws'){
            "export const contract={source:'schedule',variant:'alternate',viewApi:1};export default {setup(){throw Error('fixture')}}" |
                Set-Content "$view/view.js" -Encoding utf8
        }
        if($mode -eq 'controller'){
            "export const manifest={id:'schedule',version:'0',viewApi:1,tools:[9,10],operations:[]}" |
                Set-Content "$fixture/ui/extensions/schedule/view.js" -Encoding utf8
            $steps=@(
                @{expect=@{'#review'=1;'[role=alert]'=1;'[data-summary]'=1}}
                @{click='#files';expect=@{'#pick-root'=1}}
            )
        }
        $case=Join-Path $diag 'case.json'
        ConvertTo-Json -InputObject $steps -Depth 6 | Set-Content $case -Encoding utf8
        $envVars=@{ORDERLY_DIAGNOSTICS=$diag;ORDERLY_SCENARIO=$case;DEEPSEEK_API_KEY=$null}
        $proc=Start-Process -FilePath "$fixture/Orderly.exe" -ArgumentList '--smoke' -WindowStyle Hidden -PassThru -Environment $envVars
        if(!$proc.WaitForExit(45000) -or $proc.ExitCode -ne 0) {
            if(Test-Path "$diag/error.log"){Get-Content "$diag/error.log"}
            throw "Failed $mode ($fixture)"
        }
        Write-Host "PASS isolated failure $mode"
    }
    if($hostHash -ne (Get-FileHash "$fixture/Orderly.exe").Hash -or
        $uiHash -ne (Get-FileHash "$source/ui/extensions/schedule/view.js").Hash){throw 'Unexpected build mutation'}
} finally {Pop-Location}
