# Generate gh.ico from the GitHub glyph (simple-icons svg): white mark on a dark rounded square
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = $PSScriptRoot
$svg = Get-Content (Join-Path $root 'github.svg') -Raw
$html = @"
<!doctype html><html><head><meta charset="utf-8"><style>
html,body{margin:0;padding:0;background:transparent;width:256px;height:256px;display:flex;align-items:center;justify-content:center}
.card{width:232px;height:232px;background:#0d1117;border-radius:52px;display:flex;align-items:center;justify-content:center}
svg{display:block;width:150px;height:150px}
</style></head><body>
<div class="card">$($svg -replace '<svg ', '<svg fill="#ffffff" ')</div>
</body></html>
"@
$htmlPath = Join-Path $root 'icon-gh-render.html'
Set-Content $htmlPath $html -Encoding UTF8

$chrome = 'C:\Program Files\Google\Chrome\Application\chrome.exe'
if (-not (Test-Path $chrome)) { $chrome = 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe' }

$png = Join-Path $root 'icon-gh-256.png'
if (Test-Path $png) { Remove-Item $png -Force }
$profile = Join-Path $env:TEMP ('chrome-icon-' + [guid]::NewGuid().ToString('N'))
$prevEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
& $chrome --headless=new --disable-gpu --no-sandbox --hide-scrollbars `
    --default-background-color=00000000 --window-size=256,256 `
    "--user-data-dir=$profile" "--screenshot=$png" ("file:///" + ($htmlPath -replace '\\','/')) 2>$null | Out-Null
$ErrorActionPreference = $prevEap
Start-Sleep -Milliseconds 800
if (-not (Test-Path $png)) { throw 'screenshot failed' }

$src = [Drawing.Image]::FromFile($png)
$sizes = 16, 24, 32, 48, 64, 128, 256
$images = @()
foreach ($s in $sizes) {
    $bmp = New-Object Drawing.Bitmap $s, $s, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.Clear([Drawing.Color]::Transparent)
    $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.DrawImage($src, 0, 0, $s, $s)
    $g.Dispose()
    $images += , $bmp
}
$src.Dispose()

# 32bpp DIB entries (best compatibility with System.Drawing.Icon)
$blobs = @()
foreach ($bmp in $images) {
    $w = $bmp.Width; $h = $bmp.Height
    $ms = New-Object IO.MemoryStream
    $bw = New-Object IO.BinaryWriter $ms
    $bw.Write([uint32]40); $bw.Write([int32]$w); $bw.Write([int32]($h * 2))
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]0)
    $bw.Write([uint32]($w * $h * 4)); $bw.Write([int32]0); $bw.Write([int32]0)
    $bw.Write([uint32]0); $bw.Write([uint32]0)
    for ($y = $h - 1; $y -ge 0; $y--) {
        for ($x = 0; $x -lt $w; $x++) {
            $c = $bmp.GetPixel($x, $y)
            $bw.Write([byte]$c.B); $bw.Write([byte]$c.G); $bw.Write([byte]$c.R); $bw.Write([byte]$c.A)
        }
    }
    $maskRow = [int][math]::Ceiling($w / 32.0) * 4
    $bw.Write((New-Object byte[] ($maskRow * $h)))
    $bw.Flush()
    $blobs += , $ms.ToArray()
    $bw.Dispose(); $ms.Dispose()
}
foreach ($b in $images) { $b.Dispose() }

$out = Join-Path $root 'gh.ico'
$fs = [IO.File]::Create($out)
$bw = New-Object IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $dim = 0
    if ($s -lt 256) { $dim = $s }
    $bw.Write([byte]$dim)
    $bw.Write([byte]$dim)
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$blobs[$i].Length); $bw.Write([uint32]$offset)
    $offset += $blobs[$i].Length
}
foreach ($b in $blobs) { $bw.Write($b) }
$bw.Flush(); $bw.Dispose(); $fs.Dispose()

Write-Host ("gh.ico: {0:N0} bytes, sizes {1}" -f (Get-Item $out).Length, ($sizes -join '/'))
