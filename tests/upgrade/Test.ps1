#Requires -Version 7.4
param([string]$App='output/app',[ValidateRange(1,1000)][int]$Rounds=4)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
Push-Location "$PSScriptRoot/../.."
try {
    . ./scripts/build/Environment.ps1
    $home5=".dev/tests/swap-$([guid]::NewGuid().ToString('N'))"
    foreach ($module in 'calendar','files') {
        & ./scripts/build/Backend.ps1 -Module $module -Publisher Test -Version 5.1.0 -Destination $home5
    }
    dotnet restore tests/upgrade --locked-mode
    dotnet run --no-restore --project tests/upgrade -c Release -- (Resolve-Path $App).Path (Resolve-Path $home5).Path $Rounds
} finally { Pop-Location }
