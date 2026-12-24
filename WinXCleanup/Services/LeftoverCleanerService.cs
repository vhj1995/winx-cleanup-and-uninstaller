using System.Diagnostics;
using System.Text;
using Microsoft.Win32;
using WinXCleanup.Helpers;
using WinXCleanup.Models;

namespace WinXCleanup.Services;

public interface ILeftoverCleanerService
{
    Task<LeftoverRemovalResult> RemoveLeftoversAsync(
        string appName,
        IReadOnlyList<LeftoverItem> items,
        bool useRecycleBin,
        CancellationToken cancellationToken);
}

public sealed class LeftoverCleanerService : ILeftoverCleanerService
{
    public Task<LeftoverRemovalResult> RemoveLeftoversAsync(
        string appName,
        IReadOnlyList<LeftoverItem> items,
        bool useRecycleBin,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            var skipped = new List<string>();
            int regRemoved = 0;
            int filesRemoved = 0;
            long bytesFreed = 0;
            string? backupPath = null;

            var regItems = items
                .Where(i => i.ItemType == LeftoverItemType.RegistryKey)
                .ToList();

            var fileItems = items
                .Where(i => i.ItemType != LeftoverItemType.RegistryKey)
                .ToList();

            // STEP 1: Mandatory .reg backup BEFORE deleting ANY registry keys!
            if (regItems.Count > 0)
            {
                var (ok, path, error) = ExportRegistryBackup(appName, regItems);
                if (!ok || string.IsNullOrEmpty(path))
                {
                    sw.Stop();
                    return new LeftoverRemovalResult
                    {
                        AppName = appName,
                        BackupFailed = true,
                        ErrorMessage = $"Registry backup failed — aborted registry deletion for safety. Details: {error}",
                        UsedRecycleBin = useRecycleBin,
                        Duration = sw.Elapsed
                    };
                }

                backupPath = path;

                // STEP 2: Delete checked registry keys (strictly verified against SafetyGuard)
                foreach (var regItem in regItems)
                {
                    if (cancellationToken.IsCancellationRequested) break;

                    string normKey = SafetyGuard.NormalizeRegistryKey(regItem.PathOrKey);
                    if (!SafetyGuard.IsSafeLeftoverRegistryKey(normKey))
                    {
                        skipped.Add($"{regItem.PathOrKey} — blocked by safety guard");
                        continue;
                    }

                    if (TryDeleteRegistryKey(normKey, out string? err))
                    {
                        regRemoved++;
                    }
                    else
                    {
                        skipped.Add($"{regItem.PathOrKey} — {err ?? "Failed to delete"}");
                    }
                }
            }

            // STEP 3: Delete checked files/folders/shortcuts (Recycle Bin by default)
            foreach (var item in fileItems)
            {
                if (cancellationToken.IsCancellationRequested) break;

                if (!SafetyGuard.IsSafeLeftoverPath(item.PathOrKey))
                {
                    skipped.Add($"{item.PathOrKey} — blocked by safety guard");
                    continue;
                }

                bool exists = File.Exists(item.PathOrKey) || Directory.Exists(item.PathOrKey);
                if (!exists)
                    continue;

                try
                {
                    if (useRecycleBin)
                    {
                        if (NativeMethods.MoveToRecycleBin(item.PathOrKey))
                        {
                            filesRemoved++;
                            bytesFreed += item.SizeBytes;
                        }
                        else
                        {
                            skipped.Add($"{item.PathOrKey} — Could not move to Recycle Bin (may be locked or require Admin)");
                        }
                    }
                    else
                    {
                        if (File.Exists(item.PathOrKey))
                        {
                            var fi = new FileInfo(item.PathOrKey);
                            if ((fi.Attributes & FileAttributes.ReadOnly) != 0)
                                fi.Attributes &= ~FileAttributes.ReadOnly;
                            File.Delete(item.PathOrKey);
                            filesRemoved++;
                            bytesFreed += item.SizeBytes;
                        }
                        else if (Directory.Exists(item.PathOrKey))
                        {
                            Directory.Delete(item.PathOrKey, true);
                            filesRemoved++;
                            bytesFreed += item.SizeBytes;
                        }
                    }
                }
                catch (Exception ex)
                {
                    skipped.Add($"{item.PathOrKey} — {ex.Message}");
                }
            }

            sw.Stop();
            return new LeftoverRemovalResult
            {
                AppName = appName,
                RegistryKeysRemoved = regRemoved,
                FilesRemoved = filesRemoved,
                BytesFreed = bytesFreed,
                BackupFilePath = backupPath,
                UsedRecycleBin = useRecycleBin,
                SkippedItems = skipped,
                Duration = sw.Elapsed
            };
        }, cancellationToken);
    }

    private static (bool Success, string? BackupPath, string? Error) ExportRegistryBackup(
        string appName,
        IReadOnlyList<LeftoverItem> regItems)
    {
        try
        {
            Directory.CreateDirectory(SafetyGuard.BackupDirectory);
            string safeName = SafetyGuard.SanitizeFileName(appName);
            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string finalPath = Path.Combine(SafetyGuard.BackupDirectory, $"backup_{safeName}_{timestamp}.reg");

            var combined = new StringBuilder();
            combined.AppendLine("Windows Registry Editor Version 5.00");
            combined.AppendLine($"; WinX Cleanup Free Registry Backup — {appName}");
            combined.AppendLine($"; Created: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            combined.AppendLine();

            int exportedCount = 0;

            foreach (var item in regItems)
            {
                string normKey = SafetyGuard.NormalizeRegistryKey(item.PathOrKey);
                if (!SafetyGuard.IsSafeLeftoverRegistryKey(normKey))
                    continue;

                if (!RegistryKeyExists(normKey))
                    continue;

                string tempFile = Path.Combine(SafetyGuard.BackupDirectory, $".tmp_{Guid.NewGuid():N}.reg");
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = Path.Combine(Environment.SystemDirectory, "reg.exe"),
                        Arguments = $"export \"{normKey}\" \"{tempFile}\" /y",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardError = true,
                        RedirectStandardOutput = true
                    };

                    using var proc = Process.Start(psi);
                    if (proc == null)
                        return (false, null, "Failed to start reg.exe for backup.");

                    proc.WaitForExit(15_000);
                    if (proc.ExitCode != 0 || !File.Exists(tempFile))
                    {
                        string stderr = proc.StandardError.ReadToEnd();
                        return (false, null, $"reg.exe export failed for '{normKey}' (exit {proc.ExitCode}): {stderr}");
                    }

                    string content = File.ReadAllText(tempFile, Encoding.Unicode);
                    // Strip duplicate header line
                    const string header = "Windows Registry Editor Version 5.00";
                    int headerIdx = content.IndexOf(header, StringComparison.OrdinalIgnoreCase);
                    if (headerIdx >= 0)
                    {
                        content = content[(headerIdx + header.Length)..].TrimStart('\r', '\n');
                    }

                    combined.AppendLine(content);
                    combined.AppendLine();
                    exportedCount++;
                }
                finally
                {
                    try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
                }
            }

            if (exportedCount == 0)
            {
                // Still write a verifiable backup note file so the user has an audit trail
                combined.AppendLine("; No existing matching keys remained to export.");
            }

            File.WriteAllText(finalPath, combined.ToString(), Encoding.Unicode);

            var fi = new FileInfo(finalPath);
            if (!fi.Exists || fi.Length == 0)
                return (false, null, "Backup file could not be verified on disk.");

            return (true, finalPath, null);
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
    }

    private static bool RegistryKeyExists(string normalizedKey)
    {
        var (hive, view, subPath) = SplitRegistryKey(normalizedKey);
        if (string.IsNullOrEmpty(subPath)) return false;

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(subPath, false);
            return key != null;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryDeleteRegistryKey(string normalizedKey, out string? error)
    {
        error = null;
        var (hive, view, subPath) = SplitRegistryKey(normalizedKey);
        if (string.IsNullOrEmpty(subPath))
        {
            error = "Invalid key path";
            return false;
        }

        int lastSlash = subPath.LastIndexOf('\\');
        if (lastSlash <= 0)
        {
            error = "Refused to delete top-level registry key";
            return false;
        }

        string parentPath = subPath[..lastSlash];
        string childName = subPath[(lastSlash + 1)..];

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var parent = baseKey.OpenSubKey(parentPath, writable: true);
            if (parent == null)
                return false;

            using var testChild = parent.OpenSubKey(childName, false);
            if (testChild == null)
                return false;

            testChild.Close();
            parent.DeleteSubKeyTree(childName, throwOnMissingSubKey: false);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            error = "Access denied (Admin rights required)";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static (RegistryHive Hive, RegistryView View, string SubPath) SplitRegistryKey(string normalizedKey)
    {
        if (normalizedKey.StartsWith(@"HKEY_CURRENT_USER\", StringComparison.OrdinalIgnoreCase))
        {
            return (RegistryHive.CurrentUser, RegistryView.Registry64, normalizedKey[18..]);
        }

        if (normalizedKey.StartsWith(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\", StringComparison.OrdinalIgnoreCase))
        {
            return (RegistryHive.LocalMachine, RegistryView.Registry32, "SOFTWARE\\" + normalizedKey[40..]);
        }

        if (normalizedKey.StartsWith(@"HKEY_LOCAL_MACHINE\", StringComparison.OrdinalIgnoreCase))
        {
            return (RegistryHive.LocalMachine, RegistryView.Registry64, normalizedKey[19..]);
        }

        return (RegistryHive.CurrentUser, RegistryView.Registry64, string.Empty);
    }
}
