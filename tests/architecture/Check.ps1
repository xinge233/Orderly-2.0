#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot/../..").Path
Set-Location $root

function Test-SourceBoundary([string]$file, [string]$body) {
    $source = $body.Replace('\','/')
    if ($file -like 'framework/*') {
        if ($source -match 'calendar|agenda|\bschedule(?:_\w+)?\b|日程|utility_sum|utility_echo|orderly-utility|(\.\./)+modules/') { return $false }
        if ($file -like 'framework/backend/*' -and $source -match 'WebView2|System.Windows|/desktop/|/frontend/') { return $false }
        if ($file -like 'framework/contracts/public/*' -and $source -match '(\.\./)+internal/') { return $false }
    }
    if ($file -match '^modules/([^/]+)/') {
        $id = $Matches[1]
        if ($source -match 'Orderly\.(Runtime|Desktop)|chrome\.webview|framework/(?!contracts/public/)|(\.\./){3,}modules/') { return $false }
        if ($file -like "modules/$id/backend/*" -and $source -match '/frontend/|/themes/') { return $false }
        if ($file -like "modules/$id/themes/*" -and $source -match '/frontend/|/backend/') { return $false }
        foreach ($m in [regex]::Matches($source, '["''](\.\./[^"''\s]+)["'']')) {
            $resolved = [IO.Path]::GetFullPath((Join-Path (Split-Path $file) $m.Groups[1].Value))
            $relative = [IO.Path]::GetRelativePath($root,$resolved).Replace('\','/')
            if ($relative -like "modules/$id/*" -or $relative -like 'framework/contracts/public/*') { continue }
            if ($file -like '*/frontend/preview/*' -and $relative -like 'themes/global/*') { continue }
            return $false
        }
    }
    if ($file -like 'themes/global/*' -and $source -match 'calendar|\.entry\b|\.week\b|\.dashboard\b|#today\b') { return $false }
    return $true
}

function Test-BuiltinManifest($m) {
    return $m.apiVersion -eq 1 -and $m.id -cmatch '\A[a-z][a-z0-9-]{0,63}\z' -and
        $m.executable -cmatch '\A[A-Za-z][A-Za-z0-9_-]*\.exe\z' -and $m.editions.Count -gt 0 -and
        !($m.editions | Where-Object { $_ -notmatch '\A\d+\.\d+\z' }) -and
        $m.tool -and $m.serverName -and $m.title -and $m.viewLabel -and $m.probe -and $m.result
}

$bad = @(
    @('framework/backend/Bad.cs','x == "schedule"'),
    @('framework/desktop/Bad.cs','if(tool.Name=="schedule_create")'),
    @('framework/backend/Bad.cs','using Orderly.Calendar;'),
    @('framework/frontend/Bad.ts','import "../../../modules/demo/index"'),
    @('modules/demo/frontend/bad.ts','import "../../../framework/contracts/internal/desktop"'),
    @('modules/demo/frontend/bad.ts','import "../../other/frontend/private"'),
    @('themes/global/demo/a.css','.entry { color: red }')
)
foreach ($case in $bad) {
    if (Test-SourceBoundary $case[0] $case[1]) { throw "Negative fixture escaped: $($case[0])" }
}
$manifest = Get-Content modules/calendar/module.json -Raw | ConvertFrom-Json
if (!(Test-BuiltinManifest $manifest) -or $manifest.id -cne 'calendar') { throw 'Invalid manifest' }
$extra = Get-Content modules/utility/module.json -Raw | ConvertFrom-Json
if (!(Test-BuiltinManifest $extra) -or $extra.id -cne 'utility' -or $extra.additionalTools -notcontains 'utility_sum') { throw 'Invalid utility manifest' }
$manifest.executable = '../outside.exe'
if (Test-BuiltinManifest $manifest) { throw 'Unsafe executable accepted' }

$files = git -c core.quotepath=false ls-files --cached --others --exclude-standard
$links = 0
foreach ($path in $files) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { continue }
    if ($path -match '(^|/)(\.dev|output|obj|bin|node_modules|dist|artifacts|\.orderly-data)/|^(sdk|apps|core)/|\.(pdb|exe|dll|zip)$') {
        throw "Unexpected repository content: $path"
    }
    if ($path -match '^(framework|modules|themes)/.*\.(cs|csproj|vue|ts|css|html)$') {
        if (!(Test-SourceBoundary $path (Get-Content -Raw -LiteralPath $path))) { throw "Dependency violation: $path" }
    }
    if ($path -like '*.md') {
        $doc = Get-Item -LiteralPath $path
        foreach ($m in [regex]::Matches((Get-Content -Raw $doc.FullName),'\]\(([^)]+)\)')) {
            $url = $m.Groups[1].Value
            if ($url -match '^(https?:|#)') { continue }
            $links++
            $target = [IO.Path]::GetFullPath((Join-Path $doc.DirectoryName $url.Split('#')[0]))
            if (!$target.StartsWith("$root\",[StringComparison]::OrdinalIgnoreCase) -or !(Test-Path -LiteralPath $target)) {
                throw "Broken link in $path -> $url"
            }
        }
    }
}
if (@(Get-ChildItem docs/decisions -Filter '????.md').Count -lt 10) { throw 'Missing ADR' }
Write-Host "PASS boundaries, manifest, 8 negative fixtures, $links local links"
