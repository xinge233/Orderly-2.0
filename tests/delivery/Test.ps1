#Requires -Version 7.4
# Delivery suite: P4 -> P5 transition, downgrade refusal, injected disk/occupancy
# failures, hard-interruption recovery, temp/old-version cleanup and uninstall.
# All packages made here are synthetic and live under .dev/tests only.
[CmdletBinding()]
param(
    [string]$Zip = '',
    [string]$Setup = '',
    [string]$Transition = '',
    [string]$P4Zip = '',
    [string]$Build = '',
    [switch]$Synthetic,
    [switch]$Keep
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot/../..").Path
if (!$Zip -and !$Synthetic) {
    $Zip = Get-ChildItem "$root/output/release" -Filter 'Orderly-*-win-x64-*.zip' -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^Orderly-\d+\.\d+\.\d+[^/]*-win-x64-\d{8}-\d{6}\.zip$' } |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
}
$scratch = [IO.Directory]::CreateDirectory("$root/.dev/tests/delivery-$([guid]::NewGuid().ToString('N').Substring(0,12))").FullName
if ($P4Zip) { $P4Zip = (Resolve-Path -LiteralPath $P4Zip).Path } else {
    $P4Zip = Get-ChildItem "$root/output/release" -Filter 'Orderly-2.0-P4-win-x64-*.zip' -ErrorAction SilentlyContinue |
        Where-Object {
            $reader=[IO.Compression.ZipFile]::OpenRead($_.FullName)
            try { !($reader.Entries.FullName -match '/version\.txt$') } finally { $reader.Dispose() }
        } | Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (!$P4Zip) { $P4Zip='-'; Write-Host 'No prior ZIP on this machine, testing a generated P4 layout.' }
if (!$Zip) {
    # Build a small synthetic app tree, never the real output/app. Package.ps1 then
    # packages it exactly like a release (workers, features, ui, manager, build.txt).
    $app = "$scratch/synthetic-app"
    $rel = "$scratch/synthetic-release"
    [void][IO.Directory]::CreateDirectory($app)
    $files = @('Orderly.exe','Orderly.dll','Orderly.McpBridge.exe','builtin.json','ui/index.html','ui/runtime.js',
        'features/schedule.dll','features/files.dll','features/nested/extra.dll','workers/Orderly.Worker.dll',
        'workers/Orderly.Worker.exe','workers/Orderly.Worker.runtimeconfig.json','workers/Orderly.Resources.dll','workers/ModelContextProtocol.Core.dll')
    foreach ($relPath in $files) {
        $target = Join-Path $app $relPath
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        [IO.File]::WriteAllText($target, "synthetic placeholder $relPath")
    }
    [IO.File]::WriteAllText((Join-Path $app 'builtin.json'), '{"apiVersion":1,"id":"synthetic"}')
    Copy-Item "$root/output/app/runtime" "$app/runtime" -Recurse
    # Stand-in app entry point so the installer's real `Orderly.exe --smoke` probe
    # can succeed; everything it validates is synthetic and stays in this scratch.
    $stub = Join-Path $scratch 'Smoke.cs'
    [IO.File]::WriteAllText($stub, 'using System; using System.IO; public static class OrderlySmoke { public static int Main() { string d = Environment.GetEnvironmentVariable("ORDERLY_DIAGNOSTICS"); if (!string.IsNullOrEmpty(d)) File.WriteAllText(Path.Combine(d, "smoke.txt"), "synthetic"); return 0; } }')
    & "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /platform:x64 /target:exe "/out:$app/Orderly.exe" $stub
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile synthetic smoke entry point.' }
    if (!$Build) {
        $stamp = [DateTime]::UtcNow
        while ($stamp.ToString('yyyyMMdd-HHmmss') -le '20261226-215427') { $stamp = $stamp.AddDays(1) }
        $Build = $stamp.ToString('yyyyMMdd-HHmmss')
    }
    & "$root/scripts/release/Package.ps1" -App $app -Release $rel -Build $Build -Version '2.0.0-alpha.5'
    $Zip = Get-ChildItem $rel -Filter 'Orderly-2.0.0-alpha.5-win-x64-*.zip' | Where-Object Name -notmatch 'Setup' | Select-Object -First 1 -ExpandProperty FullName
}
$Zip = (Resolve-Path -LiteralPath $Zip).Path
$dir = Split-Path -Parent $Zip
$base = [IO.Path]::GetFileNameWithoutExtension($Zip)
if (!$Setup) { $Setup = Join-Path $dir "$base-Setup.exe" }
if (!$Transition) {
    if ($base -match '^Orderly-(\d+\.\d+\.\d+[^/]*)-win-x64-((?:\d{8})-(?:\d{6}))$') {
        $Transition = Join-Path $dir "Orderly-2.0-P4-win-x64-$($Matches[2]).zip"
    }
}
foreach ($item in @($Zip, $Setup, $Transition, $P4Zip)) {
    if ($item -eq '-') {continue}
    if (!$item -or !(Test-Path -LiteralPath $item)) { throw "Missing delivery artifact: $item" }
}
Write-Host "Testing $Zip"
& "$root/scripts/release/CompileSetup.ps1" -Fixture -Target "$scratch/Fixture.exe"
& "$scratch/Fixture.exe" $Zip $Setup $Transition $P4Zip "$scratch/work" $Keep
if ($LASTEXITCODE -ne 0) { throw "Delivery fixture failed ($LASTEXITCODE); artifacts kept in $scratch" }
if (!$Keep) {
    # Only the scratch directory this invocation created is removed.
    $actual=(Resolve-Path -LiteralPath $scratch).Path
    if ((Split-Path -Parent $actual) -ne (Resolve-Path "$root/.dev/tests").Path -or (Split-Path -Leaf $actual) -notmatch '^delivery-[a-f0-9]{12}$') {throw 'Unexpected test folder'}
    Remove-Item -LiteralPath $actual -Force -Recurse
}
Write-Host 'Portable delivery verification passed.'
