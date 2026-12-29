# PowerShell 7. Keep the private RSA PEM outside the project.
param([Parameter(Mandatory)][string]$PrivateKeyPath)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$keyPath=(Resolve-Path -LiteralPath $PrivateKeyPath).ProviderPath
if ($keyPath.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)) {throw 'Store the private key outside the repository.'}
$exe=Join-Path $root 'Downverse.exe'
$version=[Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion
$hash=(Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
$bytes=[Text.Encoding]::UTF8.GetBytes("Downverse-x64 $version $hash")
$rsa=[Security.Cryptography.RSA]::Create()
try {
    $rsa.ImportFromPem([IO.File]::ReadAllText($keyPath))
    if($rsa.KeySize -lt 2048){throw 'Use an RSA key of at least 2048 bits.'}
    $public=$rsa.ToXmlString($false)
    $pin=Join-Path $PSScriptRoot 'public.xml'
    if((Test-Path -LiteralPath $pin) -and [IO.File]::ReadAllText($pin).Trim() -ne $public){throw 'The verification key does not match.'}
    $signature=$rsa.SignData($bytes,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
    [IO.File]::WriteAllText($pin,$public)
    [IO.File]::WriteAllBytes((Join-Path $root 'release\downverse.txt'),$bytes)
    [IO.File]::WriteAllBytes((Join-Path $root 'release\downverse.sig'),$signature)
} finally { $rsa.Dispose() }
