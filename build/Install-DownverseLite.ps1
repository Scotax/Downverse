$ErrorActionPreference='Stop'
$source = Join-Path $PSScriptRoot 'Downverse-Lite.exe'
if (!(Test-Path -LiteralPath $source)) {throw 'Extract both files to the same folder first.'}
$folder = Join-Path $env:LOCALAPPDATA 'Programs\Downverse Lite'
$exe = Join-Path $folder 'Downverse-Lite.exe'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
Copy-Item -LiteralPath $source -Destination $exe -Force
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Programs')) 'Downverse Lite.lnk'))
$link.TargetPath = $exe
$link.WorkingDirectory = $folder
$link.Save()
Write-Host 'Installed Downverse Lite for this account. Open it from Start. The Lite edition uses existing media tools.'
