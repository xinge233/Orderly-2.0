param([Parameter(Mandatory)][string]$Target,[string]$Payload,[switch]$Fixture)
$ErrorActionPreference = 'Stop'
$Target = [IO.Path]::GetFullPath($Target)
if ($Payload) { $Payload = [IO.Path]::GetFullPath($Payload) }
$compiler = "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
$options = @('/nologo','/optimize+','/platform:x64','/codepage:65001','/r:System.IO.Compression.dll',
    '/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/r:Microsoft.CSharp.dll',"/out:$Target")
if ($Fixture) {
    $options += '/define:FIXTURE'
    $main = "$PSScriptRoot\..\..\tests\delivery\Fixture.cs"
} else {
    $options += '/target:winexe'
    $main = "$PSScriptRoot\setup\Program.cs"
    if ($Payload) { $options += "/resource:$Payload,payload" }
}
& $compiler @options "$PSScriptRoot\setup\Installation.cs" $main
if ($LASTEXITCODE -ne 0) { throw 'Failed to compile installer.' }
