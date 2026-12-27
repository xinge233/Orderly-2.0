#Requires -Version 7.4
[CmdletBinding()]
param(
    [string]$Version = '2.0.0-alpha.5',
    [string]$Build = '',
    [string]$App = '',
    [string]$Release = ''
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
if (!$App) { $App = "$root/output/app" }
if (!$Release) { $Release = "$root/output/release" }
$app = [IO.Path]::GetFullPath($App).TrimEnd('\', '/')
$release = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($Release)).FullName
if (!(Test-Path -LiteralPath "$app/runtime/dotnet.exe")) { throw 'Build with -Portable first.' }

# Semantic version and the UTC build number are independent. build.txt stays the
# 14-digit UTC number used by the app, the pointer and the old P4 installer.
if ($Version.Length -gt 64 -or $Version -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$') {
    throw 'Version must be a SemVer 2.0 version such as 2.0.0-alpha.5.'
}
$feedVersion = Select-String -LiteralPath "$PSScriptRoot/../../framework/backend/delivery/ReleaseFeed.cs" -Pattern 'public const string Version = "([^"]+)"' | Select-Object -First 1
if (!$feedVersion -or $feedVersion.Matches[0].Groups[1].Value -cne $Version) { throw "ReleaseFeed.Version must match package version $Version." }
if (!$Build) { $Build = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') }
if ($Build -notmatch '^\d{8}-\d{6}$') { throw 'Build must be a UTC timestamp in yyyyMMdd-HHmmss form.' }
$stamp = $Build
$id = $stamp.Replace('-', '')
$name = "Orderly-$Version-win-x64-$stamp"
$legacyName = "Orderly-2.0-P4-win-x64-$stamp"
$archive = "$release/$name.zip"
$legacyArchive = "$release/$legacyName.zip"
$setup = "$release/$name-Setup.exe"
foreach ($existing in $archive, $legacyArchive, $setup) {
    if (Test-Path -LiteralPath $existing) { throw "Release already exists: $existing. Choose a new UTC build stamp." }
}

[IO.File]::WriteAllText("$app/build.txt", $id)
[IO.File]::WriteAllText("$app/version.txt", $Version)
& "$PSScriptRoot/CompileSetup.ps1" -Target "$app/Orderly.Manager.exe"
if (!(Test-Path -LiteralPath "$app/Orderly.Manager.exe")) { throw 'Missing Orderly.Manager.exe' }

# Explicit include list. workers/ carries the backend worker hosts and their
# dependencies; features/, ui/ and Orderly.Manager.exe keep their original layout.
$entries = @('Orderly.exe','Orderly.Manager.exe','build.txt','version.txt','Orderly.McpBridge.exe','builtin.json','builtins','features','runtime','ui','modules','notices','workers')
$appPrefix = $app.TrimEnd('\') + '\'
$files = Get-ChildItem -LiteralPath $app -File -Recurse | ForEach-Object {
    $rel = [IO.Path]::GetRelativePath($app, $_.FullName).Replace('\', '/')
    $first = $rel.Split('/')[0]
    $include = ($first -in $entries) -or ($rel -notmatch '/' -and $_.Extension -in '.json', '.dll') -or ($first -eq 'runtimes')
    if (!$include) { return }
    if ($rel -match '(^|/)\.dev(/|$)') { return }
    if ($first -ne 'features' -and $_.Extension -in '.pdb', '.log') { return }
    if ($first -eq 'workers' -and $rel -match '(^|/)(profile|diagnostics|webview)(/|$)') { return }
    [pscustomobject]@{ Path = $rel; FullName = $_.FullName; Length = $_.Length }
} | Sort-Object Path

$required = @('Orderly.exe','Orderly.dll','Orderly.McpBridge.exe','Orderly.Manager.exe','runtime/dotnet.exe','ui/index.html','ui/runtime.js','build.txt','version.txt','builtin.json','features/schedule.dll','features/files.dll')
foreach ($file in $required) {
    if (!($files.Path -contains $file)) { throw "Missing required release file $file" }
}
if (!($files.Path | Where-Object { $_ -like 'workers/*' })) { throw 'Missing backend worker processes/dependencies under workers/.' }
$total = ($files | Measure-Object Length -Sum).Sum
# The P4 installer that published instances still run accepts at most 4096 entries,
# 512 MiB uncompressed, and the ASCII path segment set below. The transition ZIP
# must satisfy those old rules to be applicable by an existing P4 installation.
if ($files.Count -gt 4096) { throw "The P4 transition limit is 4096 entries; this app has $($files.Count)." }
if ($total -gt 512MB) { throw "The P4 transition limit is 512 MiB uncompressed; this app has $total bytes." }
foreach ($file in $files) {
    foreach ($segment in $file.Path.Split('/')) {
        if ($segment -notmatch '^[A-Za-z0-9_@.-]{1,128}$' -or $segment.EndsWith('.')) { throw "Path segment not accepted by the P4 installer: $($file.Path)" }
    }
}

function Write-ReleaseArchive([string]$archivePath, [string]$rootName) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($archivePath))
    $zip = [IO.Compression.ZipFile]::Open($archivePath, 'Create')
    try {
        foreach ($file in $files) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, "$rootName/$($file.Path)", [IO.Compression.CompressionLevel]::Fastest)
        }
    } finally { $zip.Dispose() }
}
Write-ReleaseArchive $archive $name
& "$PSScriptRoot/CompileSetup.ps1" -Target $setup -Payload $archive
# Same content, old root and old file name for already-published P4 instances.
Write-ReleaseArchive $legacyArchive $legacyName

foreach ($file in $archive, $setup, $legacyArchive) {
    $hash = Get-FileHash -LiteralPath $file
    [IO.File]::WriteAllText("$file.sha256", $hash.Hash)
    $hash | Format-List
}
Write-Host "RELEASE $Version build $id"
Write-Host "PACKAGE $archive"
Write-Host "SETUP $setup"
Write-Host "TRANSITION $legacyArchive"
