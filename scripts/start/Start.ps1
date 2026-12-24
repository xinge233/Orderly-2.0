#Requires -Version 7.4
param([switch]$FrameworkOnly)
$root = (Resolve-Path "$PSScriptRoot/../..").Path
Set-Location $root
. "$root/scripts/build/Environment.ps1"
$name = if ($FrameworkOnly) { 'framework' } else { 'app' }
$program = "$root/output/$name/Orderly.exe"
if (!(Test-Path $program)) { throw 'Build the chosen target first.' }
$env:ORDERLY_HOME = "$root\.dev\data\$name"
& $program
