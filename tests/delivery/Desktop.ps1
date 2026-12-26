#Requires -Version 7.4
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
Push-Location (Resolve-Path "$PSScriptRoot/../..")
try {
    . ./scripts/build/Environment.ps1
    $app=(Resolve-Path output/app).Path
    $dir=[IO.Directory]::CreateDirectory("$PWD/.dev/tests/ui-$([guid]::NewGuid().ToString('N'))").FullName
    Write-Host "Evidence $dir"
    node tests/assistant/rules.mjs
    dotnet run --no-build -c Release --project tests/workspace -- $app --appearance-fixture $dir
    function Test-Workstation([string]$Name,[array]$Steps){
        $scenario="$dir/$Name.json"
        ConvertTo-Json -InputObject $Steps -Depth 7|Set-Content $scenario -Encoding utf8
        $variables=@{ORDERLY_DIAGNOSTICS=$dir; ORDERLY_SCENARIO=$scenario; DEEPSEEK_API_KEY='synthetic-DO-NOT-EXPORT'}
        $proc=Start-Process "$app/Orderly.exe" -ArgumentList '--smoke' -Environment $variables -WindowStyle Hidden -PassThru
        if(!$proc.WaitForExit(70000) -or $proc.ExitCode -ne 0){
            if(Test-Path "$dir/error.log"){Get-Content "$dir/error.log"}
            throw "Desktop scenario failed $Name"
        }
        Get-Content "$dir/smoke.txt"
    }
    Test-Workstation 'settings' @(
        @{expect=@{'#system'=1;'#review'=1}}
        @{click='#system';expect=@{'#setting-offline[aria-checked=false]'=1;'#pair-write'=1;'#check-release:enabled'=1};capture='settings'}
        @{click='#setting-resident';expect=@{'#setting-resident[aria-checked=true]'=1}}
        @{click='#setting-floating';expect=@{'#setting-floating[aria-checked=true]'=1}}
        @{click='#setting-offline';expect=@{'#setting-offline[aria-checked=true]'=1;'#check-release:disabled'=1}}
        @{click='#support';expect=@{'.system [role=status]'=1;'[role=alert]'=0}}
    )
    $report=Get-Content "$dir/support.json" -Raw
    if ($report -match 'DO-NOT-EXPORT|(?i)users|:\\|orderly_pair|工作清单|产品规划会|季度计划|上次|测试' -or !(ConvertFrom-Json $report).Offline) {throw 'Unexpected report content'}
    $fields=@('format','build','os','runtime','webview','Offline','Floating','Resident','safeMode','modules','packages','connections','operations','uncertain','pending','managedMiB','privateMiB')
    if(Compare-Object $fields (ConvertFrom-Json $report).PSObject.Properties.Name){throw 'Unexpected report properties'}
    Write-Host "PASS offline report exact field list and synthetic privacy markers"
    Test-Workstation 'local' @(
        @{expect=@{'#system'=1}}
        @{click='#system';expect=@{'#setting-offline[aria-checked=true]'=1;'#setting-resident[aria-checked=true]'=1;'#setting-floating[aria-checked=true]'=1}}
        @{click='#assistant';expect=@{'#prompt'=1;'#offline-status'=1;'#cloud-command'=0}}
        @{input='#prompt';value='今天有什么安排';expect=@{'#local-command:enabled'=1}}
        @{click='#local-command';expect=@{'#assistant-answer'=1;'[role=alert]'=0};contains=@{'#assistant-answer'='产品规划会'};capture='local'}
        @{input='#prompt';value='搜索文件 设计';expect=@{'#local-command:enabled'=1}}
        @{click='#local-command';expect=@{'#assistant-answer'=1;'[role=alert]'=0};contains=@{'#assistant-answer'='设计笔记.txt'}}
        @{input='#prompt';value='新建日程 明天下午3点到4点 项目评审';expect=@{'#local-command:enabled'=1}}
        @{click='#local-command';expect=@{'[data-discard]'=1;'[role=alert]'=0};contains=@{'.desk'='项目评审'}}
        @{click='[data-discard]';expect=@{'[data-discard]'=0;'[role=alert]'=0}}
        @{input='#prompt';value='打开文件管理';expect=@{'#local-command:enabled'=1}}
        @{click='#local-command';expect=@{'#files[aria-current=page]'=1}}
        @{click='#system';expect=@{'#setting-offline[aria-checked=true]'=1}}
        @{click='#setting-offline';expect=@{'#setting-offline[aria-checked=false]'=1;'#check-release:enabled'=1}}
    )
} finally {Pop-Location}
