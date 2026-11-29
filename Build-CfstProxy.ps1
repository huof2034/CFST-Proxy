[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Destination,
    [string]$DotNet = 'dotnet',
    [string]$RuntimeBin,
    [string]$CfstAssets,
    [string]$LicenseSource
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$root = $PSScriptRoot
$revisionFile = Join-Path $root 'SOURCE-COMMIT.txt'
$sourceRevision = if (Test-Path -LiteralPath $revisionFile -PathType Leaf) {
    (Get-Content -LiteralPath $revisionFile -Raw).Trim()
} elseif (Test-Path -LiteralPath (Join-Path $root '.git')) {
    (git -C $root rev-parse HEAD | Select-Object -First 1).Trim()
}
$destinationPath = [IO.Path]::GetFullPath($Destination)
if ([IO.File]::Exists($destinationPath) -or
    ([IO.Directory]::Exists($destinationPath) -and @(Get-ChildItem -LiteralPath $destinationPath -Force).Count -gt 0)) {
    throw "The destination must be empty: $destinationPath"
}
if (-not $RuntimeBin) {
    $bundled = Join-Path (Split-Path -Parent $root) 'portable\bin'
    if (Test-Path -LiteralPath (Join-Path $bundled 'xray\xray.exe')) {
        $RuntimeBin = $bundled
    } else {
        $running = Get-Process -Name v2rayN -ErrorAction SilentlyContinue | Where-Object Path | Select-Object -First 1
        if ($running) { $RuntimeBin = Join-Path (Split-Path -Parent $running.Path) 'bin' }
    }
}
if (-not $RuntimeBin) { throw 'Provide -RuntimeBin for Xray, sing-box and Mihomo assets.' }
if (-not $CfstAssets -and (Test-Path -LiteralPath (Join-Path $RuntimeBin 'cfst\cfst.exe'))) {
    $CfstAssets = Join-Path $RuntimeBin 'cfst'
}
if (-not $LicenseSource -and (Test-Path -LiteralPath (Join-Path $RuntimeBin '..\licenses'))) {
    $LicenseSource = [IO.Path]::GetFullPath((Join-Path $RuntimeBin '..\licenses'))
}

$runtimeFiles = @(
    'xray\xray.exe', 'xray\wintun.dll', 'xray\LICENSE', 'xray\LICENSE-Wintun',
    'sing_box\sing-box.exe', 'sing_box\libcronet.dll', 'sing_box\LICENSE',
    'mihomo\mihomo.exe', 'mihomo\mihomo-windows-amd64-v1.exe',
    'Country.mmdb', 'geoip.dat', 'geosite.dat', 'geoip.metadb', 'geoip-only-cn-private.dat'
)
foreach ($name in $runtimeFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $RuntimeBin $name) -PathType Leaf)) {
        throw "Missing runtime dependency: $name"
    }
}

function Export-GitHubLicense {
    param([string]$Repository, [string]$Tag, [string]$Target)
    $filename = Split-Path -Leaf $Target
    if ($LicenseSource -and (Test-Path -LiteralPath (Join-Path $LicenseSource $filename) -PathType Leaf)) {
        Copy-Item -LiteralPath (Join-Path $LicenseSource $filename) -Destination $Target
        return
    }
    $asset = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repository/contents/LICENSE?ref=$Tag" -TimeoutSec 25
    [IO.File]::WriteAllBytes($Target, [Convert]::FromBase64String($asset.content))
}

