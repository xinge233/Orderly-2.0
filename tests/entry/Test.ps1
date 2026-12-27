$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
Push-Location (Resolve-Path "$PSScriptRoot/../..")
try {
    . ./scripts/build/Environment.ps1
    $artifacts = Join-Path (Get-Location) '.dev/tests/entry-p5'
    $obj = "$artifacts/obj/"
    $bin = "$artifacts/bin/"
    dotnet restore tests/entry --locked-mode "-p:BaseIntermediateOutputPath=$obj" "-p:BaseOutputPath=$bin"
    dotnet build tests/entry -c Release --no-restore --nologo "-p:BaseIntermediateOutputPath=$obj" "-p:BaseOutputPath=$bin"
    $dll = Get-ChildItem -Path $bin -Filter EntryProbe.dll -Recurse | Select-Object -First 1
    if (!$dll) { throw 'EntryProbe.dll was not produced under .dev/tests/entry-p5/bin.' }
    dotnet exec $dll.FullName
} finally {Pop-Location}
