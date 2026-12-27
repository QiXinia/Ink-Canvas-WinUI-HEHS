# Prepare signed local test packages only. This script never uploads or publishes them.
[CmdletBinding()]
param(
    [string]$DebugSigningDirectory = $env:INKCANVAS_HARMONY_SIGNING_DIR,
    [string]$ReleaseSigningDirectory = $env:INKCANVAS_HARMONY_RELEASE_SIGNING_DIR,
    [string]$ReleaseKeyAlias = 'InkCanvasRelease'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'harmony-env.ps1')
$java = (Get-Command java.exe -CommandType Application -ErrorAction Stop).Source
$signTool = Join-Path $env:OHOS_BASE_SDK_HOME 'default/openharmony/toolchains/lib/hap-sign-tool.jar'
$hap = Join-Path $root 'harmony/entry/build/default/outputs/default/entry-default-unsigned.hap'
if (!$DebugSigningDirectory -or !$ReleaseSigningDirectory) {
    throw 'Both cloud signing directories must be supplied. The SDK fallback certificate cannot be used for cloud tests.'
}
if (!(Test-Path -LiteralPath $hap -PathType Leaf)) { throw 'Build a release HAP first.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$expected = (Get-Content -LiteralPath (Join-Path $root 'harmony/AppScope/app.json5') -Raw -Encoding utf8 | ConvertFrom-Json).app
$locales = (Get-Content -LiteralPath (Join-Path $root 'parity/i18n/locales.json') -Raw -Encoding utf8 | ConvertFrom-Json).locales

function Read-HapJson([IO.Compression.ZipArchive]$Zip, [string]$Name) {
    $entry = $Zip.GetEntry($Name)
    if (!$entry) { throw "Missing HAP entry $Name" }
    $reader = [IO.StreamReader]::new($entry.Open(), [Text.Encoding]::UTF8)
    try { return $reader.ReadToEnd() | ConvertFrom-Json -AsHashtable }
    finally { $reader.Dispose() }
}

function Confirm-InkCanvasHap([string]$Path, [bool]$CheckLanguages) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $summary = (Read-HapJson $zip 'pack.info').summary
        $app = $summary.app
        $module = (Read-HapJson $zip 'module.json')
        if ($app.bundleName -ne $expected.bundleName -or $app.version.code -ne $expected.versionCode -or
            $app.version.name -ne $expected.versionName -or $module.app.versionCode -ne $expected.versionCode -or
            $module.app.bundleName -ne $expected.bundleName -or $module.app.debug -eq $true) {
            throw 'The HAP must match AppScope and be built in release mode.'
        }
        foreach ($device in @('phone', 'tablet', '2in1')) {
            if ($device -notin $summary.modules[0].deviceType) { throw "Missing device type $device" }
        }
        if ($CheckLanguages) {
            foreach ($locale in $locales) {
                if ('harmony' -notin $locale.platforms -or $locale.builtIn.harmony) { continue }
                $pack = Read-HapJson $zip ("resources/rawfile/i18n/" + $locale.tag + ".json")
                $file = Join-Path $root ("language-packs/" + $locale.packId + "/strings.json")
                $canonical = Get-Content -LiteralPath $file -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
                if ($pack.Count -ne $canonical.Count) { throw ("Incomplete language pack " + $locale.tag) }
                foreach ($key in $canonical.Keys) {
                    if ($pack[$key] -cne $canonical[$key]) { throw ("Stale HAP entry " + $locale.tag + '/' + $key) }
                }
            }
        }
    } finally { $zip.Dispose() }
}

Confirm-InkCanvasHap $hap $true
$version = "$($expected.versionName)-$($expected.versionCode)"
$artifacts = Join-Path $root 'artifacts'
$outDir = Join-Path $artifacts "harmony-$version"
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$stage = Join-Path $outDir ([Guid]::NewGuid().ToString('N'))
$debug = "$stage-cloud-debug.hap"
$release = "$stage-release.hap"
$chain = "$stage-chain.cer"
$profile = "$stage-profile.p7b"
try {
    & (Join-Path $PSScriptRoot 'sign-hap.ps1') -HapPath $hap -OutPath $debug -SigningDirectory $DebugSigningDirectory | Out-Null
    $secret = Get-Content -LiteralPath (Join-Path $ReleaseSigningDirectory 'keystore.dpapi') | ConvertTo-SecureString
    try {
        $password = [System.Net.NetworkCredential]::new('', $secret).Password
        & $java -jar $signTool sign-app -mode localSign -keyAlias $ReleaseKeyAlias `
            -signAlg SHA256withECDSA -appCertFile (Join-Path $ReleaseSigningDirectory 'InkCanvasRelease-signing-chain.cer') `
            -profileFile (Join-Path $ReleaseSigningDirectory 'InkCanvasReleaseRelease.p7b') `
            -keystoreFile (Join-Path $ReleaseSigningDirectory 'InkCanvasRelease.p12') `
            -keyPwd $password -keystorePwd $password -inFile $hap -outFile $release | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Release signing failed.' }
    } finally {
        $password = $null
        $secret.Dispose()
    }
    foreach ($signed in @($debug, $release)) {
        & $java -jar $signTool verify-app -inFile $signed -outCertChain $chain -outProfile $profile | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'The SDK could not verify the signed HAP.' }
        Confirm-InkCanvasHap $signed $false
    }
    foreach ($kind in @('cloud-debug', 'release')) {
        $result = Join-Path $outDir "InkCanvas-$version-$kind.hap"
        Move-Item -LiteralPath "$stage-$kind.hap" -Destination $result -Force
        Get-Item -LiteralPath $result | Select-Object FullName, Length
    }
} finally {
    foreach ($temp in @($chain, $profile, $debug, $release)) {
        if (Test-Path -LiteralPath $temp -PathType Leaf) { Remove-Item -LiteralPath $temp -Force }
    }
}
