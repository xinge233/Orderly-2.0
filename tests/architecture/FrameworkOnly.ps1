#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$fixture = [IO.Directory]::CreateDirectory("$root/.dev/tests/isolated-$([guid]::NewGuid().ToString('N'))").FullName
foreach ($item in 'framework','themes/global','scripts','tests/desktop/empty.json','Directory.Build.props',
    'NuGet.Config','package.json','pnpm-lock.yaml','vite.config.ts') {
    $target = Join-Path $fixture $item
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $target))
    Copy-Item -LiteralPath "$root/$item" -Destination $target -Recurse
}
if (Test-Path "$fixture/modules") { throw 'Module source leaked into fixture' }
if (Test-Path "$root/.dev/tools/dotnet/dotnet.exe") {
    $env:Path = "$root\.dev\tools\dotnet;$env:Path"
    $env:DOTNET_ROOT = "$root\.dev\tools\dotnet"
}
pwsh -NoProfile -File "$fixture/scripts/build/Build.ps1" -FrameworkOnly -Test
$app = "$fixture/output/framework"
foreach ($entry in 'modules','builtin.json','ui/extensions') {
    if (Test-Path "$app/$entry") { throw "Unexpected module artifact $entry" }
}
Write-Host 'PASS isolated framework build and startup'
