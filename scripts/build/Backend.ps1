#Requires -Version 7.4
param([Parameter(Mandatory)][ValidateSet('calendar','files')][string]$Module,
      [Parameter(Mandatory)][ValidatePattern('^[0-9]{1,6}\.[0-9]{1,6}(\.[0-9]{1,6})?$')][string]$Version,
      [Parameter(Mandatory)][ValidatePattern('^[\p{L}\p{N} ._-]{1,64}$')][string]$Publisher,
      [string]$Destination='output/backends')
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
Push-Location "$PSScriptRoot/../.."
try {
    . ./scripts/build/Environment.ps1
    $json="modules/$Module/actions.json"
    $feature=Get-Content $json -Raw|ConvertFrom-Json
    $id=$feature.id
    $build=".dev/build/backend-$([guid]::NewGuid().ToString('N'))"
    dotnet restore "modules/$Module/backend/logic" --locked-mode
    dotnet publish "modules/$Module/backend/logic" --no-restore -c Release "-p:FileVersion=$Version" -o "$build/published"
    $null=New-Item -Type Directory -Path "$build/payload",$Destination -Force
    Copy-Item "$build/published/$id.dll" "$build/payload/policy.dll"
    $manifest=[ordered]@{
        apiVersion=1; id=$id; version=$Version; publisher=$Publisher; dataVersion=$feature.dataVersion
        contract=(Get-FileHash $json).Hash; sha256=(Get-FileHash "$build/payload/policy.dll").Hash
    }
    $manifest|ConvertTo-Json|Set-Content "$build/payload/backend.json" -Encoding utf8NoBOM
    $file=Join-Path $Destination "$id-$Version.orderly-backend"
    [IO.Compression.ZipFile]::CreateFromDirectory((Resolve-Path "$build/payload").Path, (Join-Path (Resolve-Path $Destination).Path "$id-$Version.orderly-backend"))
    Get-FileHash $file
} finally { Pop-Location }
