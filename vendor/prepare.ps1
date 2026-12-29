# Verify the parser, WebView2 wrappers, loader and the official Edge extension.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
function Expand-DriftDependency([string]$package,[string]$version,[string]$sha,[string[]]$entries) {
    $filename="$package.$version.nupkg"
    $source=Join-Path $PSScriptRoot $filename
    if (!(Test-Path -LiteralPath $source)) {
        Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/$package/$version/$filename" -OutFile $source
    }
    if ((Get-FileHash -LiteralPath $source).Hash -ne $sha) {throw "Package checksum failed for $package"}
    $zip=[IO.Compression.ZipFile]::OpenRead($source)
    try {
        foreach($path in $entries) {
            $part=$zip.GetEntry($path)
            $output=Join-Path $PSScriptRoot $part.Name
            [IO.Compression.ZipFileExtensions]::ExtractToFile($part,$output,$true)
        }
    } finally { $zip.Dispose() }
}
Expand-DriftDependency 'htmlagilitypack' '1.13.2' '3A7FE62BEB32FC0AB45615CE2A0FC8ED311A441FD03FA6FE4F1FB28A0E771D20' @('lib/Net45/HtmlAgilityPack.dll')
Expand-DriftDependency 'microsoft.web.webview2' '1.0.4443.33' 'A570CB0767DB31C525040C4F889AA32CEDBD71FF92D5FC2E0E98B85F9530D44B' @(
    'lib/net462/Microsoft.Web.WebView2.Core.dll',
    'lib/net462/Microsoft.Web.WebView2.Wpf.dll',
    'runtimes/win-x64/native/WebView2Loader.dll'
)

$ubol=Join-Path $PSScriptRoot 'ubol.zip'
if(!(Test-Path -LiteralPath $ubol)){
    Invoke-WebRequest 'https://github.com/uBlockOrigin/uBOL-home/releases/download/2026.1228.1533/uBOLite_2026.1228.1533.edge.zip' -OutFile $ubol
}
if((Get-FileHash -LiteralPath $ubol).Hash -ne '969748b7199b13b7a43cc693fccf38b585e4335fa04cd02c13b48fdeadafdba9'){throw 'uBlock Origin Lite package checksum failed'}
