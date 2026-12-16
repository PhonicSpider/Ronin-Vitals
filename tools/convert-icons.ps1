<#
Turns the SVG drawings in RoninVitals/Assets/Icon into the filled 24 by 24 shapes the Analyzer draws, and writes them to
RoninVitals/Analyzer/AnalyzerIcons.cs. Run it again whenever an SVG is added or replaced, then rebuild.

Handles the plain parts of an SVG: path and rect elements, fill, stroke, stroke width, dashes and the evenodd fill rule.
Pixel art exported as a PNG inside an SVG (what Affinity writes for pixel layers) is traced pixel by pixel.
Strokes are widened into outlines so every icon is one shape that a single brush colours. A stroke thinner than
-MinimumStroke (in 24 box units) is drawn at that width so thin icons stay readable at button size.

Run with Windows PowerShell:  powershell -File tools\convert-icons.ps1
#>
param(
    [string]$IconFolder = (Join-Path $PSScriptRoot '..\RoninVitals\Assets\Icon'),
    [string]$OutputFile = (Join-Path $PSScriptRoot '..\RoninVitals\Analyzer\AnalyzerIcons.cs'),
    [double]$MinimumStroke = 1.5
)

Add-Type -AssemblyName PresentationCore, WindowsBase
$invariant = [System.Globalization.CultureInfo]::InvariantCulture
$boxSize = 24.0

function Get-Number($text, $fallback) {
    if ([string]::IsNullOrWhiteSpace($text)) { return $fallback }
    return [double]::Parse($text, $invariant)
}

function Get-Setting($element, $name, $inherited) {
    $value = $element.GetAttribute($name)
    if ([string]::IsNullOrEmpty($value)) { return $inherited }
    return $value
}

# One rectangle per run of solid pixels in the embedded PNG, placed where the <use> element puts the picture.
function Get-PixelPieces($svg, $path) {
    foreach ($use in $svg.SelectNodes("//*[local-name()='use']")) {
        $id = $use.GetAttribute('href', 'http://www.w3.org/1999/xlink').TrimStart('#')
        $image = $svg.SelectSingleNode("//*[local-name()='image'][@id='$id']")
        if (-not $image) { continue }

        $left = Get-Number $use.GetAttribute('x') 0
        $top = Get-Number $use.GetAttribute('y') 0
        $transform = $use.GetAttribute('transform')
        if ($transform) {
            if ($transform -notmatch '^matrix\(1,0,0,1,([-\d.]+),([-\d.]+)\)$') { throw "$path moves its picture with '$transform'. Only a plain shift is supported: flatten the layer and export again." }
            $left += [double]::Parse($Matches[1], $invariant)
            $top += [double]::Parse($Matches[2], $invariant)
        }

        $encoded = $image.GetAttribute('href', 'http://www.w3.org/1999/xlink') -replace '^data:image/png;base64,', ''
        $stream = New-Object System.IO.MemoryStream (, [Convert]::FromBase64String($encoded))
        $frame = [System.Windows.Media.Imaging.BitmapFrame]::Create($stream)
        $bitmap = New-Object System.Windows.Media.Imaging.FormatConvertedBitmap $frame, ([System.Windows.Media.PixelFormats]::Bgra32), $null, 0
        $stride = $bitmap.PixelWidth * 4
        $pixels = New-Object byte[] ($stride * $bitmap.PixelHeight)
        $bitmap.CopyPixels($pixels, $stride, 0)

        $runs = New-Object System.Windows.Media.GeometryGroup
        $runs.FillRule = 'Nonzero'
        for ($row = 0; $row -lt $bitmap.PixelHeight; $row++) {
            $start = -1
            for ($column = 0; $column -le $bitmap.PixelWidth; $column++) {
                $solid = $column -lt $bitmap.PixelWidth -and $pixels[$row * $stride + $column * 4 + 3] -ge 128
                if ($solid -and $start -lt 0) { $start = $column }
                if (-not $solid -and $start -ge 0) {
                    $rectangle = New-Object System.Windows.Rect ($left + $start), ($top + $row), ($column - $start), 1
                    $runs.Children.Add((New-Object System.Windows.Media.RectangleGeometry $rectangle))
                    $start = -1
                }
            }
        }

        if ($runs.Children.Count -gt 0) { $runs }
    }
}

