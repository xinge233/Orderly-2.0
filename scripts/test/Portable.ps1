#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$zip = Get-ChildItem "$root/output/release" -Filter 'Orderly-2.0.0-alpha.5-win-x64-*.zip' |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (!$zip) { throw 'Missing portable archive' }
$target = "$root/.dev/tests/unpacked-$([guid]::NewGuid().ToString('N'))"
[IO.Compression.ZipFile]::ExtractToDirectory($zip.FullName, $target)
$app = "$target/$($zip.BaseName)"
foreach ($file in 'workers/Orderly.Worker.exe','workers/Orderly.Worker.runtimeconfig.json','workers/Orderly.Worker.dll','workers/ModelContextProtocol.Core.dll','workers/Orderly.Resources.dll','features/schedule.roles','ui/extensions/schedule/month/view.js','Orderly.exe','Orderly.Manager.exe','build.txt','features/calendar.json','features/files.json','features/schedule.dll','features/files.dll','ui/runtime.js','ui/extensions/files/alternate/view.js','ui/extensions/schedule/alternate/view.js','ui/extensions/files/view.js','ui/extensions/schedule/view.js','Orderly.McpBridge.exe','builtins/utility.json','modules/utility/1.0/Utility.exe','runtime/dotnet.exe','notices/vue.txt','ui/extensions/calendar/view.js','modules/calendar/2.0/Calendar.exe') {
    if (!(Test-Path -LiteralPath "$app/$file")) { throw "Missing $file" }
}
if (Get-ChildItem $app -Recurse | Where-Object { $_.Name -in 'profile','diagnostics','webview','.dev' -or $_.Extension -in '.log','.pdb' }) {
    throw 'Unexpected diagnostic or data files'
}
$env:DOTNET_ROOT = $null
$env:DOTNET_ROOT_X64 = $null
$env:Path = ($env:Path.Split(';') | Where-Object { $_ -notmatch 'dotnet' }) -join ';'
& "$root/scripts/test/Smoke.ps1" -App $app
Write-Host "PASS portable $($zip.Name) $((Get-FileHash $zip.FullName).Hash)"
