# Runs real generated Windows and Harmony fixtures through the Android Kotlin board engine.
# Requires Node 24, .NET 11, JDK 17, Kotlin 2.x and the org.json test dependency.
[CmdletBinding()]
param(
    [string]$Java = '',
    [string]$KotlinCompilerDirectory = '',
    [string]$JsonJar = '',
    [switch]$SkipWindowsBuild
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$cache = Join-Path $root '.android-cache'
function Assert-BoardCheck([string]$stage) {
    if ($LASTEXITCODE -ne 0) { throw "$stage failed ($LASTEXITCODE)" }
}
Push-Location -LiteralPath $root
try {
    if (-not $Java) {
        $candidates = @()
        if ($env:JAVA_HOME) { $candidates += Join-Path $env:JAVA_HOME 'bin/java.exe' }
        $candidates += @(Get-ChildItem -Path "$cache/jdk-17*/bin/java.exe" -ErrorAction SilentlyContinue |
            Select-Object -ExpandProperty FullName)
        $Java = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if (-not $Java) { $Java = (Get-Command java.exe -ErrorAction Stop).Source }
    }
    if (-not $JsonJar) {
        $homes = @("$cache/gradle-home", "$HOME/.gradle")
        if ($env:GRADLE_USER_HOME) { $homes += $env:GRADLE_USER_HOME }
        $candidates = @("$cache/board-libs/json-20240303.jar")
        foreach ($homePath in $homes) {
            $candidates += @(Get-ChildItem -Path "$homePath/caches/modules-2/files-2.1/org.json/json/20240303/*/json-20240303.jar" -ErrorAction SilentlyContinue |
                Select-Object -ExpandProperty FullName)
        }
        $JsonJar = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if (-not $JsonJar) { throw 'Pass -JsonJar for org.json:json:20240303 or first run Android unit tests.' }
    }
    if (-not $KotlinCompilerDirectory) {
        if (Test-Path -LiteralPath "$cache/compiler") { $KotlinCompilerDirectory = "$cache/compiler" }
        elseif ($env:KOTLIN_HOME) { $KotlinCompilerDirectory = Join-Path $env:KOTLIN_HOME 'lib' }
        else {
            $bin = Split-Path -Parent (Get-Command kotlinc.bat -ErrorAction Stop).Source
            $KotlinCompilerDirectory = Join-Path (Split-Path -Parent $bin) 'lib'
        }
    }
    $stdlib = Get-ChildItem -Path "$KotlinCompilerDirectory/kotlin-stdlib*.jar" |
        Where-Object { $_.Name -match '^kotlin-stdlib(-[\d.]+)?\.jar$' } | Select-Object -First 1
    if (-not $stdlib) { throw 'Pass -KotlinCompilerDirectory pointing to the compiler lib folder.' }
    $base = Join-Path $root 'artifacts/current-android-board'
    $inputDir = Join-Path $base 'fixtures'
    $out = Join-Path $base 'interop'
    $classes = Join-Path $base 'probe'
    $reader = Join-Path $base 'windows-reader'
    foreach ($directory in @($inputDir, $out, $classes, $reader)) {
        New-Item -ItemType Directory -Path $directory -Force | Out-Null
    }
    $classpath = $stdlib.FullName + ';' + $JsonJar
    $board = 'android/app/src/main/java/hehs/inkcanvas/qiqi/board'
    $src = @('BoardArchive','BoardCodec','BoardEngine','BoardModel','BoardPdfReference','BoardPdfStorage','BrushDynamics','InkGeometry','InkWritingOptions','SmartScriptGeometry','StrokeJson','StrokePathBuilder') |
        ForEach-Object { Join-Path $board "$_.kt" }
    $src += @('LabBridgeProtocol', 'LabBluetoothProtocol') |
        ForEach-Object { "android/app/src/main/java/hehs/inkcanvas/qiqi/lab/$_.kt" }
    $src += 'android/app/src/test/java/hehs/inkcanvas/qiqi/board/BoardInteropProbe.kt'
    & $Java -cp "$KotlinCompilerDirectory/*" org.jetbrains.kotlin.cli.jvm.K2JVMCompiler -no-stdlib -no-reflect -jvm-target 17 -classpath $classpath -d $classes $src
    Assert-BoardCheck 'Kotlin board probe compilation'
    if (-not $SkipWindowsBuild) {
        dotnet build tools/InkCanvas.VectorGen/InkCanvas.VectorGen.csproj -p:Platform=x64 -c Release --no-restore
        Assert-BoardCheck 'Windows fixture generator compilation'
    }
    $vector = 'tools/InkCanvas.VectorGen/bin/x64/Release/net11.0-windows10.0.26100.0/win-x64/InkCanvas.VectorGen.dll'
    dotnet $vector --file-interop write $inputDir
    Assert-BoardCheck 'Windows fixture generation'
    $flags = @('--no-warnings', '--experimental-transform-types', '--experimental-loader', './parity/ts-resolve-loader.mjs')
    node $flags parity/board-interop.mjs $inputDir
    Assert-BoardCheck 'Harmony fixture generation'

    $slideCases = './shared/mobile/enb-slides.json'
    dotnet $vector --slide-interop write $out $slideCases
    Assert-BoardCheck 'Windows ENB and ICINK slides'
    node $flags parity/enb-interop.mjs prepare $out
    Assert-BoardCheck 'Harmony slide import'
    & $Java -cp "$classes;$classpath" hehs.inkcanvas.qiqi.board.BoardInteropProbe $inputDir $out edit-slides
    Assert-BoardCheck 'Android document and image editing'
    node $flags parity/enb-interop.mjs check $out
    Assert-BoardCheck 'Harmony slide export'
    dotnet $vector --slide-interop verify $out $slideCases
    Assert-BoardCheck 'Windows sheet, image and ink verification'

    node $flags android/check-board-interop.mjs prepare $inputDir $out
    Assert-BoardCheck 'UInk decoding'
    & $Java -cp "$classes;$classpath" hehs.inkcanvas.qiqi.board.BoardInteropProbe $inputDir $out
    Assert-BoardCheck 'Android board editing'
    node $flags android/check-board-interop.mjs check $inputDir $out
    Assert-BoardCheck 'Harmony board verification and UInk encoding'
    & $Java -cp "$classes;$classpath" hehs.inkcanvas.qiqi.board.BoardInteropProbe $inputDir $out verify-formulas
    Assert-BoardCheck 'Android verification of the edited Harmony formula board'
    dotnet $vector --verify-formula-boards $out ./shared/formula/cases.json
    Assert-BoardCheck 'Windows verification and editing of native formula boards'
    node $flags android/check-board-interop.mjs verify-windows $inputDir $out
    Assert-BoardCheck 'Harmony verification of the edited Windows formula board'
    & $Java -cp "$classes;$classpath" hehs.inkcanvas.qiqi.board.BoardInteropProbe $inputDir $out verify-windows
    Assert-BoardCheck 'Android verification of the edited Windows formula board'

    # FileInterop reads fixed filenames. Only its PDF control and binary ink fixture remain
    # unchanged Harmony data. The boards, standalone strokes and UInk come from Android.
    foreach ($file in @('harmony.pdf','harmony-ink.bin')) {
        Copy-Item -LiteralPath (Join-Path $inputDir $file) -Destination $reader -Force
    }
    foreach ($suffix in @('.uink','.uink.extra')) {
        Copy-Item -LiteralPath (Join-Path $out "android$suffix") -Destination (Join-Path $reader "harmony$suffix") -Force
    }
    foreach ($platform in @('windows','harmony')) {
        foreach ($suffix in @('.icink','-stroke.icink')) {
            Copy-Item -LiteralPath (Join-Path $out "android-from-$platform$suffix") -Destination (Join-Path $reader "harmony$suffix") -Force
        }
        dotnet $vector --file-interop read $reader
        Assert-BoardCheck "Windows verification for $platform"
        Write-Output "PASS Windows loaded Android board, standalone ink and UInk from $platform fixtures"
    }
} finally {
    Pop-Location
}
