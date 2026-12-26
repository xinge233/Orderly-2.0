$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$app = "$root/output/app"
if (!(Test-Path "$app/runtime/dotnet.exe")) { throw 'Build with -Portable first.' }
$release = [IO.Directory]::CreateDirectory("$root/output/release")
$stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')
$name = "Orderly-2.0-P4-win-x64-$stamp"
[IO.File]::WriteAllText("$app/build.txt",$stamp.Replace('-',''))
& "$PSScriptRoot/CompileSetup.ps1" -Target "$app/Orderly.Manager.exe"
$archive = "$release/$name.zip"
$zip = [IO.Compression.ZipFile]::Open($archive, 'Create')
try {
    $entries = @('Orderly.exe','Orderly.Manager.exe','build.txt','Orderly.McpBridge.exe','builtin.json','builtins','features','runtime','ui','modules','notices')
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
$setup="$release/$name-Setup.exe"
& "$PSScriptRoot/CompileSetup.ps1" -Target $setup -Payload $archive
foreach ($file in $archive,$setup) {
    $hash = Get-FileHash -LiteralPath $file
    [IO.File]::WriteAllText("$file.sha256", $hash.Hash)
    $hash | Format-List
}
