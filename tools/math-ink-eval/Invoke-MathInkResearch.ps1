[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$DatasetRoot,

    [Parameter(Mandatory)]
    [string]$ManifestDirectory,

    [Parameter(Mandatory)]
    [string]$RunDirectory,

    [ValidateRange(1, 16)]
    [int]$MaxPrototypesPerLabel = 3,

    [ValidateRange(0, 1)]
    [double]$MaximumLegacyConfidenceForPrototypes = 1.0,

    [switch]$FinalTest
)

$ErrorActionPreference = 'Stop'
$toolDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectPath = Join-Path $toolDirectory 'MathInkEval.csproj'
$evalPath = Join-Path $toolDirectory 'bin\Release\net11.0\win-x64\MathInkEval.dll'
$manifestPath = [IO.Path]::GetFullPath($ManifestDirectory)
$runRoot = [IO.Path]::GetFullPath($RunDirectory)

function Invoke-MathInkEval {
    param([string[]]$Arguments)

    & dotnet $evalPath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "MathInkEval failed with exit code $LASTEXITCODE."
    }
}

& dotnet build $projectPath -c Release
if ($LASTEXITCODE -ne 0) {
    throw "MathInkEval build failed with exit code $LASTEXITCODE."
}

$null = New-Item -ItemType Directory -Path $runRoot -Force
Invoke-MathInkEval @('prepare', $DatasetRoot, $manifestPath)
$baselineValidationPath = Join-Path $runRoot 'baseline-validation'
$formulaValidationPath = Join-Path $runRoot 'formula-validation'
Invoke-MathInkEval @('baseline-validation', $DatasetRoot, $manifestPath, $baselineValidationPath)
$confidenceThreshold = $MaximumLegacyConfidenceForPrototypes.ToString([Globalization.CultureInfo]::InvariantCulture)
Invoke-MathInkEval @('train', $DatasetRoot, $manifestPath, (Join-Path $runRoot 'prototype-training'),
    $MaxPrototypesPerLabel, $confidenceThreshold)

$modelPath = Join-Path $runRoot 'prototype-training\math-ink-symbols-v1.json'
Invoke-MathInkEval @('evaluate-symbols', $DatasetRoot, $manifestPath, $modelPath, (Join-Path $runRoot 'symbol-validation'))
Invoke-MathInkEval @('validate', $DatasetRoot, $manifestPath, $modelPath, $formulaValidationPath)
Invoke-MathInkEval @('compare', (Join-Path $baselineValidationPath 'baseline.json'),
    (Join-Path $formulaValidationPath 'evaluation.json'), (Join-Path $runRoot 'validation-comparison.json'))

if ($FinalTest) {
    $comparisonPath = Join-Path $runRoot 'validation-comparison.json'
    $comparison = Get-Content -LiteralPath $comparisonPath -Raw | ConvertFrom-Json
    if (-not $comparison.accepted) {
        throw 'Final test is reserved for validation candidates that pass every comparison gate.'
    }
    Invoke-MathInkEval @('baseline', $DatasetRoot, $manifestPath, (Join-Path $runRoot 'baseline-test'))
    Invoke-MathInkEval @('evaluate', $DatasetRoot, $manifestPath, $modelPath, (Join-Path $runRoot 'prototype-test'))
}
