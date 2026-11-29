param(
    [string]$OutputDirectory = 'artifacts\extension-packages',
    [ValidateSet('x64', 'arm64')][string]$Architecture = 'x64'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$Architecture = $Architecture.ToLowerInvariant()
$platform = if ($Architecture -eq 'arm64') { 'ARM64' } else { 'x64' }
$msbuild = 'C:\BuildTools\MSBuild\Current\Bin\MSBuild.exe'
if ($Architecture -eq 'arm64' -or -not (Test-Path -LiteralPath $msbuild)) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $component = if ($Architecture -eq 'arm64') { 'Microsoft.VisualStudio.Component.VC.Tools.ARM64' } else { 'Microsoft.VisualStudio.Component.VC.Tools.x86.x64' }
    if (Test-Path -LiteralPath $vswhere) {
        $installation = & $vswhere -latest -products '*' -requires $component -property installationPath | Select-Object -First 1
        if ($installation) {
            $bin = Join-Path $installation 'MSBuild\Current\Bin'
            $native = Join-Path $bin 'arm64\MSBuild.exe'
            $msbuild = if ($Architecture -eq 'arm64' -and (Test-Path -LiteralPath $native)) { $native } else { Join-Path $bin 'MSBuild.exe' }
        }
        else { $msbuild = $null }
    }
    else { $msbuild = $null }
}
if (-not $msbuild -or -not (Test-Path -LiteralPath $msbuild)) { throw 'Install Visual Studio C++ Build Tools and a Windows SDK to build the native Shell extension.' }
& $msbuild (Join-Path $root 'src\InkCanvas.ShellExtension\InkCanvas.ShellExtension.vcxproj') /p:Configuration=Release "/p:Platform=$platform" /nologo /v:minimal
if ($LASTEXITCODE -ne 0) { throw 'Native Shell extension build failed.' }
$output = if ([IO.Path]::IsPathRooted($OutputDirectory)) { [IO.Path]::GetFullPath($OutputDirectory) } else { Join-Path $root $OutputDirectory }
$package = Join-Path $output 'inkcanvas.shell-preview'
New-Item -ItemType Directory -Path $package -Force | Out-Null
$buildOutput = if ($Architecture -eq 'arm64') { 'artifacts\shell-extension\arm64' } else { 'artifacts\shell-extension' }
$dll = Join-Path $root "$buildOutput\InkCanvas.ShellExtension.dll"
& (Join-Path $PSScriptRoot 'assert-pe-architecture.ps1') -Path $dll -Architecture $Architecture
Copy-Item -LiteralPath $dll -Destination $package
foreach ($name in @('Install.ps1', 'Uninstall.ps1')) { Copy-Item -LiteralPath (Join-Path $root ('src\InkCanvas.ShellExtension\' + $name)) -Destination $package }
Copy-Item -LiteralPath (Join-Path $root 'docs\BOARD-LIBRARY.md') -Destination (Join-Path $package 'README.md')
$zip = Join-Path $output "inkcanvas.shell-preview-1.0.0-win-$Architecture.zip"
Compress-Archive -LiteralPath $package -DestinationPath $zip -Force
Write-Output $zip
