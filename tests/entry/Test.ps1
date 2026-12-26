$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
Push-Location (Resolve-Path "$PSScriptRoot/../..")
try {
    . ./scripts/build/Environment.ps1
    dotnet restore tests/entry --locked-mode
    dotnet run --project tests/entry -c Release --no-restore
} finally {Pop-Location}
