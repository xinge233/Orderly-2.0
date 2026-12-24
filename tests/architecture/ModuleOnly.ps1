#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$fixture = [IO.Directory]::CreateDirectory("$root/.dev/tests/module-$([guid]::NewGuid().ToString('N'))").FullName
function Copy-SourceSubset([string]$target, [string[]]$items) {
    foreach ($item in $items) {
        $path = Join-Path $target $item
        [void][IO.Directory]::CreateDirectory((Split-Path -Parent $path))
        Copy-Item -LiteralPath "$root/$item" -Destination $path -Recurse
    }
}
Push-Location $root
try {
    . ./scripts/build/Environment.ps1
    Copy-SourceSubset "$fixture/server" @('modules/calendar/backend','modules/calendar/contracts/Agenda.cs',
        'Directory.Build.props','NuGet.Config')
    Set-Location "$fixture/server"
    dotnet restore modules/calendar/backend --locked-mode
    dotnet build modules/calendar/backend --no-restore -c Release
    Copy-SourceSubset "$fixture/ui" @('modules/calendar/frontend','modules/calendar/themes/default',
        'modules/calendar/contracts/view.ts','themes/global/default','framework/contracts/public',
        'package.json','pnpm-lock.yaml','vite.config.ts')
    Set-Location "$fixture/ui"
    pnpm install --frozen-lockfile --ignore-scripts
    pnpm run build:calendar
    pnpm run preview:build --outDir "$fixture/ui/.dev/build/preview"
    foreach ($asset in 'calendar-ui/view.js','calendar-ui/view.css','preview/index.html') {
        if (!(Test-Path ".dev/build/$asset")) { throw "Missing asset: $asset" }
    }
    if (Select-String -Quiet -SimpleMatch 'process.env.NODE_ENV' .dev/build/calendar-ui/view.js) {
        throw 'Browser bundle depends on the Node.js environment'
    }
    Write-Host 'PASS isolated server, view and preview builds'
} finally { Pop-Location }
