# Read-only inventory. Never clear data or logs during a build.
$root = (Resolve-Path "$PSScriptRoot/../..").Path
foreach ($entry in '.dev/archive','.dev/tools','.dev/dependencies','.dev/build','.dev/tests','.dev/data','output/app','output/release') {
    if (Test-Path -LiteralPath "$root/$entry") {
        $size = Get-ChildItem -LiteralPath "$root/$entry" -File -Recurse -Force | Measure-Object Length -Sum
        [pscustomobject]@{ Path=$entry; Files=$size.Count; MiB=[math]::Round($size.Sum/1MB, 1) }
    }
}
