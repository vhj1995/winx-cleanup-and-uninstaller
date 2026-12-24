using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WinXCleanup.Models;

namespace WinXCleanup.Services;

public interface IUpdateService
{
    Version CurrentVersion { get; }
    string CurrentVersionText { get; }
    Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default);
    Task<UpdateDownloadResult> DownloadAndVerifyAsync(
        UpdateInfo update,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
    bool LaunchDetachedUpdater(string stagedExePath, string stagingDir, out string? errorMessage);
    void CleanupStagingDirectory(string? stagingDir);
}

public sealed partial class UpdateService : IUpdateService
{
    public const string RepoOwner = "vhj1995";
    public const string RepoName = "winx-cleaner-n-uninstaller";
    public const string PreferredAssetName = "WinXCleanup-win-x64-portable.exe";

    private static readonly string LatestReleaseEndpoint =
        $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    private static readonly HttpClient SharedClient = CreateHttpClient();

    public Version CurrentVersion { get; }
    public string CurrentVersionText => $"v{CurrentVersion.Major}.{CurrentVersion.Minor}.{Math.Max(0, CurrentVersion.Build)}";

    public UpdateService()
    {
        var raw = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
        CurrentVersion = new Version(raw.Major, raw.Minor, Math.Max(0, raw.Build));
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(5)
        };
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("WinXCleanupFree", $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}"));
        return client;
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var checkCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            checkCts.CancelAfter(TimeSpan.FromSeconds(15));

            using var response = await SharedClient.GetAsync(LatestReleaseEndpoint, checkCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult
                {
                    Success = false,
                    ErrorMessage = response.StatusCode == System.Net.HttpStatusCode.NotFound
                        ? "No published GitHub releases found yet."
                        : response.StatusCode == System.Net.HttpStatusCode.Forbidden
                            ? "GitHub API rate limit reached. Try again later."
                            : $"GitHub returned HTTP {(int)response.StatusCode}."
                };
            }

            await using var stream = await response.Content.ReadAsStreamAsync(checkCts.Token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: checkCts.Token).ConfigureAwait(false);
            var root = doc.RootElement;

            string tagName = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? string.Empty : string.Empty;
            if (!TryParseSemanticVersion(tagName, out var remoteVersion))
            {
                return new UpdateCheckResult
                {
                    Success = false,
                    ErrorMessage = $"Could not parse release tag '{tagName}'."
                };
            }

            string releaseUrl = root.TryGetProperty("html_url", out var htmlEl) ? htmlEl.GetString() ?? string.Empty : string.Empty;
            string body = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? string.Empty : string.Empty;
            DateTimeOffset? publishedAt = null;
            if (root.TryGetProperty("published_at", out var pubEl) &&
                DateTimeOffset.TryParse(pubEl.GetString(), out var parsedDate))
            {
                publishedAt = parsedDate;
            }

            string downloadUrl = string.Empty;
            string assetName = string.Empty;
            string checksumUrl = string.Empty;
            long assetSize = 0;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
                    string url = asset.TryGetProperty("browser_download_url", out var uEl) ? uEl.GetString() ?? string.Empty : string.Empty;
                    long size = asset.TryGetProperty("size", out var sEl) ? sEl.GetInt64() : 0;

                    if (name.Equals(PreferredAssetName, StringComparison.OrdinalIgnoreCase))
                    {
                        downloadUrl = url;
                        assetName = name;
                        assetSize = size;
                    }
                    else if (string.IsNullOrEmpty(downloadUrl) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        downloadUrl = url;
                        assetName = name;
                        assetSize = size;
                    }

