# Requires PowerShell 7, Node.js 22.12+ and pnpm 11 on Windows x64.
[CmdletBinding()]
param([switch]$Portable, [switch]$Test, [int]$Rounds = 4)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot\..").Path
Push-Location $root
try {
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_CLI_HOME = "$root\.orderly-data\home"
    $env:NUGET_PACKAGES = "$root\.orderly-data\packages"
    if (Test-Path '.orderly-data/dotnet/dotnet.exe') {
        $env:DOTNET_ROOT = "$root\.orderly-data\dotnet"
        $env:Path = "$env:DOTNET_ROOT;$env:Path"
    }
    $out = "$root\artifacts\Orderly-P0"
    if (Get-Process Orderly -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$out\Orderly.exe" }) {
        throw 'Close the P0 application before rebuilding.'
    }
    foreach ($proj in 'apps/desktop','modules/calendar/server','tests/Probe') {
        dotnet restore $proj --locked-mode
    }
    dotnet publish apps/desktop -c Release --no-restore -o $out
    foreach ($edition in 1,2) {
        dotnet publish modules/calendar/server -c Release --no-restore "-p:Edition=$edition" -o "$out\modules\calendar\$edition.0"
    }
    Push-Location apps/workbench
    try {
        pnpm install --frozen-lockfile --ignore-scripts
        pnpm run build --outDir "$out\ui"
    } finally { Pop-Location }
    if ($Portable) {
        $dotnet = Split-Path (Get-Command dotnet.exe).Source
        $versions = @(Get-ChildItem "$dotnet\shared\Microsoft.WindowsDesktop.App" -Directory |
            Where-Object { $_.Name -match '^10\.0\.\d+$' } | Sort-Object {[version]$_.Name} -Descending)
        if (!$versions) { throw 'Missing .NET 10 Windows Desktop Runtime.' }
        $v = $versions[0].Name
        foreach ($part in "host/fxr/$v","shared/Microsoft.NETCore.App/$v","shared/Microsoft.WindowsDesktop.App/$v") {
            $null = New-Item -Type Directory -Path "$out/runtime/$part" -Force
            Copy-Item -Path "$dotnet/$part/*" -Destination "$out/runtime/$part" -Force -Recurse
        }
        foreach ($file in 'dotnet.exe','LICENSE.txt','ThirdPartyNotices.txt') {
            Copy-Item -LiteralPath "$dotnet/$file" -Destination "$out/runtime" -Force
        }
    }
    if ($Test) {
        dotnet run --no-restore -c Release --project tests/Probe -- $out $Rounds
        $proc = Start-Process -FilePath "$out\Orderly.exe" -ArgumentList '--smoke' -WindowStyle Hidden -PassThru
        if (!$proc.WaitForExit(45000) -or $proc.ExitCode -ne 0) { throw "Desktop test failed. See $out\diagnostics" }
        Get-Content "$out/diagnostics/smoke.txt"
    }
    Write-Host "Built $out\Orderly.exe"
} finally { Pop-Location }
