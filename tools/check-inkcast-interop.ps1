# Windows, HarmonyOS and Kotlin InkCast production codecs, using only synthetic fixtures.
[CmdletBinding()]
param(
    [string]$Java = '',
    [string]$KotlinCompilerDirectory = '',
    [string]$JsonJar = '',
    [string]$ZxingJar = '',
    [switch]$OfflineOnly,
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$cache = Join-Path $root '.android-cache'
function Assert-InkCastCheck([string]$stage) {
    if ($LASTEXITCODE -ne 0) { throw "$stage failed ($LASTEXITCODE)" }
}
Push-Location -LiteralPath $root
try {
    if (-not $Java) {
        $Java = Get-ChildItem -Path "$cache/jdk-17*/bin/java.exe" -ErrorAction SilentlyContinue |
            Select-Object -ExpandProperty FullName -First 1
        if (-not $Java -and $env:JAVA_HOME) { $Java = Join-Path $env:JAVA_HOME 'bin/java.exe' }
        if (-not $Java) { $Java = (Get-Command java.exe -ErrorAction Stop).Source }
    }
    if (-not $JsonJar) {
        $paths = @("$cache/board-libs/json-20240303.jar")
        foreach ($path in @("$cache/gradle-home", "$HOME/.gradle", $env:GRADLE_USER_HOME)) {
            if ($path) { $paths += "$path/caches/modules-2/files-2.1/org.json/json/20240303/*/json-20240303.jar" }
        }
        $JsonJar = Get-ChildItem -Path $paths -ErrorAction SilentlyContinue | Select-Object -ExpandProperty FullName -First 1
        if (-not $JsonJar) { throw 'Pass -JsonJar for org.json:json:20240303 or first run the Android unit tests.' }
    }
    if (-not $KotlinCompilerDirectory) {
        if (Test-Path -LiteralPath "$cache/compiler") { $KotlinCompilerDirectory = "$cache/compiler" }
        elseif ($env:KOTLIN_HOME) { $KotlinCompilerDirectory = Join-Path $env:KOTLIN_HOME 'lib' }
        else {
            $bin = Split-Path -Parent (Get-Command kotlinc.bat -ErrorAction Stop).Source
            $KotlinCompilerDirectory = Join-Path (Split-Path -Parent $bin) 'lib'
        }
    }
    if (-not $ZxingJar) {
        $paths = @("$cache/board-libs/core-3.5.4.jar")
        foreach ($path in @("$cache/gradle-home", "$HOME/.gradle", $env:GRADLE_USER_HOME)) {
            if ($path) { $paths += "$path/caches/modules-2/files-2.1/com.google.zxing/core/3.5.4/*/core-3.5.4.jar" }
        }
        $ZxingJar = Get-ChildItem -Path $paths -ErrorAction SilentlyContinue | Select-Object -ExpandProperty FullName -First 1
        if (-not $ZxingJar) { throw 'Pass -ZxingJar for com.google.zxing:core:3.5.4 or first build Android.' }
    }
    $stdlib = Get-ChildItem -Path "$KotlinCompilerDirectory/kotlin-stdlib*.jar" |
        Where-Object { $_.Name -match '^kotlin-stdlib(-[\d.]+)?\.jar$' } | Select-Object -First 1
    if (-not $stdlib) { throw 'The Kotlin compiler directory must contain the Kotlin standard library.' }
    $output = Join-Path $root 'artifacts/current-inkcast'
    $classes = Join-Path $output 'probe'
    New-Item -ItemType Directory -Path $classes -Force | Out-Null
    $classpath = $stdlib.FullName + ';' + $JsonJar + ';' + $ZxingJar
    if (-not $SkipBuild) {
        $src = 'android/app/src/main/java/hehs/inkcanvas/qiqi'
        $files = @("$src/board/BoardModel.kt", "$src/board/BrushDynamics.kt", "$src/board/StrokeJson.kt", "$src/plugins/InkCastAction.kt",
                   "$src/plugins/InkCastConnection.kt", "$src/plugins/InkCastMedia.kt", "$src/plugins/InkCastScanner.kt",
                   'android/app/src/test/java/hehs/inkcanvas/qiqi/plugins/InkCastInteropProbe.kt')
        & $Java -cp "$KotlinCompilerDirectory/*" org.jetbrains.kotlin.cli.jvm.K2JVMCompiler -no-stdlib -no-reflect -jvm-target 17 -classpath $classpath -d $classes $files
        Assert-InkCastCheck 'Kotlin probe build'
        dotnet build tests/InkCast.Interop/InkCast.Interop.csproj -p:Platform=x64 -c Release --verbosity quiet
        Assert-InkCastCheck 'Windows probe build'
    }
    $dll = Join-Path $root 'tests/InkCast.Interop/bin/x64/Release/net11.0/win-x64/InkCast.Interop.dll'
    $flags = @('--no-warnings', '--experimental-transform-types', '--experimental-loader', './parity/ts-resolve-loader.mjs')
    $mode = if ($OfflineOnly) { 'offline' } else { 'loopback' }
    node $flags parity/inkcast-interop.mjs $output $dll $Java "$classes;$classpath" $mode
    Assert-InkCastCheck 'Cross-platform InkCast round trip'
} finally {
    Pop-Location
}