                    if (name.Equals(PreferredAssetName + ".sha256", StringComparison.OrdinalIgnoreCase))
                    {
                        checksumUrl = url;
                    }
                    else if (string.IsNullOrEmpty(checksumUrl) && name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase))
                    {
                        checksumUrl = url;
                    }
                }
            }

            bool isNewer = remoteVersion > CurrentVersion;
            var info = new UpdateInfo
            {
                TagName = tagName,
                Version = remoteVersion,
                ReleaseUrl = releaseUrl,
                DownloadUrl = downloadUrl,
                AssetName = assetName,
                ChecksumUrl = checksumUrl,
                AssetSizeBytes = assetSize,
                ReleaseNotes = body,
                PublishedAt = publishedAt
            };

            return new UpdateCheckResult
            {
                Success = true,
                IsUpdateAvailable = isNewer && !string.IsNullOrEmpty(downloadUrl),
                Update = info
            };
        }
        catch (OperationCanceledException)
        {
            return new UpdateCheckResult
            {
                Success = false,
                ErrorMessage = "Update check timed out."
            };
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult
            {
                Success = false,
                ErrorMessage = ex.Message
            };
        }
    }

    public async Task<UpdateDownloadResult> DownloadAndVerifyAsync(
        UpdateInfo update,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(update.DownloadUrl))
        {
            return new UpdateDownloadResult { Success = false, ErrorMessage = "Release has no downloadable .exe asset." };
        }

        if (string.IsNullOrWhiteSpace(update.ChecksumUrl))
        {
            return new UpdateDownloadResult { Success = false, ErrorMessage = "Release is missing a .sha256 checksum file. Update aborted for safety." };
        }

        // Strict %TEMP%-only staging directory (never next to the portable EXE)
        string stagingDir = Path.Combine(Path.GetTempPath(), $"WinXCleanup_Update_{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDir);

        string stagedExe = Path.Combine(stagingDir, string.IsNullOrWhiteSpace(update.AssetName) ? PreferredAssetName : update.AssetName);
        string stagedSha = stagedExe + ".sha256";

        try
        {
            // 1. Download SHA-256 checksum file first
            string checksumContent;
            using (var shaResp = await SharedClient.GetAsync(update.ChecksumUrl, cancellationToken).ConfigureAwait(false))
            {
                shaResp.EnsureSuccessStatusCode();
                checksumContent = await shaResp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                await File.WriteAllTextAsync(stagedSha, checksumContent, Encoding.ASCII, cancellationToken).ConfigureAwait(false);
            }

            var shaMatch = Sha256HexRegex().Match(checksumContent);
            if (!shaMatch.Success)
            {
                CleanupStagingDirectory(stagingDir);
                return new UpdateDownloadResult
                {
                    Success = false,
                    ErrorMessage = "Invalid SHA-256 checksum file format."
                };
            }
            string expectedHash = shaMatch.Value.ToLowerInvariant();

            // 2. Stream portable executable directly into %TEMP% subfolder
            using (var resp = await SharedClient.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                long totalBytes = resp.Content.Headers.ContentLength ?? update.AssetSizeBytes;

                await using var netStream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var fileStream = new FileStream(stagedExe, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

                byte[] buffer = new byte[81920];
                long readTotal = 0;
                int bytesRead;

                while ((bytesRead = await netStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                    readTotal += bytesRead;
                    if (totalBytes > 0)
                    {
                        progress?.Report(Math.Clamp((double)readTotal / totalBytes * 100.0, 0, 100));
                    }
                }
            }

            // 3. Verify SHA-256 hash strictly before allowing replacement
            string actualHash;
            await using (var verifyStream = File.OpenRead(stagedExe))
            {
                byte[] hashBytes = await SHA256.HashDataAsync(verifyStream, cancellationToken).ConfigureAwait(false);
                actualHash = Convert.ToHexString(hashBytes).ToLowerInvariant();
            }

            if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                CleanupStagingDirectory(stagingDir);
                return new UpdateDownloadResult
                {
                    Success = false,
                    ErrorMessage = $"SHA-256 mismatch! Expected {expectedHash[..12]}..., got {actualHash[..12]}.... Temporary download was removed."
                };
            }

            progress?.Report(100);
            return new UpdateDownloadResult
            {
                Success = true,
                StagedExePath = stagedExe,
                StagingDirectory = stagingDir,
                VerifiedSha256 = actualHash
            };
        }
        catch (OperationCanceledException)
        {
            CleanupStagingDirectory(stagingDir);
            return new UpdateDownloadResult
            {
                Success = false,
                ErrorMessage = "Download cancelled."
            };
        }
        catch (Exception ex)
        {
            CleanupStagingDirectory(stagingDir);
            return new UpdateDownloadResult
            {
                Success = false,
                ErrorMessage = $"Download failed: {ex.Message}"
            };
        }
    }

    public bool LaunchDetachedUpdater(string stagedExePath, string stagingDir, out string? errorMessage)
    {
        errorMessage = null;
        try
        {
            string? targetExe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(targetExe))
            {
                errorMessage = "Could not determine the running executable path.";
                return false;
            }

            int currentPid = Environment.ProcessId;
            string scriptPath = Path.Combine(stagingDir, "apply_update.ps1");

            string Esc(string s) => s.Replace("'", "''");

            // Pure ASCII script inside %TEMP%; never touches the portable EXE directory except replacing the EXE itself.
            string script = $$"""
                $ErrorActionPreference = 'Stop'
                $OriginalPid = {{currentPid}}
                $StagedExe = '{{Esc(stagedExePath)}}'
                $TargetExe = '{{Esc(targetExe)}}'
                $StagingDir = '{{Esc(stagingDir)}}'

                function Wait-ProcessExit([int]$ProcId, [int]$TimeoutSeconds) {
                    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
                    while ((Get-Date) -lt $deadline) {
                        $p = Get-Process -Id $ProcId -ErrorAction SilentlyContinue
                        if (-not $p) { return $true }
                        Start-Sleep -Milliseconds 300
                    }
                    return $false
                }

                try {
                    Wait-ProcessExit -ProcId $OriginalPid -TimeoutSeconds 15 | Out-Null
                    Start-Sleep -Milliseconds 400

                    $copied = $false
                    for ($i = 0; $i -lt 10; $i++) {
                        try {
                            [System.IO.File]::Copy($StagedExe, $TargetExe, $true)
                            $copied = $true
                            break
                        } catch [System.UnauthorizedAccessException] {
                            break
                        } catch [System.IO.IOException] {
                            Start-Sleep -Milliseconds 400
                        }
                    }

                    if (-not $copied) {
                        # Request UAC elevation for the copy step only if target directory is write-protected
                        $sEsc = $StagedExe.Replace("'", "''")
                        $tEsc = $TargetExe.Replace("'", "''")
                        $copyCmd = "[System.IO.File]::Copy('$sEsc', '$tEsc', `$true)"
                        $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($copyCmd))
                        Start-Process -FilePath 'powershell.exe' -Verb RunAs -Wait -WindowStyle Hidden -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-EncodedCommand', $encoded)
                    }

                    $workDir = Split-Path -Parent $TargetExe
                    Start-Process -FilePath $TargetExe -ArgumentList '--updated' -WorkingDirectory $workDir | Out-Null
                } finally {
                    Start-Sleep -Seconds 2
                    Remove-Item -LiteralPath $StagingDir -Recurse -Force -ErrorAction SilentlyContinue
                }
                """;

            File.WriteAllText(scriptPath, script, Encoding.ASCII);

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = stagingDir
            };

            var proc = Process.Start(startInfo);
            if (proc == null)
            {
                errorMessage = "Failed to start the updater helper process.";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    public void CleanupStagingDirectory(string? stagingDir)
    {
        if (string.IsNullOrWhiteSpace(stagingDir))
            return;

        try
        {
            // Safety: only ever delete inside %TEMP%
            string tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(stagingDir);
            if (full.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase) && Directory.Exists(full))
            {
                Directory.Delete(full, true);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    private static bool TryParseSemanticVersion(string tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag))
            return false;

        string clean = tag.Trim().TrimStart('v', 'V');
        int suffixIdx = clean.IndexOfAny(['-', '+']);
        if (suffixIdx >= 0)
            clean = clean[..suffixIdx];

        if (Version.TryParse(clean, out var parsed) && parsed != null)
        {
            version = new Version(parsed.Major, Math.Max(0, parsed.Minor), Math.Max(0, parsed.Build));
            return true;
        }

        return false;
    }

    [GeneratedRegex("[0-9a-fA-F]{64}")]
    private static partial Regex Sha256HexRegex();
}
