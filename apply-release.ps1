param([switch]$Rollback)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$live = Join-Path $PSScriptRoot 'Downverse.exe'
$previous = Join-Path $PSScriptRoot 'build\previous-build.bak'
$stage = Join-Path $PSScriptRoot 'build\Downverse-10.0.exe'
if (Get-Process -Name Downverse,Drift -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $live }) { throw 'Close Downverse before replacing the build.' }
if ($Rollback) {
    if (!(Test-Path -LiteralPath $previous)) { throw 'No previous release has been saved.' }
    $next = Join-Path $PSScriptRoot 'build\rollback.tmp'
    Copy-Item -LiteralPath $previous -Destination $next -Force
    [IO.File]::Replace($next,$live,$previous)
} else {
    & .\build.ps1 -Stage -Offline
    $version=[Diagnostics.FileVersionInfo]::GetVersionInfo($stage)
    if ($version.FileVersion -ne '10.0.6.0' -or (Get-Item -LiteralPath $stage).Length -lt 100MB) { throw 'Unexpected release package.' }
    if (Test-Path -LiteralPath $live) { [IO.File]::Replace($stage,$live,$previous) } else { [IO.File]::Move($stage,$live) }
}
Get-Item -LiteralPath $live | Select-Object FullName,Length,@{Name='Version';Expression={$_.VersionInfo.ProductVersion}}
