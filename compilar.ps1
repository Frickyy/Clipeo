# Compila Clipeo.exe con el compilador de C# que ya trae Windows. No hace falta instalar nada.
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot 'src'
$ico = Join-Path $src 'clipeo.ico'

if (-not (Test-Path $ico)) {
    Add-Type -AssemblyName System.Drawing
    $b = New-Object Drawing.Bitmap 256, 256
    $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $p.AddArc(8,8,120,120,180,90); $p.AddArc(128,8,120,120,270,90)
    $p.AddArc(128,128,120,120,0,90); $p.AddArc(8,128,120,120,90,90); $p.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(20,22,26))), $p)
    $c = [Drawing.Color]::FromArgb(255,107,74)
    $g.DrawEllipse((New-Object Drawing.Pen $c, 26), 58, 58, 140, 140)
    $g.FillEllipse((New-Object Drawing.SolidBrush $c), 98, 98, 60, 60)
    $g.Dispose()
    $ms = New-Object IO.MemoryStream; $b.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $png = $ms.ToArray()
    $w = New-Object IO.BinaryWriter ([IO.File]::Create($ico))
    $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]1)
    $w.Write([byte[]](0,0,0,0)); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$png.Length); $w.Write([uint32]22); $w.Write($png); $w.Close()
}

$exe = Join-Path $PSScriptRoot 'Clipeo.exe'
$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"; $meta = "$env:WINDIR\System32\WinMetadata"
& "$net\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
    "/out:$exe" "/win32icon:$ico" "/win32manifest:$src\app.manifest" /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    "/r:$net\WPF\System.Speech.dll" "/r:$net\System.Runtime.dll" "/r:$net\System.Runtime.InteropServices.WindowsRuntime.dll" `
    "/r:$net\System.Runtime.WindowsRuntime.dll" "/r:$meta\Windows.AI.winmd" "/r:$meta\Windows.Foundation.winmd" "/r:$meta\Windows.Storage.winmd" "$src\*.cs"
if ($LASTEXITCODE) { throw 'La compilacion ha fallado' }
Copy-Item "$src\app.config" "$exe.config" -Force
Write-Output "Listo: $exe"
