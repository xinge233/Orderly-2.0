#Requires -Version 7.4
param([string]$App = 'output/app')
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Push-Location "$PSScriptRoot/../.."
try {
    . ./scripts/build/Environment.ps1
    $name = [guid]::NewGuid().ToString('N')
    $base = Join-Path $PWD ".dev/tests/$name"
    $files = New-Item -Type Directory "$base/files" -Force
    $outside = New-Item -Type Directory "$base/outside"
    $null = New-Item -ItemType Junction -Path "$files/junction" -Target $outside.FullName
    dotnet restore tests/workspace --locked-mode
    dotnet run --no-restore -c Release --project tests/workspace -- (Resolve-Path $App).Path --fixture $name
} finally { Pop-Location }
