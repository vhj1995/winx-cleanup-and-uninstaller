# Code Signing Guide — WinX Cleanup Free

## Important: Self-Signed vs. Publicly Trusted Certificates

This project includes a local **self-signed Authenticode certificate** generated via `scripts\generate-dev-cert.ps1` and applied via `scripts\sign.ps1`.

- **Self-signed certs are NOT trusted automatically by other users' Windows PCs or SmartScreen.** They are useful for local testing, tamper checks, and CI dry-runs.
- **Never commit `*.pfx` or `certs/private/` to GitHub.** Both are excluded in `.gitignore`.
- To verify/trust the local dev cert on **your own PC only** (optional), run as Administrator:
  ```powershell
  Import-Certificate -FilePath .\certs\WinXCleanup-Dev.cer -CertStoreLocation Cert:\LocalMachine\Root
  ```

## Free Publicly Trusted Code Signing for GitHub Open Source Releases

When publishing **WinX Cleanup Free** publicly on GitHub so users do not get "Unknown Publisher" warnings:

1. **SignPath Foundation** (Recommended — free for open-source projects):
   - Host your repository publicly on GitHub under an OSI-approved license (e.g., MIT).
   - Apply at https://signpath.org/ for the open-source program.
   - SignPath signs releases directly in GitHub Actions so your private key never leaves their HSM.
2. **Azure Trusted Signing** (Low-cost Microsoft-native alternative):
   - Integrates with GitHub Actions (`azure/trusted-signing-action`) with fast SmartScreen reputation.
3. **Certum Open Source Code Signing** (Discounted OSS certificate):
   - Cloud/hardware certificate suitable for solo open-source maintainers.

### Local Signing Command

```powershell
# Generate local dev cert (one-time)
.\scripts\generate-dev-cert.ps1

# Sign the portable executable
.\scripts\sign.ps1 -TargetExe .\WinXCleanup\bin\Release\net8.0-windows10.0.19041.0\win-x64\publish\WinXCleanupFree.exe
```
