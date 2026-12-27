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
        'modules/files/backend','framework/contracts/public/resources',
        'Directory.Build.props','NuGet.Config')
    Set-Location "$fixture/server"
    dotnet restore modules/calendar/backend --locked-mode
    dotnet build modules/calendar/backend --no-restore -c Release
    foreach ($module in 'calendar','files') {
        dotnet restore "modules/$module/backend/logic" --locked-mode
        dotnet build "modules/$module/backend/logic" --no-restore -c Release
    }
    Copy-SourceSubset "$fixture/ui" @('modules/calendar/actions.json','modules/calendar/frontend','modules/calendar/themes',
        'modules/calendar/contracts/view.ts','modules/calendar/contracts/schedule.ts','modules/files/actions.json','modules/files/contracts','modules/files/frontend','modules/files/themes','themes/modules','scripts/build/Views.mjs','themes/global/default','framework/contracts/public',
        'package.json','pnpm-lock.yaml','vite.config.ts')
    Set-Location "$fixture/ui"
    pnpm install --frozen-lockfile --ignore-scripts
    pnpm run build:calendar
    pnpm exec vue-tsc --noEmit -p modules/calendar/frontend
    pnpm exec vue-tsc --noEmit -p modules/files/frontend
    pnpm exec vite build --config vite.config.ts --mode files
    pnpm exec vite build --config vite.config.ts --mode schedule
    pnpm exec vue-tsc --noEmit -p themes/modules
    node scripts/build/Views.mjs "$fixture/ui/.dev/build"
    pnpm run preview:build --outDir "$fixture/ui/.dev/build/preview"
    foreach ($asset in 'calendar-ui/view.js','calendar-ui/view.css','files-ui/view.js','schedule-ui/view.js','extensions/files/default/view.js','extensions/files/alternate/view.js','extensions/schedule/default/view.js','extensions/schedule/alternate/view.js','extensions/schedule/month/view.js','extensions/schedule/month/view.css','preview/index.html') {
        if (!(Test-Path ".dev/build/$asset")) { throw "Missing asset: $asset" }
    }
    if (!(Select-String -Quiet -SimpleMatch 'variant: "month"' .dev/build/extensions/schedule/month/view.js)) {
        throw 'The month view must register its own variant contract'
    }
    if (Select-String -Quiet -SimpleMatch 'process.env.NODE_ENV' .dev/build/calendar-ui/view.js) {
        throw 'Browser bundle depends on the Node.js environment'
    }
    Write-Host 'PASS isolated server, view and preview builds'
} finally { Pop-Location }
