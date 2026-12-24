param(
    [string]$Subject = "CN=WinX Cleanup Free (Open Source Dev), O=WinX Cleanup, C=US",
    [string]$OutDir = (Join-Path $PSScriptRoot "..\certs\private"),
    [string]$PublicCertPath = (Join-Path $PSScriptRoot "..\certs\WinXCleanup-Dev.cer"),
    [int]$YearsValid = 3
)

$ErrorActionPreference = "Stop"

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
New-Item -ItemType Directory -Force -Path (Split-Path $PublicCertPath) | Out-Null

# Reuse existing dev cert if already generated
$pfxPath = Join-Path $OutDir "WinXCleanup-Dev.pfx"
$pwFile  = Join-Path $OutDir "cert.password"

$cert = New-SelfSignedCertificate `
    -Type CodeSigningCert `
    -Subject $Subject `
    -KeyAlgorithm RSA `
    -KeyLength 3072 `
    -HashAlgorithm SHA256 `
    -NotAfter (Get-Date).AddYears($YearsValid) `
    -CertStoreLocation "Cert:\CurrentUser\My"

# Generate a random strong password stored ONLY in the gitignored private folder
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$bytes = New-Object byte[] 24
$rng.GetBytes($bytes)
$plainPw = [Convert]::ToBase64String($bytes)
$securePw = ConvertTo-SecureString -String $plainPw -Force -AsPlainText

Export-PfxCertificate -Cert $cert -FilePath $pfxPath -Password $securePw | Out-Null
Export-Certificate -Cert $cert -FilePath $PublicCertPath | Out-Null
Set-Content -Path $pwFile -Value $plainPw -NoNewline

Write-Host "Generated self-signed Authenticode certificate:"
Write-Host "  Thumbprint : $($cert.Thumbprint)"
Write-Host "  Subject    : $($cert.Subject)"
Write-Host "  Valid until: $($cert.NotAfter.ToString('yyyy-MM-dd'))"
Write-Host "  Private PFX: $pfxPath (gitignored — NEVER upload to GitHub)"
Write-Host "  Public CER : $PublicCertPath (safe to share for local dev trust)"
