param(
    [string]$Version,
    [string]$OutputDirectory,
    [ValidateSet('x64', 'arm64')][string]$Architecture = 'x64',
    [string]$WixPath = (Join-Path $env:LOCALAPPDATA 'InkCanvas\BuildTools\wix\wix.exe')
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot 'src\InkCanvas.App\InkCanvas.App.csproj'
[xml]$project = Get-Content -LiteralPath $projectPath -Raw
$projectVersion = $project.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
if ([string]::IsNullOrWhiteSpace($Version)) { $Version = $projectVersion }
if ($Version -ne $projectVersion) { throw 'Release version must match the application project version.' }
$Architecture = $Architecture.ToLowerInvariant()
$platform = if ($Architecture -eq 'arm64') { 'ARM64' } else { 'x64' }
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = 'artifacts\release-' + $Version
    if ($Architecture -eq 'arm64') { $OutputDirectory += '-arm64' }
}
$outputRoot = if ([IO.Path]::IsPathRooted($OutputDirectory)) { [IO.Path]::GetFullPath($OutputDirectory) } else { [IO.Path]::GetFullPath((Join-Path $repoRoot $OutputDirectory)) }
$app = Join-Path $outputRoot 'InkCanvas'
if (Test-Path -LiteralPath $app) { throw 'Use a fresh release output directory so older build files cannot enter the release.' }
New-Item -ItemType Directory -Path $app -Force | Out-Null
& dotnet publish $projectPath -c Release "-p:Platform=$platform" -p:IncludeOptionalModules=false -m:1 -p:BuildInParallel=false -o $app --nologo
if ($LASTEXITCODE -ne 0) { throw 'Application publish failed.' }
$binaries = @('InkCanvas.exe', 'PluginHost\InkCanvas.PluginHost.exe', 'UpdateHost\InkCanvas.UpdateHost.exe',
    'Microsoft.ui.xaml.dll', 'Microsoft.Graphics.Canvas.dll') |
    ForEach-Object { Join-Path $app $_ }
& (Join-Path $PSScriptRoot 'assert-pe-architecture.ps1') -Path $binaries -Architecture $Architecture
$bundledExtensions = Get-ChildItem -LiteralPath $app -Recurse -File | Where-Object {
    $_.Name -like 'InkCanvas.Modules.*.dll' -or $_.Name -like 'InkCanvas.Plugins.*.dll' -or $_.Name -in @('module.json', 'plugin.json')
} | Select-Object -First 1
if ($bundledExtensions) { throw ('The main package must ship without optional extensions. Found ' + $bundledExtensions.FullName) }
$modules = @('InkCanvas.Modules.Library', 'InkCanvas.Modules.AiAssistant', 'InkCanvas.Modules.AnalyticGeometry', 'InkCanvas.Modules.MathInkLabeler', 'InkCanvas.Modules.Pdf', 'InkCanvas.Modules.ScreenTracking', 'InkCanvas.Modules.CloudSync', 'InkCanvas.Modules.Stylus', 'InkCanvas.Modules.InkLayers', 'InkCanvas.Modules.ShapeExpansion', 'InkCanvas.Modules.InfiniteBoard', 'InkCanvas.Modules.Mcp', 'InkCanvas.Modules.FloatingWindowInterceptor', 'InkCanvas.Modules.InteractionHints', 'InkCanvas.Modules.RenderHud', 'InkCanvas.Modules.ToolProfiles', 'InkCanvas.Modules.InkCast', 'InkCanvas.Modules.EasyTier', 'InkCanvas.Modules.FormatCompatibility', 'InkCanvas.Modules.Visualizer')
foreach ($module in $modules) {
    & (Join-Path $PSScriptRoot 'pack-extension.ps1') -Project (Join-Path $repoRoot ('src\' + $module + '\' + $module + '.csproj')) -Kind Module -OutputDirectory $outputRoot -Architecture $Architecture
    if ($LASTEXITCODE -ne 0) { throw ('Module publish failed ' + $module) }
}
& (Join-Path $PSScriptRoot 'build-shell-extension.ps1') -OutputDirectory $outputRoot -Architecture $Architecture
foreach ($plugin in @('src\InkCanvas.Plugins.LegacyImport\InkCanvas.Plugins.LegacyImport.csproj', 'samples\InkCanvas.SamplePlugin\InkCanvas.SamplePlugin.csproj')) {
    & (Join-Path $PSScriptRoot 'pack-extension.ps1') -Project (Join-Path $repoRoot $plugin) -Kind Plugin -OutputDirectory $outputRoot -Architecture $Architecture
    if ($LASTEXITCODE -ne 0) { throw ('Plugin publish failed ' + $plugin) }
}
$docs = Join-Path $app 'Docs'
New-Item -ItemType Directory -Path $docs -Force | Out-Null
foreach ($name in @('BOARD-LIBRARY.md', 'AI-ASSISTANT.md', 'ANALYTIC-GEOMETRY.md', 'PDF.md', 'EXTENSIONS.md', 'SCREEN-TRACKING.md', 'UPDATES.md', 'CLOUD-SYNC.md', 'INSTALLATION.md', 'MCP.md', 'INKCAST.md', 'code-reference\ai-assisted-development.md', 'ai-magic-lasso.md')) {
    $destination = Join-Path $docs $name
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $repoRoot ('docs\' + $name)) -Destination $destination
}
$inkCastSamples = Join-Path $app 'samples\InkCast'
New-Item -ItemType Directory -Path $inkCastSamples -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repoRoot 'samples\InkCast\lesson.inkaction.json') -Destination $inkCastSamples
$runtimeTools = Join-Path $app 'Tools'
New-Item -ItemType Directory -Path $runtimeTools -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repoRoot 'tools\install-runtime.ps1') -Destination $runtimeTools
if ($Architecture -eq 'x64') { Copy-Item -LiteralPath (Join-Path $runtimeTools 'install-runtime.ps1') -Destination $outputRoot }
$archive = Join-Path $outputRoot "InkCanvas-WinUI3-$Version-win-$Architecture.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($app, $archive, [IO.Compression.CompressionLevel]::SmallestSize, $true)
& (Join-Path $PSScriptRoot 'build-msi.ps1') -PayloadDirectory $app -Version $Version -OutputDirectory $outputRoot -Architecture $Architecture -WixPath $WixPath
$lines = Get-ChildItem -LiteralPath $outputRoot -File | Where-Object { $_.Extension -in @('.zip', '.msi') -or $_.Name -eq 'install-runtime.ps1' } | Sort-Object Name | ForEach-Object { (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $_.Name }
$checksumName = if ($Architecture -eq 'arm64') { 'SHA256SUMS-win-arm64.txt' } else { 'SHA256SUMS.txt' }
[IO.File]::WriteAllLines((Join-Path $outputRoot $checksumName), $lines, [Text.UTF8Encoding]::new($false))
Write-Output $archive
if ($env:GITHUB_ACTIONS -ne 'true') { & (Join-Path $PSScriptRoot 'prune-builds.ps1') }
