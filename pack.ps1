$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
New-Item -ItemType Directory -Force -Path build | Out-Null
$files = @('yt-dlp.exe','ffmpeg.exe','ffprobe.exe','node.exe') | ForEach-Object { (Get-Command $_ -CommandType Application | Select-Object -First 1).Source }
$zipPath = Join-Path $PSScriptRoot 'build\tools.zip'
$stamp = ($files | ForEach-Object { (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash }) -join '-'
if ((Test-Path -LiteralPath $zipPath) -and (Test-Path build\tools.hash) -and (Get-Content build\tools.hash) -eq $stamp) { return }
$tempPath = Join-Path $PSScriptRoot ('build\' + [guid]::NewGuid().ToString('N') + '.zip')
$zip = [IO.Compression.ZipFile]::Open($tempPath, 'Create')
try {
    foreach($source in $files) {
        Write-Host "Packing $source"
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$source,[IO.Path]::GetFileName($source),'Optimal') | Out-Null
    }
} finally { $zip.Dispose() }
Move-Item -LiteralPath $tempPath -Destination $zipPath -Force
Set-Content -LiteralPath build\tools.hash -Value $stamp -Encoding ascii
