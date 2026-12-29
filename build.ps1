param([switch]$Test,[switch]$Bundled,[switch]$Lite,[switch]$Stage,[switch]$Offline)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
New-Item -ItemType Directory -Force -Path build | Out-Null
Add-Type -AssemblyName System.Drawing
# Multi-resolution Windows icon, matching the folded V in the sidebar.
$images = foreach ($size in 16,24,32,48,64,128,256) {
    $bitmap = [Drawing.Bitmap]::new($size,$size)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = 'AntiAlias'
    $graphics.ScaleTransform($size/64.0,$size/64.0)
    $shape = [Drawing.Drawing2D.GraphicsPath]::new()
    $shape.AddArc(1,1,36,36,180,90)
    $shape.AddArc(27,1,36,36,270,90)
    $shape.AddArc(27,27,36,36,0,90)
    $shape.AddArc(1,27,36,36,90,90)
    $shape.CloseFigure()
    $paint=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0,0,64,64), [Drawing.Color]::FromArgb(70,70,239), [Drawing.Color]::FromArgb(23,18,91),45)
    $graphics.FillPath($paint,$shape)
    $brush=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#F4FBFF'))
    $graphics.FillPolygon($brush,[Drawing.Point[]]@([Drawing.Point]::new(8,17),[Drawing.Point]::new(22,17),[Drawing.Point]::new(39,46),[Drawing.Point]::new(32,57)))
    $brush.Dispose()
    $brush=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#90A1FF'))
    $graphics.FillPolygon($brush,[Drawing.Point[]]@([Drawing.Point]::new(24,43),[Drawing.Point]::new(32,30),[Drawing.Point]::new(39,46),[Drawing.Point]::new(32,57)))
    $brush.Dispose()
    $brush=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#50F3D1'))
    $graphics.FillPolygon($brush,[Drawing.Point[]]@([Drawing.Point]::new(42,17),[Drawing.Point]::new(56,17),[Drawing.Point]::new(32,57),[Drawing.Point]::new(25,45)))
    $brush.Dispose()
    $brush=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#FFFFFF'))
    $graphics.FillPolygon($brush,[Drawing.Point[]]@([Drawing.Point]::new(32,7),[Drawing.Point]::new(38,16),[Drawing.Point]::new(32,26),[Drawing.Point]::new(26,16)))
    $brush.Dispose()
    if ($size -in 16,32,48,128) {
        $imagePath=Join-Path $PSScriptRoot ("extension\icon"+$size+".png")
        if(Test-Path -LiteralPath (Join-Path $PSScriptRoot 'extension')){
            $bitmap.Save($imagePath,[Drawing.Imaging.ImageFormat]::Png)
        }
    }
    $memory=[IO.MemoryStream]::new()
    $bitmap.Save($memory,[Drawing.Imaging.ImageFormat]::Png)
    [pscustomobject]@{Width=$size;Bytes=$memory.ToArray()}
    foreach($item in $memory,$paint,$shape,$graphics,$bitmap){$item.Dispose()}
}
$stream=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot 'build\Downverse.ico')))
try {
    $stream.Write([uint16]0)
    $stream.Write([uint16]1)
    $stream.Write([uint16]$images.Count)
    $offset=6+16*$images.Count
    foreach ($item in $images) {
        $stream.Write([byte]($item.Width%256))
        $stream.Write([byte]($item.Width%256))
        $stream.Write([uint16]0)
        $stream.Write([uint16]1)
        $stream.Write([uint16]32)
        $stream.Write([int]$item.Bytes.Length)
        $stream.Write([int]$offset)
        $offset+=$item.Bytes.Length
    }
    foreach($item in $images){$stream.Write([byte[]]$item.Bytes)}
}finally{$stream.Dispose()}
$refs = @('System.IO.Compression','System.IO.Compression.FileSystem','System.Xaml','System.Web.Extensions','System.Windows.Forms','System.Drawing','WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework') | ForEach-Object { "/reference:$framework\$_.dll" }
$mode = @('/target:winexe','/out:Downverse.exe')
if ($Stage) { $mode = @('/target:winexe','/out:build\Downverse-10.0.exe') }
if ($Lite) { $mode = @('/target:winexe','/out:build\Downverse-Lite.exe','/define:LITE') }
if ($Test) { $mode = @('/target:exe','/out:build\Test.exe','/main:Drift.Tests','tests\Tests.cs','tests\DetectionTests.cs') }
if ((!$Test -or $Bundled) -and !$Lite) {
    & .\pack.ps1
    $mode += '/resource:build\tools.zip,tools.zip'
}
if ($Offline) {
    if ((Get-FileHash -LiteralPath build\ggml-tiny.bin).Hash -ne 'be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21') { throw 'Model is missing or has the wrong SHA-256.' }
    $mode += '/resource:build\ggml-tiny.bin,ggml-tiny.bin'
}
& .\vendor\prepare.ps1
foreach ($assembly in 'Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','HtmlAgilityPack.dll') {
    $refs += "/reference:vendor\$assembly"
    $mode += "/resource:vendor\$assembly,$assembly"
}
$mode += '/resource:vendor\WebView2Loader.dll,WebView2Loader.dll'
& "$framework\csc.exe" /platform:x64  /nologo /optimize+ /utf8output /codepage:65001 /win32icon:build\Downverse.ico /resource:vendor\ubol.zip,ubol.zip /resource:Theme.xaml /resource:Main.xaml /resource:Row.xaml @refs @mode Engine.cs LinkInput.cs App.cs Dialogs.cs Features.cs Studio.cs Inspect.cs SystemTools.cs Desktop.cs Release.cs LibraryView.cs Editor.cs Smart.cs Hub.cs Pro.cs Speech.cs Integration.cs Detection.cs Finder.cs Playback.cs Cards.cs Browser.cs Study.cs Updater.cs
if ($LASTEXITCODE) { throw 'Compilation failed' }