Push-Location -LiteralPath $root
try {
    $project = '.\v2rayN\v2rayN.Desktop\v2rayN.Desktop.csproj'
    $publish = @('publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
        '-p:EnableWindowsTargeting=true', '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-o', $destinationPath)
    if ($sourceRevision -match '^[a-f0-9]{40}$') { $publish += "-p:SourceRevisionId=$sourceRevision" }
    & $DotNet @publish
    if ($LASTEXITCODE -ne 0) { throw 'CFST Proxy publish failed.' }
    Move-Item -LiteralPath (Join-Path $destinationPath 'CFSTProxy.exe') -Destination (Join-Path $destinationPath 'CFST Proxy.exe')
    foreach ($name in @('libHarfBuzzSharp.pdb','libSkiaSharp.pdb','v2rayN.icns','v2rayN.png')) {
        $unused = Join-Path $destinationPath $name
        if (Test-Path -LiteralPath $unused -PathType Leaf) { Remove-Item -LiteralPath $unused }
    }

    $outBin = Join-Path $destinationPath 'bin'
    $outCfst = Join-Path $outBin 'cfst'
    $licenses = Join-Path $destinationPath 'licenses'
    foreach ($folder in @($outBin,$outCfst,$licenses)) { [IO.Directory]::CreateDirectory($folder) | Out-Null }
    foreach ($relative in $runtimeFiles) {
        $target = Join-Path $outBin $relative
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
        Copy-Item -LiteralPath (Join-Path $RuntimeBin $relative) -Destination $target
    }
    $sourceRules = Join-Path $RuntimeBin 'srss'
    if (Test-Path -LiteralPath $sourceRules) {
        $targetRules = Join-Path $outBin 'srss'
        [IO.Directory]::CreateDirectory($targetRules) | Out-Null
        Get-ChildItem -LiteralPath $sourceRules -File -Filter '*.srs' | Copy-Item -Destination $targetRules
    }

    if ($CfstAssets) {
        foreach ($name in @('cfst.exe','ips-v4.txt','LICENSE')) {
            Copy-Item -LiteralPath (Join-Path $CfstAssets $name) -Destination (Join-Path $outCfst $name)
        }
    } else {
        $zip = Join-Path $outCfst 'cfst_windows_amd64.download.zip'
        try {
            curl.exe -fLsS --retry 2 --max-time 90 -o $zip 'https://github.com/XIU2/CloudflareSpeedTest/releases/download/v2.3.5/cfst_windows_amd64.zip'
            if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $zip).Hash -ne '67d06a0c68b7fd6998d5e6abea1dbf850cac2c19c5d8c5980aa32fc7aba1ff5f') {
                throw 'CFST download or integrity verification failed.'
            }
            tar.exe -xf $zip -C $outCfst cfst.exe
            if ($LASTEXITCODE -ne 0) { throw 'CFST extraction failed.' }
            curl.exe -fLsS --retry 2 --max-time 25 -o (Join-Path $outCfst 'ips-v4.txt') 'https://www.cloudflare.com/ips-v4'
            if ($LASTEXITCODE -ne 0) { throw 'Cloudflare range snapshot download failed.' }
            Export-GitHubLicense 'XIU2/CloudflareSpeedTest' 'v2.3.5' (Join-Path $outCfst 'LICENSE')
        } finally {
            if (Test-Path -LiteralPath $zip -PathType Leaf) { Remove-Item -LiteralPath $zip }
        }
    }
    $expectedCfst = 'F8B38BBC265E8906D0F8549C84CC70653D8D798319DB63790FC57D018216702A'
    if ((Get-FileHash -LiteralPath (Join-Path $outCfst 'cfst.exe')).Hash -ne $expectedCfst) {
        throw 'Bundled CFST executable does not match the pinned release.'
    }

    Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $licenses 'v2rayN-GPL-3.0.txt')
    Copy-Item -LiteralPath (Join-Path $root 'CFST-Proxy-Build.md') -Destination $destinationPath
    Export-GitHubLicense 'SagerNet/sing-box' 'v1.14.4' (Join-Path $licenses 'sing-box-v1.14.4.txt')
    Export-GitHubLicense 'MetaCubeX/mihomo' 'v1.19.29' (Join-Path $licenses 'mihomo-v1.19.29-GPL-3.0.txt')
    Export-GitHubLicense 'MetaCubeX/mihomo' 'v1.19.34' (Join-Path $licenses 'mihomo-v1.19.34-GPL-3.0.txt')
    $dotnetPath = (Get-Command $DotNet -ErrorAction Stop).Source
    foreach ($name in @('LICENSE.txt','ThirdPartyNotices.txt')) {
        $notice = Join-Path (Split-Path -Parent $dotnetPath) $name
        if (Test-Path -LiteralPath $notice -PathType Leaf) {
            Copy-Item -LiteralPath $notice -Destination (Join-Path $licenses "dotnet-$name")
        }
    }

    $manifest = Get-ChildItem -LiteralPath $destinationPath -File -Recurse | Sort-Object FullName | ForEach-Object {
        [ordered]@{
            path = [IO.Path]::GetRelativePath($destinationPath, $_.FullName)
            size = $_.Length
            sha256 = (Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()
        }
    }
    [ordered]@{
        version = (Get-Item -LiteralPath (Join-Path $destinationPath 'CFST Proxy.exe')).VersionInfo.ProductVersion
        upstream = '1883178b5f1e222b6c6db2782e7a3d989b7cc18f'
        sourceCommit = $sourceRevision
        sdk = (& $DotNet --version | Select-Object -First 1)
        architecture = 'win-x64'
        files = @($manifest)
    } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $destinationPath 'manifest.json') -Encoding utf8
    Write-Output $destinationPath
} finally {
    Pop-Location
}
