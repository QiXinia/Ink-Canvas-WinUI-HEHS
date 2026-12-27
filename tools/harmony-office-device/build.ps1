#requires -Version 7.0
[CmdletBinding()]
param(
    [switch]$Build,
    [switch]$EmptyCloudSameBundle
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($EmptyCloudSameBundle -and -not $Build) { throw 'EmptyCloudSameBundle requires Build.' }
$tools = Split-Path -Parent $PSScriptRoot
$root = Split-Path -Parent $tools
$previous = @{}
foreach ($key in 'PATH','JAVA_HOME','HVIGOR_USER_HOME','OHPM_HOME','NPM_CONFIG_CACHE','OHOS_BASE_SDK_HOME') {
    $previous[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
}
Push-Location -LiteralPath $root
try {
    $python = (Get-Command python.exe -CommandType Application | Select-Object -First 1).Source
    & node (Join-Path $PSScriptRoot 'metrics.test.mjs')
    if ($LASTEXITCODE -ne 0) { throw 'Office metric unit tests failed.' }
    & $python -B (Join-Path $PSScriptRoot 'report.py') --self-test
    if ($LASTEXITCODE -ne 0) { throw 'Office log parser tests failed.' }
    & $python -B (Join-Path $PSScriptRoot 'build.py') --self-test
    if ($LASTEXITCODE -ne 0) { throw 'Temporary Harmony project checks failed.' }
    if ($Build) {
        . (Join-Path $tools 'harmony-env.ps1')
        $hvigor = (Get-Command hvigorw.bat -CommandType Application | Select-Object -First 1).Source
        $arguments = @('-B', (Join-Path $PSScriptRoot 'build.py'), '--build', $hvigor)
        if ($EmptyCloudSameBundle) {
            Write-Warning 'Only for an empty, disposable cloud device. The test HAP uses the application bundle name.'
            $arguments += '--empty-cloud-same-bundle'
        }
        & $python @arguments
        if ($LASTEXITCODE -ne 0) { throw 'Unsigned Office test build failed.' }
        & (Join-Path $tools 'prune-builds.ps1')
    }
} finally {
    Pop-Location
    foreach ($key in $previous.Keys) {
        [Environment]::SetEnvironmentVariable($key, $previous[$key], 'Process')
    }
}
