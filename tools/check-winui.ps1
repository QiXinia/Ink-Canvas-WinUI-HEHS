#Requires -Version 7.0
# Read existing reports by default. -Run executes only the listed local checks,
# sequentially and with their diagnostic settings. PowerPoint COM is separate.
[CmdletBinding()]
param(
    [string]$Suites = '',
    [switch]$Run,
    [switch]$RequireNative
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'
$bin = Join-Path $root 'src/InkCanvas.App/bin/x64/Release/net11.0-windows10.0.26100.0/win-x64'
$exe = Join-Path $bin 'InkCanvas.exe'
# Minimum number of records for suites that can add per-device observations.
# In particular, an early return can still produce a valid JSON array and exit 0.
$reports = [ordered]@{
    inkcast = @{ inkcast = 24 }
    boardchrome = @{ 'board-chrome' = 82 }
    boardstorage = @{ 'board-storage' = 5 }
    infiniteboard = @{ 'infinite-board' = 47 }
    geometry = @{ geometry = 21; workbench = 155; 'geometry-display' = 8; 'geometry-integration' = 4; 'geometry-open' = 1 }
    pdf = @{ pdf = 119; 'pdf-integration' = 20 }
    pdfpageediting = @{ 'pdf-page-editing' = 76 }
    pluginmanagement = @{ 'plugin-management' = 56 }
    extensions = @{ extensions = 4 }
    moduleresources = @{ 'module-resources' = 59 }
    moduletoolbar = @{ 'module-toolbar' = 32 }
    'moduletoolbar-disabled' = @{ 'module-toolbar' = 22 }
    mediaformats = @{ 'media-formats' = 2 }
    imageobjects = @{ 'image-objects' = 34 }
    library = @{ 'library-check' = 78 }
    layers = @{ 'layer-order' = 56 }
    stylus = @{ 'stylus-check' = 25 }
    eraserpreview = @{ 'eraser-preview' = 14 }
    aiplugin = @{ 'ai-plugin' = 80 }
    aiconnections = @{ 'ai-connections' = 69 }
    documentai = @{ 'document-ai' = 19 }
    assistantcompat = @{ 'assistant-compatibility' = 42 }
    resume = @{ resume = 36 }
}
$targets = if ($Suites) { $Suites.Split(',', [StringSplitOptions]::TrimEntries) } else { $reports.Keys }
foreach ($name in $targets) {
    if (!$reports.Contains($name)) { throw "Unknown diagnostic suite '$name'" }
}
if ($Run -and !(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Build the x64 Release app with IncludeOptionalModules=true first.' }
$errorsFound = [System.Collections.Generic.List[string]]::new()
$unavailable = [System.Collections.Generic.List[string]]::new()
$stats = foreach ($name in $targets) {
    $directory = Join-Path $artifacts "current-ui-$name"
    $priorErrors = $errorsFound.Count
    $priorSkips = $unavailable.Count
    $passed = 0
    $info = 0
    $started = [DateTime]::UtcNow
    if ($Run) {
        $switchName = $name.Split('-')[0]
        $options = @('"' + "--$($switchName)check=$directory" + '"')
        if ($name -eq 'moduletoolbar-disabled') { $options += '--without-feature-modules' }
        Write-Host "Running $name"
        $proc = Start-Process -FilePath $exe -WorkingDirectory $bin -ArgumentList $options -WindowStyle Hidden -PassThru
        $proc.WaitForExit()
        if ($proc.ExitCode -ne 0) { $errorsFound.Add("$name exited $($proc.ExitCode)") }
        foreach ($failure in Get-ChildItem -LiteralPath $directory -Filter '*-error.txt' -File -ErrorAction SilentlyContinue) {
            if ($failure.LastWriteTimeUtc -ge $started) { $errorsFound.Add("$name wrote $($failure.Name)") }
        }
    }
    foreach ($entry in $reports[$name].GetEnumerator()) {
        $part = $entry.Key
        $path = Join-Path $directory "$part.json"
        try {
            $file = Get-Item -LiteralPath $path -ErrorAction Stop
            if ($Run -and $file.LastWriteTimeUtc -lt $started) { throw 'No fresh result' }
            $report = Get-Content -LiteralPath $path -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable -NoEnumerate
            if ($part -eq 'inkcast') {
                if ($report.passed -isnot [bool] -or !$report.passed -or $report.error -or $report.checks.Count -lt $entry.Value) {
                    throw "Pairing check incomplete after $($report.checks.Count) steps ($($report.error))"
                }
                $passed += $report.checks.Count
                continue
            }
            if ($part -in 'geometry-open', 'geometry-integration') {
                $flags = @($report.Values | Where-Object { $_ -is [bool] })
                if ($flags.Count -lt $entry.Value -or $flags -contains $false) { throw 'Geometry integration failed' }
                $passed += $flags.Count
                continue
            }
            if ($report -isnot [array] -or $report.Count -lt $entry.Value) { throw "Incomplete report ($($report.Count) records)" }
            foreach ($item in $report) {
                $label = "$part / $($item.check)"
                if ($item.pass -is [bool] -and !$item.pass -or $item.passed -is [bool] -and !$item.passed) {
                    $errorsFound.Add($label)
                } elseif ($item.available -is [bool] -and !$item.available) {
                    $unavailable.Add($label)
                } elseif ($item.pass -is [bool] -or $item.passed -is [bool]) {
                    $passed++
                } elseif (($part -eq 'media-formats' -and $item.extensions.Count) -or
                          ($part -eq 'stylus-check' -and ($item.status -or $item.available -eq $true))) {
                    $info++
                } else { $errorsFound.Add("$label (no verdict)") }
            }
        } catch { $errorsFound.Add("$name / $part / $($_.Exception.Message)") }
    }
    [PSCustomObject]@{ Suite = $name; Passed = $passed; Unavailable = $unavailable.Count - $priorSkips;
        Information = $info; Errors = $errorsFound.Count - $priorErrors }
}
$stats | Format-Table -AutoSize
Write-Host "Passed $(($stats | Measure-Object -Property Passed -Sum).Sum), unavailable $($unavailable.Count), errors $($errorsFound.Count)"
$unavailable | ForEach-Object { Write-Host "UNAVAILABLE $_" }
$errorsFound | ForEach-Object { Write-Host "FAIL $_" }
if ($errorsFound.Count -or ($RequireNative -and $unavailable.Count)) { exit 1 }
