#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('calendar','files')][string]$Module,
    [Parameter(Mandatory)][ValidateSet('backend','frontend','default','alternate')][string]$Part
)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
Push-Location (Resolve-Path "$PSScriptRoot/../..")
try {
    . ./scripts/build/Environment.ps1
    $feature=Get-Content "modules/$Module/actions.json" -Raw|ConvertFrom-Json
    $id=$feature.id
    $build=[guid]::NewGuid().ToString('N')
    $out=[IO.Directory]::CreateDirectory("$PWD/output/parts/$id-$Part-$build").FullName
    if ($Part -eq 'backend') {
        $project="modules/$Module/backend/logic"
        dotnet restore $project --locked-mode
        dotnet publish $project -c Release --no-restore -o "$PWD/.dev/build/part-$build"
        [void][IO.Directory]::CreateDirectory("$out/features")
        Copy-Item "$PWD/.dev/build/part-$build/$id.dll" "$out/features"
        Copy-Item "modules/$Module/actions.json" "$out/features/$Module.json"
    } else {
        pnpm install --frozen-lockfile --ignore-scripts
        if ($Part -eq 'frontend') {
            pnpm exec vue-tsc --noEmit -p "modules/$Module/frontend"
            pnpm exec vite build --config vite.config.ts --mode $id --outDir "$out/ui/extensions/$id"
        } else {
            if ($Part -eq 'alternate') {pnpm exec vue-tsc --noEmit -p themes/modules}
            else {pnpm exec vue-tsc --noEmit -p "modules/$Module/frontend"}
            node scripts/build/Views.mjs "$out/ui" "$id/$Part"
        }
    }
    $digests=@{}
    foreach($item in Get-ChildItem $out -Recurse -File) {
        $digests[[IO.Path]::GetRelativePath($out,$item.FullName)]=(Get-FileHash $item.FullName).Hash
    }
    $head=git rev-parse HEAD
    @{module=$Module;source=$id;part=$Part;revision=$head;build=$build;files=$digests} |
       ConvertTo-Json -Depth 5 |Set-Content "$out/receipt.json" -Encoding utf8
    Write-Host "PASS independent $Part build $out"
} finally {Pop-Location}
