param(
    [Parameter(Mandatory = $true)]
    [string]$TargetExe,
    [string]$PfxPath = (Join-Path $PSScriptRoot "..\certs\private\WinXCleanup-Dev.pfx"),
    [string]$PasswordFile = (Join-Path $PSScriptRoot "..\certs\private\cert.password"),
    [string]$TimestampServer = "http://timestamp.digicert.com"
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $TargetExe)) {
    throw "Target executable not found: $TargetExe"
}

if (-not (Test-Path $PfxPath)) {
    throw "PFX certificate not found at $PfxPath. Run scripts\generate-dev-cert.ps1 first or pass -PfxPath."
}

$password = if ($env:SIGN_CERT_PASSWORD) {
    $env:SIGN_CERT_PASSWORD
} elseif (Test-Path $PasswordFile) {
    (Get-Content $PasswordFile -Raw).Trim()
} else {
    throw "No password found. Set `$env:SIGN_CERT_PASSWORD or create $PasswordFile."
}

$securePw = ConvertTo-SecureString -String $password -Force -AsPlainText
$cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($PfxPath, $securePw)

$result = Set-AuthenticodeSignature `
    -FilePath $TargetExe `
    -Certificate $cert `
    -HashAlgorithm SHA256 `
    -TimestampServer $TimestampServer

if ($result.Status -eq "NotSigned") {
    throw "Failed to sign $TargetExe ($($result.StatusMessage))"
}

# If timestamp server was unreachable offline, retry without timestamp
if ($result.Status -eq "UnknownError" -and $result.StatusMessage -match "timestamp") {
    $result = Set-AuthenticodeSignature -FilePath $TargetExe -Certificate $cert -HashAlgorithm SHA256
}

Write-Host "Signed: $TargetExe"
Write-Host "  Signer: $($result.SignerCertificate.Subject)"
Write-Host "  Thumb : $($result.SignerCertificate.Thumbprint)"
Write-Host "  Status: $($result.Status) ($($result.StatusMessage))"
