#Requires -Version 7.4
param([switch]$BuildOnly)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
Push-Location (Resolve-Path "$PSScriptRoot/../..")
try {
    $dist="$PWD/.dev/build/theme-preview"
    pnpm install --frozen-lockfile --ignore-scripts
    pnpm run build --outDir $dist
    pnpm exec vite build --config vite.config.ts --mode runtime --outDir $dist
    $features=foreach($module in 'calendar','files'){
        $feature=Get-Content "modules/$module/actions.json" -Raw | ConvertFrom-Json
        $id=$feature.id
        pnpm exec vite build --config vite.config.ts --mode $id --outDir "$dist/extensions/$id" | Out-Host
        Copy-Item "modules/$module/frontend/preview/sample.js" "$dist/extensions/$id/preview.js"
        $feature | Add-Member toolApi 1
        $feature | Add-Member edition 'preview'
        $feature
    }
    node scripts/build/Views.mjs $dist
    $json=ConvertTo-Json -InputObject $features -Depth 12 -Compress
    "export const features=$json" | Set-Content "$dist/extensions/fixtures.js" -Encoding utf8
    Write-Host "PASS standalone theme preview bundle"
    if (!$BuildOnly) { pnpm exec vite preview --config vite.config.ts --host 127.0.0.1 --outDir $dist }
} finally { Pop-Location }
