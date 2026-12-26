$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$app = "$root/output/app"
if (!(Test-Path "$app/runtime/dotnet.exe")) { throw 'Build with -Portable first.' }
$release = [IO.Directory]::CreateDirectory("$root/output/release")
$name = "Orderly-2.0-P3-win-x64-$(Get-Date -Format yyyyMMdd-HHmmss)"
$archive = "$release/$name.zip"
$zip = [IO.Compression.ZipFile]::Open($archive, 'Create')
try {
    $entries = @('Orderly.exe','Orderly.McpBridge.exe','builtin.json','builtins','features','runtime','ui','modules','notices')
    $files = Get-ChildItem $app -File -Recurse | Where-Object {
        $first = [IO.Path]::GetRelativePath($app, $_.FullName).Split('\')[0]
        ($first -in $entries -or ($_.DirectoryName -eq $app.Replace('/','\') -and $_.Extension -in '.json','.dll') -or $first -eq 'runtimes') -and
            $_.Extension -ne '.pdb'
    }
    foreach ($file in $files) {
        $path = [IO.Path]::GetRelativePath($app, $file.FullName).Replace('\','/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, "$name/$path", 'Fastest')
    }
} finally { $zip.Dispose() }
Get-FileHash -LiteralPath $archive | Format-List
