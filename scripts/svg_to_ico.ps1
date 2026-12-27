param(
    [Parameter(Mandatory=$true)][string]$SvgPath,
    [Parameter(Mandatory=$true)][string]$IcoPath,
    [string]$PreviewPngPath = ''
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$edgePath = 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
if (-not (Test-Path $edgePath)) {
    $edgePath = 'C:\Program Files\Microsoft\Edge\Application\msedge.exe'
}
if (-not (Test-Path $edgePath)) {
    throw "Microsoft Edge not found for headless SVG rasterization."
}

$tmpDir = Join-Path $env:TEMP ("neontxt_ico_" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $tmpDir | Out-Null

try {
    $svgContent = [System.IO.File]::ReadAllText($SvgPath, [System.Text.Encoding]::UTF8)
    $html = @"
<!doctype html>
<html>
<head>
<meta charset="utf-8">
<style>
  html, body { margin: 0; padding: 0; width: 512px; height: 512px; background: transparent; overflow: hidden; }
  svg { display: block; width: 512px; height: 512px; }
</style>
</head>
<body>
$svgContent
</body>
</html>
"@
    $htmlPath = Join-Path $tmpDir 'icon.html'
    $rawPng = Join-Path $tmpDir 'icon_512.png'
    $userDataDir = Join-Path $tmpDir 'edge_profile'
    [System.IO.File]::WriteAllText($htmlPath, $html, (New-Object System.Text.UTF8Encoding($false)))

    $fileUri = 'file:///' + ($htmlPath -replace '\\', '/')
    $edgeArgs = @(
        '--headless=new',
        '--disable-gpu',
        '--no-first-run',
        '--no-default-browser-check',
        '--hide-scrollbars',
        '--force-device-scale-factor=1',
        '--default-background-color=00000000',
        '--window-size=512,512',
        "--user-data-dir=$userDataDir",
        "--screenshot=$rawPng",
        $fileUri
    )

    $proc = Start-Process -FilePath $edgePath -ArgumentList $edgeArgs -PassThru -WindowStyle Hidden
    if (-not $proc.WaitForExit(20000)) {
        try { $proc.Kill() } catch {}
        throw "Edge headless SVG render timed out."
    }
    if (-not (Test-Path $rawPng)) {
        throw "Edge headless did not produce $rawPng"
    }

    if ($PreviewPngPath) {
        Copy-Item -Force $rawPng $PreviewPngPath
    }

    # Build a crisp multi-resolution PNG-compressed Windows .ico (16, 24, 32, 48, 64, 128, 256)
    $srcBmp = [System.Drawing.Bitmap]::FromFile($rawPng)
    $sizes = @(16, 24, 32, 48, 64, 128, 256)
    $frames = New-Object System.Collections.Generic.List[object]

    foreach ($sz in $sizes) {
        $dst = New-Object System.Drawing.Bitmap($sz, $sz, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($dst)
        $g.Clear([System.Drawing.Color]::Transparent)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $g.DrawImage($srcBmp, 0, 0, $sz, $sz)
        $g.Dispose()

        $ms = New-Object System.IO.MemoryStream
        $dst.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $bytes = $ms.ToArray()
        $ms.Dispose()
        $dst.Dispose()

        $frames.Add([PSCustomObject]@{ Size = $sz; Bytes = $bytes })
    }
    $srcBmp.Dispose()

    $icoStream = New-Object System.IO.FileStream($IcoPath, [System.IO.FileMode]::Create)
    $bw = New-Object System.IO.BinaryWriter($icoStream)
    $bw.Write([UInt16]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]$frames.Count)

    $offset = 6 + (16 * $frames.Count)
    foreach ($f in $frames) {
        $dimByte = if ($f.Size -ge 256) { [Byte]0 } else { [Byte]$f.Size }
        $bw.Write($dimByte)
        $bw.Write($dimByte)
        $bw.Write([Byte]0)
        $bw.Write([Byte]0)
        $bw.Write([UInt16]1)
        $bw.Write([UInt16]32)
        $bw.Write([UInt32]$f.Bytes.Length)
        $bw.Write([UInt32]$offset)
        $offset += $f.Bytes.Length
    }
    foreach ($f in $frames) {
        $bw.Write($f.Bytes)
    }
    $bw.Close()
    $icoStream.Close()

    Write-Host ("Generated multi-res ICO from SVG: {0} ({1} sizes, {2:N0} bytes)" -f $IcoPath, $frames.Count, (Get-Item $IcoPath).Length)
}
finally {
    if (Test-Path $tmpDir) {
        Remove-Item -Recurse -Force $tmpDir -ErrorAction SilentlyContinue
    }
}
