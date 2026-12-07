#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$InputFile,
    [Parameter(Mandatory)][string]$OutputFile
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase

$source = (Resolve-Path -LiteralPath $InputFile).ProviderPath
$target = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputFile)
if ([IO.Path]::GetExtension($target) -ine '.icink') {
    throw 'The output file must use the .icink extension.'
}
if ([IO.File]::Exists($target)) {
    throw 'The output file already exists.'
}

$stream = [IO.File]::OpenRead($source)
try {
    $collection = [System.Windows.Ink.StrokeCollection]::new($stream)
} finally {
    $stream.Dispose()
}

$strokes = foreach ($stroke in $collection) {
    $attributes = $stroke.DrawingAttributes
    $color = $attributes.Color
    $packed = [uint32]$color.A * 16777216 + [uint32]$color.R * 65536 + [uint32]$color.G * 256 + [uint32]$color.B
    $width = [Math]::Max($attributes.Width, $attributes.Height)
    $minor = [Math]::Min($attributes.Width, $attributes.Height)
    $rotation = [Math]::Atan2($attributes.StylusTipTransform.M12, $attributes.StylusTipTransform.M11)
    if ($attributes.Height -gt $attributes.Width) { $rotation += [Math]::PI / 2 }
    $points = New-Object 'System.Collections.Generic.List[object]'
    $time = 0
    foreach ($point in $stroke.StylusPoints) {
        $pressure = $point.PressureFactor
        $pressureScale = if ($attributes.IgnorePressure) { 1 } else { 0.25 + 1.5 * $pressure }
        $points.Add(@($point.X, $point.Y, $pressure, ($width * $pressureScale), $time, 0, 0, [int](!$attributes.IgnorePressure)))
        $time += 8
    }
    [ordered]@{
        Id = [guid]::NewGuid().ToString()
        Color = $packed
        Width = $width
        Highlighter = $attributes.IsHighlighter
        HighlighterAlpha = if ($attributes.IsHighlighter) { [Math]::Min($color.A, 128) } else { 96 }
        Taper = 0
        Nib = [int]($minor -lt $width * 0.8)
        NibRotation = $rotation + [Math]::PI / 4
        Shape = $false
        Points = $points.ToArray()
    }
}

$document = [ordered]@{ Version = 1; Strokes = @($strokes | Where-Object { $null -ne $_ }) }
$temporary = Join-Path ([IO.Path]::GetDirectoryName($target)) ('.inkcanvas-' + [guid]::NewGuid().ToString('N') + '.tmp')
try {
    [IO.File]::WriteAllText($temporary, ($document | ConvertTo-Json -Depth 8 -Compress), [Text.UTF8Encoding]::new($false))
    [IO.File]::Move($temporary, $target)
} finally {
    if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
}
Write-Output $target
