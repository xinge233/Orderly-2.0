#Requires -Version 7.4
[CmdletBinding()]
param([switch]$Portable, [switch]$Test, [switch]$FrameworkOnly, [ValidateRange(1,10000)][int]$Rounds = 4)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot\..\..").Path
Push-Location $root
try {
    . "$root/scripts/build/Environment.ps1"
    $name = if ($FrameworkOnly) { 'framework' } else { 'app' }
    $run = [guid]::NewGuid().ToString('N')
    $out = "$root\.dev\build\stage-$run"
    $destination = "$root\output\$name"
    if (Get-Process Orderly -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$destination\Orderly.exe" }) {
        throw "Close $destination\Orderly.exe before rebuilding."
    }
    dotnet restore framework/desktop --locked-mode
    dotnet publish framework/desktop -c Release --no-restore -o $out
    dotnet restore framework/bridge --locked-mode
    dotnet publish framework/bridge -c Release --no-restore -o $out
    pnpm install --frozen-lockfile --ignore-scripts
    pnpm run build --outDir "$out\ui"
    pnpm exec vite build --config vite.config.ts --mode runtime --outDir "$out/ui"
    if (!$FrameworkOnly) {
        dotnet restore framework/worker --locked-mode
        dotnet publish framework/worker -c Release --no-restore -o "$out/workers"
        $module = Get-Content modules/calendar/module.json -Raw | ConvertFrom-Json
        if ($module.id -cne 'calendar' -or ($module.editions -join ',') -ne '1.0,2.0') {
            throw 'Unexpected sample package'
        }
        [void][IO.Directory]::CreateDirectory("$out/features")
        foreach ($feature in 'calendar','files') {
            $policy = (Get-Content "modules/$feature/actions.json" -Raw | ConvertFrom-Json).id
            dotnet restore "modules/$feature/backend/logic" --locked-mode
            dotnet publish "modules/$feature/backend/logic" -c Release --no-restore -o "$root/.dev/build/logic-$run/$policy"
            Copy-Item "$root/.dev/build/logic-$run/$policy/$policy.dll" "$out/features"
            if (Test-Path "modules/$feature/roles.json") {
                Copy-Item "modules/$feature/roles.json" "$out/features/$policy.roles"
            }
            Copy-Item "modules/$feature/actions.json" "$out/features/$feature.json"
        }
        Copy-Item modules/calendar/module.json "$out/builtin.json"
        dotnet restore modules/calendar/backend --locked-mode
        foreach ($edition in 1,2) {
            dotnet publish modules/calendar/backend -c Release --no-restore "-p:Edition=$edition" -o "$out\modules\calendar\$edition.0"
        }
        [void][IO.Directory]::CreateDirectory("$out/builtins")
        Copy-Item modules/utility/module.json "$out/builtins/utility.json"
        dotnet restore modules/utility/backend --locked-mode
        dotnet publish modules/utility/backend -c Release --no-restore -o "$out/modules/utility/1.0"
        pnpm exec vue-tsc --noEmit -p modules/assistant/frontend
        pnpm exec vite build --config vite.config.ts --mode assistant --outDir "$out/ui/extensions/assistant"
        pnpm exec vue-tsc --noEmit -p modules/files/frontend
        foreach ($view in 'schedule','files') {
            pnpm exec vite build --config vite.config.ts --mode $view --outDir "$out/ui/extensions/$view"
        }
        pnpm exec vue-tsc --noEmit -p themes/modules
        node scripts/build/Views.mjs "$out/ui"
        pnpm run build:calendar --outDir "$out\ui\extensions\calendar"
    }
    Copy-Item scripts/release/notices $out -Recurse
    if ($Portable) {
        $dotnet = Split-Path (Get-Command dotnet.exe).Source
        $versions = @(Get-ChildItem "$dotnet\shared\Microsoft.WindowsDesktop.App" -Directory |
            Where-Object { $_.Name -match '^10\.0\.\d+$' } | Sort-Object {[version]$_.Name} -Descending)
        if (!$versions) { throw 'Missing .NET 10 Windows Desktop Runtime.' }
        $v = $versions[0].Name
        foreach ($part in "host/fxr/$v","shared/Microsoft.NETCore.App/$v","shared/Microsoft.WindowsDesktop.App/$v") {
            $null = New-Item -Type Directory -Path "$out/runtime/$part" -Force
            Copy-Item -Path "$dotnet/$part/*" -Destination "$out/runtime/$part" -Force -Recurse
        }
        foreach ($file in 'dotnet.exe','LICENSE.txt','ThirdPartyNotices.txt') {
            Copy-Item -LiteralPath "$dotnet/$file" -Destination "$out/runtime" -Force
        }
    }
    if ($Test) {
        if (!$FrameworkOnly) {
            dotnet restore tests/integration --locked-mode
            dotnet run --no-restore -c Release --project tests/integration -- $out
            & "$root/tests/workspace/Test.ps1" -App $out
            dotnet restore tests/mcp --locked-mode
            dotnet run --no-restore -c Release --project tests/mcp -- $out $Rounds
        }
        & "$root/scripts/test/Smoke.ps1" -App $out -FrameworkOnly:$FrameworkOnly
    }
    [void][IO.Directory]::CreateDirectory("$root/output")
    if (Test-Path -LiteralPath $destination) {
        $old = Get-Item -LiteralPath $destination -Force
        if ($old.LinkType -or (Get-Item "$root/output").LinkType -or $old.FullName -ne "$root\output\$name") {
            throw 'Unsafe output path'
        }
        [IO.Directory]::Move($old.FullName, "$root\.dev\build\previous-$name-$run")
    }
    [IO.Directory]::Move($out, $destination)
    Write-Host "Built $destination\Orderly.exe"
    if ($Portable -and !$FrameworkOnly) { & "$root/scripts/release/Package.ps1" }
} finally { Pop-Location }