function Convert-Svg($path) {
    $document = New-Object System.Xml.XmlDocument
    $document.XmlResolver = $null   # Never fetch the DTD that some exports point at.
    $document.Load($path)
    $svg = $document.DocumentElement
    $viewBox = $svg.GetAttribute('viewBox') -split '[ ,]+'
    $viewBoxSize = [double]::Parse($viewBox[2], $invariant)
    $scale = $boxSize / $viewBoxSize
    $rootFill = Get-Setting $svg 'fill' 'black'

    $pieces = @(Get-PixelPieces $svg $path)
    foreach ($element in $svg.SelectNodes("//*[local-name()='path' or local-name()='rect']")) {
        $fill = Get-Setting $element 'fill' $rootFill
        $stroke = Get-Setting $element 'stroke' 'none'

        if ($element.LocalName -eq 'rect') {
            $x = Get-Number $element.GetAttribute('x') 0
            $y = Get-Number $element.GetAttribute('y') 0
            $width = Get-Number $element.GetAttribute('width') 0
            $height = Get-Number $element.GetAttribute('height') 0
            $radius = Get-Number $element.GetAttribute('rx') 0
            # A plain background square behind the drawing is not part of the icon.
            if ($fill -ne 'none' -and $stroke -eq 'none' -and $width -ge $viewBoxSize -and $height -ge $viewBoxSize) { continue }
            $geometry = New-Object System.Windows.Media.RectangleGeometry (New-Object System.Windows.Rect $x, $y, $width, $height), $radius, $radius
        } else {
            $data = $element.GetAttribute('d')
            if ($element.GetAttribute('fill-rule') -eq 'evenodd') { $data = "F0 $data" }
            $geometry = [System.Windows.Media.Geometry]::Parse($data)
        }

        if ($fill -ne 'none') { $pieces += $geometry }

        if ($stroke -ne 'none') {
            $strokeWidth = Get-Number (Get-Setting $element 'stroke-width' '1') 1
            $drawnWidth = [Math]::Max($strokeWidth, $MinimumStroke / $scale)
            $pen = New-Object System.Windows.Media.Pen ([System.Windows.Media.Brushes]::Black), $drawnWidth
            $pen.StartLineCap = $pen.EndLineCap = 'Flat'
            if ((Get-Setting $element 'stroke-linecap' 'butt') -eq 'round') { $pen.StartLineCap = $pen.EndLineCap = 'Round' }
            if ((Get-Setting $element 'stroke-linejoin' 'miter') -eq 'round') { $pen.LineJoin = 'Round' }
            $dashes = $element.GetAttribute('stroke-dasharray')
            if ($dashes) {
                # WPF counts dashes in multiples of the line width, the SVG counts them in drawing units.
                $lengths = [double[]]($dashes -split '[ ,]+' | ForEach-Object { (Get-Number $_ 1) / $drawnWidth })
                $pen.DashStyle = New-Object System.Windows.Media.DashStyle $lengths, 0
                $pen.DashCap = $pen.StartLineCap
            }
            $pieces += $geometry.GetWidenedPathGeometry($pen, 0.005, 'Absolute')
        }
    }

    if ($pieces.Count -eq 0) { throw "$path has nothing this script can draw. It reads paths, rectangles and embedded PNG pixel art." }

    $shape = $pieces[0]
    foreach ($piece in $pieces | Select-Object -Skip 1) { $shape = [System.Windows.Media.Geometry]::Combine($shape, $piece, 'Union', $null) }
    $shape = [System.Windows.Media.Geometry]::Combine($shape, [System.Windows.Media.Geometry]::Empty, 'Union', (New-Object System.Windows.Media.ScaleTransform $scale, $scale))

    # Two decimals are plenty at button size and keep the text short.
    $text = $shape.ToString($invariant)
    return [regex]::Replace($text, '-?\d+\.\d+', { param($match) ([double]::Parse($match.Value, $invariant)).ToString('0.##', $invariant) })
}

$lines = @(
    'namespace RoninVitals.Analyzer;'
    ''
    '/// <summary>'
    '/// Icon shapes for the Analyzer, filled shapes in a 24 by 24 box. Generated by tools/convert-icons.ps1 from the SVG files in'
    '/// RoninVitals/Assets/Icon. Do not edit by hand: replace an SVG and run the script again.'
    '/// </summary>'
    'public static class AnalyzerIcons'
    '{'
)
foreach ($file in Get-ChildItem -LiteralPath $IconFolder -Filter *.svg | Sort-Object Name) {
    $name = (($file.BaseName -split '[_\- ]') | ForEach-Object { $_.Substring(0, 1).ToUpperInvariant() + $_.Substring(1) }) -join ''
    $lines += "    public const string $name = `"$(Convert-Svg $file.FullName)`";"
}
$lines += '}'

[System.IO.File]::WriteAllText((Resolve-Path -LiteralPath (Split-Path $OutputFile)).Path + '\' + (Split-Path $OutputFile -Leaf), ($lines -join "`r`n") + "`r`n", (New-Object System.Text.UTF8Encoding $false))
Write-Host "Wrote $OutputFile"
