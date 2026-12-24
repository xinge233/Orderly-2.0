$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_HOME = "$PWD\.dev\cache\dotnet"
$env:NUGET_PACKAGES = "$PWD\.dev\dependencies\nuget"
if (Test-Path '.dev/tools/dotnet/dotnet.exe') {
    $env:DOTNET_ROOT = "$PWD\.dev\tools\dotnet"
    $env:Path = "$env:DOTNET_ROOT;$env:Path"
}
