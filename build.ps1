# Builds ScreenSnapper.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
# No SDK or downloads needed.  Usage:  powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = Join-Path $root 'src'
$out  = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $out | Out-Null

# ---- icon: orange camera on a dark rounded square, PNG frames inside an .ico ----
Add-Type -AssemblyName System.Drawing
$ico = Join-Path $src 'app.ico'
$sizes = 16, 24, 32, 48, 64, 256
$frames = @()
foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $k = $s / 64.0
    function RR($x, $y, $w, $h, $r) {
        $p = New-Object System.Drawing.Drawing2D.GraphicsPath
        $d = $r * 2
        $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
        $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
        $p.CloseFigure(); return $p
    }
    $bg = RR (1*$k) (1*$k) (62*$k) (62*$k) (13*$k)
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 34, 34, 40))), $bg)
    $orange = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 110, 40))
    $g.FillPath($orange, (RR (22*$k) (14*$k) (20*$k) (10*$k) (3*$k)))
    $g.FillPath($orange, (RR (9*$k) (20*$k) (46*$k) (32*$k) (7*$k)))
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 34, 34, 40))), 21*$k, 25*$k, 22*$k, 22*$k)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)), 25*$k, 29*$k, 14*$k, 14*$k)
    # selection corners
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([Math]::Max(1, 3*$k))
    if ($s -ge 32) {
        $g.DrawLines($pen, [System.Drawing.PointF[]]@((New-Object System.Drawing.PointF (5*$k),(13*$k)), (New-Object System.Drawing.PointF (5*$k),(5*$k)), (New-Object System.Drawing.PointF (13*$k),(5*$k))))
        $g.DrawLines($pen, [System.Drawing.PointF[]]@((New-Object System.Drawing.PointF (59*$k),(51*$k)), (New-Object System.Drawing.PointF (59*$k),(59*$k)), (New-Object System.Drawing.PointF (51*$k),(59*$k))))
    }
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $frames += ,@($s, $ms.ToArray())
    $bmp.Dispose()
}
$fs = [System.IO.File]::Create($ico)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
    $s = $f[0]; $bytes = $f[1]
    $b = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$bytes.Length); $w.Write([UInt32]$offset)
    $offset += $bytes.Length
}
foreach ($f in $frames) { $w.Write([byte[]]$f[1]) }
$w.Close()

# ---- compile ----
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$fw  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$files = Get-ChildItem $src -Filter *.cs | ForEach-Object { $_.FullName }
$exe = Join-Path $out 'ScreenSnapper.exe'
& $csc /nologo /codepage:65001 /target:winexe /optimize+ /platform:anycpu "/out:$exe" "/win32icon:$ico" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:Microsoft.CSharp.dll /r:Microsoft.VisualBasic.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/resource:$(Join-Path $src 'goobers-logo.png'),ScreenSnapper.goobers-logo.png" $files
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
Copy-Item (Join-Path $root 'README.md') $out -Force -ErrorAction SilentlyContinue
Write-Host "Built $exe"
