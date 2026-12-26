#Requires -Version 7.4
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$zip=Get-ChildItem "$root/output/release" -Filter 'Orderly-2.0-P4-win-x64-*.zip' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (!$zip) {throw 'Run a portable build first'}
$setup=Join-Path $zip.DirectoryName ($zip.BaseName+'-Setup.exe')
$dir=[IO.Directory]::CreateDirectory("$root/.dev/tests/delivery-$([guid]::NewGuid().ToString('N').Substring(0,12))").FullName
& "$root/scripts/release/CompileSetup.ps1" -Fixture -Target "$dir/Fixture.exe"
& "$dir/Fixture.exe" $zip.FullName $setup
