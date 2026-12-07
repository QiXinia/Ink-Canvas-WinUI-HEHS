[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$ArchivePath,

    [Parameter(Mandatory)]
    [string]$OutputDirectory,

    [ValidateRange(1, 500000)]
    [int]$TrainCount = 5000,

    [ValidateRange(1, 500000)]
    [int]$SyntheticCount = 1000,

    [ValidateRange(1, 500000)]
    [int]$ValidationCount = 500,

    [ValidateRange(1, 500000)]
    [int]$TestCount = 500,

    [ValidateRange(1, 500000)]
    [int]$SymbolsCount = 5000
)

$ErrorActionPreference = 'Stop'
$archiveFullPath = [IO.Path]::GetFullPath($ArchivePath)
$outputRoot = [IO.Path]::GetFullPath($OutputDirectory)
if (-not (Test-Path -LiteralPath $archiveFullPath -PathType Leaf)) {
    throw "MathWriting archive not found: $archiveFullPath"
}

$archiveEntries = @(& tar.exe -tzf $archiveFullPath)
if ($LASTEXITCODE -ne 0) {
    throw "Could not list MathWriting archive. tar.exe exited with $LASTEXITCODE."
}

$inkFilePattern = [regex]'^(?<prefix>(?:[^/]+/)*)?(?<split>train|synthetic|valid|test|symbols)/(?<sample>[0-9a-f]{16})\.inkml$'
$samples = foreach ($entry in $archiveEntries) {
    $match = $inkFilePattern.Match($entry)
    if ($match.Success) {
        [pscustomobject]@{
            Path = $entry
            Prefix = $match.Groups['prefix'].Value.TrimEnd('/')
            Split = $match.Groups['split'].Value
            SampleId = $match.Groups['sample'].Value
        }
    }
}

if ($samples.Count -eq 0) {
    throw 'No MathWriting InkML samples were found in the archive.'
}
$prefixes = @($samples | Select-Object -ExpandProperty Prefix -Unique)
if ($prefixes.Count -ne 1 -or [string]::IsNullOrWhiteSpace($prefixes[0]) -or $prefixes[0].Split('/').Contains('..')) {
    throw 'The archive does not have one safe, consistent MathWriting dataset root.'
}
$dataPrefix = $prefixes[0]

function Get-StableSampleKey {
    param([string]$SampleId)

    $value = "mathwriting-2024-sample-v1`n$SampleId"
    $bytes = [Text.Encoding]::UTF8.GetBytes($value)
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
}

$requestedCounts = @{
    train = $TrainCount
    synthetic = $SyntheticCount
    valid = $ValidationCount
    test = $TestCount
    symbols = $SymbolsCount
}
$selectedPaths = [Collections.Generic.List[string]]::new()
$sampleCounts = [ordered]@{}
foreach ($split in $requestedCounts.Keys) {
    $splitSamples = @($samples | Where-Object Split -eq $split)
    $selected = @($splitSamples | Sort-Object { Get-StableSampleKey $_.SampleId } | Select-Object -First $requestedCounts[$split])
    if ($selected.Count -eq 0) {
        throw "The archive contains no samples for split '$split'."
    }
    foreach ($sample in $selected) { $selectedPaths.Add($sample.Path) }
    $sampleCounts[$split] = $selected.Count
}

$metadataNames = @('symbols.jsonl', 'synthetic-bboxes.jsonl', 'readme.md', 'archive_readme.md')
foreach ($name in $metadataNames) {
    $metadataPath = "$dataPrefix/$name"
    if ($archiveEntries -contains $metadataPath) { $selectedPaths.Add($metadataPath) }
}

$null = New-Item -ItemType Directory -Path $outputRoot -Force
$listPath = Join-Path $outputRoot '.mathwriting-sample-list.txt'
try {
    [IO.File]::WriteAllLines($listPath, $selectedPaths, [Text.UTF8Encoding]::new($false))
    & tar.exe -xzf $archiveFullPath -C $outputRoot -T $listPath
    if ($LASTEXITCODE -ne 0) {
        throw "Could not extract the MathWriting sample. tar.exe exited with $LASTEXITCODE."
    }
}
finally {
    if (Test-Path -LiteralPath $listPath -PathType Leaf) {
        Remove-Item -LiteralPath $listPath
    }
}

$audit = [ordered]@{
    dataset = 'Google MathWriting 2024'
    license = 'CC BY-NC-SA 4.0'
    archiveSha256 = (Get-FileHash -LiteralPath $archiveFullPath -Algorithm SHA256).Hash.ToLowerInvariant()
    seed = 'SHA-256(mathwriting-2024-sample-v1 + sampleId)'
    requestedCounts = $requestedCounts
    extractedCounts = $sampleCounts
    datasetRoot = $dataPrefix
    selectedInkMlFiles = [int](($sampleCounts.Values | Measure-Object -Sum).Sum)
}
[IO.File]::WriteAllText((Join-Path $outputRoot 'sample-audit.json'), ($audit | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
$audit | ConvertTo-Json -Depth 5
