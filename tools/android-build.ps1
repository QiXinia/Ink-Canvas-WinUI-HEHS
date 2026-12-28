#requires -Version 7.0
[CmdletBinding()]
param(
    [switch]$UseProjectCache,
    [switch]$Offline,
    [switch]$Evidence,
    [switch]$CheckInterop,
    [switch]$LiveScan
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$cache = Join-Path $root '.android-cache'
$apk = Join-Path $root 'android/app/build/outputs/apk/debug/app-debug.apk'
$evidencePath = Join-Path $root 'artifacts/android-ui'
$scannerApk = Join-Path $root 'android/livescan/build/outputs/apk/debug/livescan-debug.apk'

function Assert-AndroidStep([string] $operation) {
    if ($LASTEXITCODE -ne 0) { throw "$operation failed ($LASTEXITCODE)" }
}

$previous = @{}
foreach ($key in 'JAVA_HOME', 'ANDROID_HOME', 'GRADLE_USER_HOME', 'ANDROID_USER_HOME') {
    $previous[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
}

Push-Location -LiteralPath $root
try {
    $gradle = Join-Path $root 'android/gradlew.bat'
    $arguments = @('-p', 'android', '--no-daemon', '--max-workers=3', '--console=plain')
    if ($Offline) { $arguments += '--offline' }
    if ($UseProjectCache) {
        $jdk = Get-ChildItem -LiteralPath $cache -Directory -Filter 'jdk-17*' |
            Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'bin/java.exe') } |
            Select-Object -First 1
        if (-not $jdk) { throw 'No local JDK 17 in .android-cache.' }
        $env:JAVA_HOME = $jdk.FullName
        $env:ANDROID_HOME = (Resolve-Path -LiteralPath (Join-Path $cache 'sdk')).Path
        $env:GRADLE_USER_HOME = Join-Path $cache 'gradle-home'
        $env:ANDROID_USER_HOME = Join-Path $cache 'android-home'
        $gradle = (Resolve-Path -LiteralPath (Join-Path $cache 'gradle-8.11.1/bin/gradle.bat')).Path
        $androidJar = Join-Path $cache 'robolectric/android-all-instrumented-15-robolectric-12650502-i7.jar'
        if (Test-Path -LiteralPath $androidJar) {
            $arguments += "-ProbolectricSdkDir=$(Split-Path -Parent $androidJar)"
        }
    }
    if ($Evidence -or $CheckInterop) {
        & node tools/gen-mobile-layout.mjs --check
        Assert-AndroidStep 'Android and Harmony mobile sizing'
        & node tools/gen-formula-symbols.mjs --check
        Assert-AndroidStep 'Shared formula symbols and budgets'
        $arguments += "-PandroidEvidenceDir=$evidencePath"
    }
    $arguments += ':app:testDebugUnitTest', ':app:assembleDebug', ':app:lintDebug'
    if ($LiveScan) {
        $arguments += ':livescan:testDebugUnitTest', ':livescan:assembleDebug', ':livescan:lintDebug'
    }
    & $gradle @arguments
    $buildExit = $LASTEXITCODE
    if (Test-Path -LiteralPath $apk) { & (Join-Path $PSScriptRoot 'prune-builds.ps1') }
    if ($buildExit -ne 0) { throw "Android build failed ($buildExit)" }

    $sdk = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { $env:ANDROID_SDK_ROOT }
    if ($sdk) {
        $signer = Join-Path $sdk 'build-tools/35.0.0/apksigner.bat'
        if (Test-Path -LiteralPath $signer) {
            & $signer verify --verbose $apk
            Assert-AndroidStep 'APK signature'
        }
    }
    if ($LiveScan) {
        if (-not $sdk -or -not (Test-Path -LiteralPath $signer)) {
            throw 'Build Tools 35.0.0 is required to check the LiveScan APK signature.'
        }
        # LiveScan checks its caller and the host checks LiveScan. Both need the same signing identity.
        $digests = foreach ($package in $apk, $scannerApk) {
            $certificates = & $signer verify --print-certs $package
            Assert-AndroidStep 'LiveScan and Ink Canvas APK signatures'
            $lines = @($certificates | Where-Object { $_ -match '^Signer #\d+ certificate SHA-256 digest: [\da-f]{64}$' })
            if ($lines.Count -ne 1) { throw "Expected one signing certificate for $package" }
            $lines[0]
        }
        if ($digests[0] -ne $digests[1]) { throw 'The LiveScan and main APK signing certificates differ.' }
        Write-Output "LiveScan debug APK $scannerApk (matching signer)"
    }
    & python.exe tools/check-mobile-packages.py $apk
    Assert-AndroidStep 'APK shared assets'

    if ($Evidence -or $CheckInterop) {
        & node tools/android-pdf-interop.mjs
        Assert-AndroidStep 'Shared PDF annotations'
        & node --no-warnings --experimental-transform-types --experimental-loader ./parity/ts-resolve-loader.mjs tools/check-android-board-interop.mjs
        Assert-AndroidStep 'Android and Harmony board archive'
        & node --no-warnings --experimental-transform-types --experimental-loader ./parity/ts-resolve-loader.mjs tools/check-office-pdf-interop.mjs
        Assert-AndroidStep 'Harmony Office PDF export'
    }
    if ($CheckInterop) {
        & dotnet build tools/InkCanvas.VectorGen/InkCanvas.VectorGen.csproj -p:Platform=x64 -c Release --no-restore
        Assert-AndroidStep 'Windows interoperability reader'
        $reader = 'tools/InkCanvas.VectorGen/bin/x64/Release/net11.0-windows10.0.26100.0/win-x64/InkCanvas.VectorGen.dll'
        & dotnet $reader --read-android-pdf (Join-Path $evidencePath 'android.pdf')
        Assert-AndroidStep 'Windows PDF import'
        & dotnet $reader --read-android-pdf (Join-Path $evidencePath 'android-reader-copy.pdf')
        Assert-AndroidStep 'Windows import of a rotated PDF reader copy'
        & dotnet $reader --read-organized-pdf (Join-Path $evidencePath 'android-reader-organized.pdf')
        Assert-AndroidStep 'Windows import of moved and rotated Android PDF pages'
        & dotnet $reader --read-harmony-pdf (Join-Path $evidencePath 'harmony-office.pdf')
        Assert-AndroidStep 'Windows import of a Harmony Office PDF'
        & (Join-Path $root 'android/check-board-interop.ps1') -SkipWindowsBuild
    }
    Write-Output "Android debug APK $apk"
} finally {
    foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key, $previous[$key], 'Process') }
    Pop-Location
}
