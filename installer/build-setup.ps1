$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
& .\build.ps1 -Lite
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
New-Item -ItemType Directory -Force -Path release | Out-Null
& "$framework\csc.exe" /nologo /optimize+ /codepage:65001 /target:winexe /platform:x64 /win32icon:build\Downverse.ico /resource:build\Downverse-Lite.exe,Downverse.exe /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:Microsoft.CSharp.dll /out:release\Downverse-Setup-10.0-x64.exe installer\Setup.cs SystemTools.cs
if ($LASTEXITCODE) {throw 'Setup compilation failed'}
