#Requires -Version 7.4
[CmdletBinding()]
param([string]$App='output/app',[ValidateRange(2,200)][int]$Rounds=100)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$root=(Resolve-Path "$PSScriptRoot/../..").Path
Push-Location $root
try {
    . ./scripts/build/Environment.ps1
    $App=(Resolve-Path $App).Path
    $dir=[IO.Directory]::CreateDirectory("$root/.dev/tests/ui-$([guid]::NewGuid().ToString('N'))").FullName
    Write-Host "Evidence $dir"
    node tests/appearance/policy.mjs
    dotnet run --no-build -c Release --project tests/workspace -- $App --appearance-fixture $dir
    function Start-Scenario([string]$Case,[array]$Steps,[switch]$Safe) {
        $scenario=Join-Path $dir "$Case.json"
        ConvertTo-Json -InputObject $Steps -Depth 6 | Set-Content -LiteralPath $scenario -Encoding utf8
        $envVars=@{ORDERLY_DIAGNOSTICS=$dir;ORDERLY_SCENARIO=$scenario;DEEPSEEK_API_KEY=$null}
        $flags=if($Safe){'--smoke --safe-mode'}else{'--smoke'}
        $proc=Start-Process -FilePath "$App/Orderly.exe" -ArgumentList $flags -WindowStyle Hidden -PassThru -Environment $envVars
        if(!$proc.WaitForExit(100000) -or $proc.ExitCode -ne 0){
            if(Test-Path "$dir/error.log"){Get-Content "$dir/error.log"}
            throw "Desktop check failed in $Case"
        }
        Get-Content "$dir/smoke.txt"
    }
    $draft='Synthetic draft'
    $steps=@(
        @{expect=@{'#review'=1;'.lines'=2;'[role=alert]'=0};capture='day'}
        @{click='#appearance';expect=@{'#use-night'=1};capture='settings'}
        @{click='#use-user-clock';expect=@{'[role=alert]'=0;'.current #use-user-clock'=1}}
        @{click='#enable-user-clock';expect=@{'.current #use-harbor'=1;'#use-user-clock'=0}}
        @{click='#use-user-pine';expect=@{'.current #use-user-pine'=1}}
        @{click='#files';expect=@{'.tiles'=1}}
        @{click='.tile';expect=@{'.chosen'=1}}
        @{click='#home';expect=@{'#review'=1}}
        @{click='#toggle-tone';expect=@{"[data-tone='night'].layout"=1};capture='night'}
        @{click='#files';expect=@{'.chosen'=1};capture='gallery'}
        @{click='#schedule';expect=@{'.moment'=3};capture='river'}
        @{click='#new-event';expect=@{'#event-title'=1}}
        @{input='#event-title';value=$draft;focus='event-title';expect=@{'#event-title'=1}}
    )
    for($i=1;$i -le $Rounds;$i++){
        $variant=if($i%2){'default'}else{'alternate'}
        $steps+=@{click='#toggle-tone';checkValue='#event-title';value=$draft;focus='event-title';metrics=($i -eq 1 -or $i%10 -eq 0)
            expect=@{"[data-variant='$variant']"=1;'link[data-view]'=2;'#event-title'=1;'[role=alert]'=0}}
    }
    $steps+=@(
        @{click='#appearance';expect=@{'#lock-schedule'=1}}
        @{click='#use-night';expect=@{'.current #use-night'=1}}
        @{click='#lock-schedule';expect=@{"#lock-schedule[aria-pressed=true]"=1}}
        @{click='#use-harbor';expect=@{'.current #use-harbor'=1}}
        @{click='#schedule';expect=@{'.moment'=3};checkValue='#event-title';value=$draft}
        @{click='#appearance';expect=@{'#lock-schedule'=1}}
        @{click='#lock-schedule';expect=@{"#lock-schedule[aria-pressed=false]"=1}}
        @{input='#select-schedule';value='schedule-alternate';expect=@{'[role=alert]'=0}}
        @{click='#reduce';expect=@{'.layout.still'=1}}
        @{click='#contrast';expect=@{'.layout.contrast'=1}}
        @{click='#schedule';expect=@{'.moment'=3};value=$draft;checkValue='#event-title'}
        @{click='#close-form';expect=@{'#event-title'=0}}
        @{click='#home';expect=@{'#review'=1};zoom=1;metrics=$true}
    )
    foreach($zoom in 1.25,1.5,1.75,2.0) {
        $steps+=@{zoom=$zoom;metrics=$true;expect=@{'[data-summary]'=2;'[role=alert]'=0}}
    }
    Start-Scenario 'appearance' $steps
    $metrics=Get-Content "$dir/appearance.jsonl" | ConvertFrom-Json
    if($metrics|Where-Object {$_.ui.styles -ne 2 -or $_.ui.overflow -gt 1}) {throw 'Style count or home layout unstable.'}
    Start-Scenario 'restart' @(
        @{expect=@{'.layout.still.contrast'=1}}
        @{click='#schedule';expect=@{'.moment'=3}}
        @{click='#appearance';expect=@{'#select-schedule'=1};value='schedule-alternate';checkValue='#select-schedule'}
        @{click='#reset-theme';expect=@{'.layout.contrast'=0}}
    )
    # P5.3: a third, non-legacy variant is listed dynamically and can be chosen manually.
    Start-Scenario 'month' @(
        @{click='#appearance';expect=@{'#select-schedule'=1}}
        @{input='#select-schedule';value='schedule-month';expect=@{'[role=alert]'=0}}
        @{click='#schedule';expect=@{'[data-variant=month]'=1;'.month-board'=1;'.month-cell'=42;'[role=alert]'=0};capture='month'}
        @{click='#new-event';expect=@{'#event-title'=1;'.month-editor'=1}}
        @{click='#close-form';expect=@{'#event-title'=0}}
        @{click='#appearance';expect=@{'#select-schedule'=1};checkValue='#select-schedule';value='schedule-month'}
    )
    $matrix=@(@{click='#appearance';expect=@{'#select-files'=1}})
    foreach ($global in 'night','harbor') {
        $matrix+=@{click="#use-$global";expect=@{".current #use-$global"=1}}
        foreach ($day in 'default','alternate') {
            foreach ($files in 'default','alternate') {
                $matrix+=@(
                    @{input='#select-schedule';value="schedule-$day";expect=@{'[role=alert]'=0}}
                    @{input='#select-files';value="files-$files";expect=@{'[role=alert]'=0}}
                    @{click='#schedule';expect=@{"[data-variant='$day']"=1;'[role=alert]'=0}}
                    @{click='#files';expect=@{"[data-variant='$files']"=1;'[role=alert]'=0}}
                    @{click='#appearance';expect=@{'#select-schedule'=1}}
                )
            }
        }
    }
    $matrix+=@(
        @{click='#card-files';expect=@{'[role=alert]'=0}}
        @{click='#home';expect=@{'[data-summary]'=1}}
    )
    Start-Scenario 'matrix' $matrix
    Start-Scenario 'safe' @(
        @{expect=@{'#review'=1}}
        @{click='#appearance';expect=@{'#install-theme:disabled'=1;'#use-user-pine'=0}}
    ) -Safe
    Write-Host "PASS switching $Rounds times, preserved draft, focus, file selection, third view manual selection, persistent override, safe mode and scale"
} finally { Pop-Location }
