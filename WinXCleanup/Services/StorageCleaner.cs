using System.Diagnostics;
using WinXCleanup.Helpers;
using WinXCleanup.Models;

namespace WinXCleanup.Services;

public interface IStorageCleaner
{
    Task<CleanupResult> CleanAsync(
        IReadOnlyList<CleanerCategory> selectedCategories,
        IProgress<CleanupProgressInfo>? progress,
        CancellationToken cancellationToken);
}

public sealed class StorageCleaner : IStorageCleaner
{
    public async Task<CleanupResult> CleanAsync(
        IReadOnlyList<CleanerCategory> selectedCategories,
        IProgress<CleanupProgressInfo>? progress,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        long bytesFreed = 0;
        int filesDeleted = 0;
        int filesSkipped = 0;
        var skippedLog = new List<string>();
        var cleanedCategories = new List<string>();
        bool cancelled = false;

        int total = selectedCategories.Count;
        int completed = 0;

        await Task.Run(() =>
        {
            foreach (var category in selectedCategories)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    cancelled = true;
                    break;
                }

                progress?.Report(new CleanupProgressInfo
                {
                    CurrentCategory = category.Name,
                    CurrentAction = $"Cleaning {category.Name}...",
                    CompletedCategories = completed,
                    TotalCategories = total,
                    BytesFreedSoFar = bytesFreed,
                    FilesDeletedSoFar = filesDeleted,
                    FilesSkippedSoFar = filesSkipped
                });

                bool emptiedRecycleBinOnce = false;

                foreach (var sub in category.SubItems)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        cancelled = true;
                        break;
                    }

                    if (!sub.IsSelected)
                        continue;

                    switch (sub.Kind)
                    {
                        case CleanerSubItemKind.RecycleBin:
                            if (!emptiedRecycleBinOnce)
                            {
                                long rbBytes = category.SubItems.Where(s => s.Kind == CleanerSubItemKind.RecycleBin).Sum(s => s.SizeBytes);
                                int rbItems = category.SubItems.Where(s => s.Kind == CleanerSubItemKind.RecycleBin).Sum(s => s.ItemCount);
                                if (rbItems > 0 || rbBytes > 0)
                                {
                                    uint flags = NativeMethods.SHERB_NOCONFIRMATION |
                                                 NativeMethods.SHERB_NOPROGRESSUI |
                                                 NativeMethods.SHERB_NOSOUND;
                                    int hr = NativeMethods.SHEmptyRecycleBin(nint.Zero, null, flags);
                                    if (hr == 0)
                                    {
                                        bytesFreed += rbBytes;
                                        filesDeleted += rbItems;
                                    }
                                    else
                                    {
                                        // S_FALSE / E_UNEXPECTED can happen if already empty or partially locked
                                        if (rbItems > 0)
                                        {
                                            skippedLog.Add($"Recycle Bin: shell returned 0x{hr:X8}");
                                        }
                                    }
                                }
                                emptiedRecycleBinOnce = true;
                            }
                            break;

                        case CleanerSubItemKind.FilePattern:
                        case CleanerSubItemKind.OldInstallers:
                            if (sub.HasCustomFileSelection || sub.DiscoveredFiles.Count > 0)
                            {
                                foreach (var entry in sub.DiscoveredFiles)
                                {
                                    if (cancellationToken.IsCancellationRequested)
                                    {
                                        cancelled = true;
                                        break;
                                    }

                                    if (!entry.IsSelected)
                                        continue;

                                    if (TryDeleteFile(entry.FullPath, out long freed, out string? error))
                                    {
                                        bytesFreed += freed;
                                        filesDeleted++;
                                    }
                                    else if (error != null)
                                    {
                                        filesSkipped++;
                                        AddSkipped(skippedLog, $"{entry.FullPath} — {error}");
                                    }
                                }
                            }
                            else
                            {
                                foreach (var file in sub.MatchedFiles)
                                {
                                    if (cancellationToken.IsCancellationRequested)
                                    {
                                        cancelled = true;
                                        break;
                                    }

                                    if (TryDeleteFile(file, out long freed, out string? error))
                                    {
                                        bytesFreed += freed;
                                        filesDeleted++;
                                    }
                                    else if (error != null)
                                    {
                                        filesSkipped++;
                                        AddSkipped(skippedLog, $"{file} — {error}");
                                    }
                                }
                            }
                            break;

                        case CleanerSubItemKind.DirectoryContents:
                        default:
                            if (sub.HasCustomFileSelection)
                            {
                                CleanSelectedFilesOnly(
                                    sub,
                                    ref bytesFreed,
                                    ref filesDeleted,
                                    ref filesSkipped,
                                    skippedLog,
                                    cancellationToken);
                            }
                            else
                            {
                                foreach (var targetDir in sub.GetAllTargetPaths())
                                {
                                    if (cancellationToken.IsCancellationRequested)
                                    {
                                        cancelled = true;
                                        break;
                                    }

                                    CleanDirectoryContents(
                                        targetDir,
                                        sub.IsBrowserCache,
                                        ref bytesFreed,
                                        ref filesDeleted,
                                        ref filesSkipped,
                                        skippedLog,
                                        cancellationToken);
                                }
                            }
                            break;
                    }
                }

                cleanedCategories.Add(category.Name);
                completed++;

                progress?.Report(new CleanupProgressInfo
                {
                    CurrentCategory = category.Name,
                    CurrentAction = $"Finished {category.Name}",
                    CompletedCategories = completed,
                    TotalCategories = total,
                    BytesFreedSoFar = bytesFreed,
                    FilesDeletedSoFar = filesDeleted,
                    FilesSkippedSoFar = filesSkipped
                });
            }
        }, cancellationToken).ConfigureAwait(false);

        sw.Stop();
        return new CleanupResult
        {
            BytesFreed = bytesFreed,
            FilesDeleted = filesDeleted,
            FilesSkipped = filesSkipped,
            Duration = sw.Elapsed,
            WasCancelled = cancelled,
            WasElevated = ProcessHelper.IsElevated(),
            SkippedLog = skippedLog,
            CategoriesCleaned = cleanedCategories
        };
    }

    private static void CleanSelectedFilesOnly(
        CleanerSubItem sub,
        ref long bytesFreed,
        ref int filesDeleted,
        ref int filesSkipped,
        List<string> skippedLog,
        CancellationToken ct)
    {
        foreach (var entry in sub.DiscoveredFiles)
        {
            if (ct.IsCancellationRequested) return;
            if (!entry.IsSelected) continue;

            if (sub.IsBrowserCache && SafetyGuard.IsProtectedBrowserDataFile(entry.FullPath))
                continue;

            string? dir = Path.GetDirectoryName(entry.FullPath);
            if (dir == null || !IsAllowedCleanerDirectory(dir))
            {
                AddSkipped(skippedLog, $"{entry.FullPath} — blocked by safety guard");
                continue;
            }

            if (TryDeleteFile(entry.FullPath, out long freed, out string? error))
            {
                bytesFreed += freed;
                filesDeleted++;
            }
            else if (error != null)
            {
                filesSkipped++;
                AddSkipped(skippedLog, $"{entry.FullPath} — {error}");
            }
        }
    }

    private static void CleanDirectoryContents(
        string directoryPath,
        bool isBrowserCache,
        ref long bytesFreed,
        ref int filesDeleted,
        ref int filesSkipped,
        List<string> skippedLog,
        CancellationToken ct)
    {
        if (!Directory.Exists(directoryPath))
            return;

        // Hard safety guard: never clean drive roots or protected system roots
        if (!IsAllowedCleanerDirectory(directoryPath))
        {
            AddSkipped(skippedLog, $"{directoryPath} — blocked by safety guard");
            return;
        }

        // Gather files safely (depth-first, avoiding reparse points)
        var dirs = new List<string>();
        var stack = new Stack<string>();
        stack.Push(directoryPath);

        while (stack.Count > 0)
        {
            if (ct.IsCancellationRequested) return;
            string current = stack.Pop();

            try
            {
                foreach (var file in Directory.EnumerateFiles(current))
                {
                    if (ct.IsCancellationRequested) return;

                    // Double-check browser cache guardrail
                    if (isBrowserCache && SafetyGuard.IsProtectedBrowserDataFile(file))
                        continue;

                    if (TryDeleteFile(file, out long freed, out string? error))
                    {
                        bytesFreed += freed;
                        filesDeleted++;
                    }
                    else if (error != null)
                    {
                        filesSkipped++;
                        AddSkipped(skippedLog, $"{file} — {error}");
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                filesSkipped++;
                AddSkipped(skippedLog, $"{current} — Access denied");
            }
            catch (IOException ex)
            {
                filesSkipped++;
                AddSkipped(skippedLog, $"{current} — {ex.Message}");
            }

            try
            {
                foreach (var dir in Directory.EnumerateDirectories(current))
                {
                    try
                    {
                        var di = new DirectoryInfo(dir);
                        if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                            continue;
                        stack.Push(dir);
                        dirs.Add(dir);
                    }
                    catch { }
                }
            }
            catch { }
        }

        // Remove now-empty subdirectories bottom-up (never remove sub.Path root itself)
        for (int i = dirs.Count - 1; i >= 0; i--)
        {
            if (ct.IsCancellationRequested) return;
            try
            {
                if (Directory.Exists(dirs[i]) && !Directory.EnumerateFileSystemEntries(dirs[i]).Any())
                {
                    Directory.Delete(dirs[i], false);
                }
            }
            catch
            {
                // Ignore non-empty or locked dirs
            }
        }
    }

    private static bool TryDeleteFile(string filePath, out long freedBytes, out string? skipReason)
    {
        freedBytes = 0;
        skipReason = null;

        try
        {
            var fi = new FileInfo(filePath);
            if (!fi.Exists) return false;
            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;

            long len = fi.Length;
            if ((fi.Attributes & FileAttributes.ReadOnly) != 0)
            {
                fi.Attributes &= ~FileAttributes.ReadOnly;
            }

            File.Delete(filePath);
            freedBytes = len;
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            skipReason = "Access denied / in use";
            return false;
        }
        catch (IOException)
        {
            skipReason = "Locked by another process";
            return false;
        }
        catch (Exception ex)
        {
            skipReason = ex.Message;
            return false;
        }
    }

    private static bool IsAllowedCleanerDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            string norm = SafetyGuard.NormalizePath(path);
            string? root = Path.GetPathRoot(norm);
            if (string.IsNullOrEmpty(root)) return false;
            if (string.Equals(norm, root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                return false;
            // Ensure at least 2 path segments beneath root
            string rel = norm[root.Length..];
            if (string.IsNullOrWhiteSpace(rel)) return false;

            // Never clean user profile root or Windows root directly
            if (norm.Equals(SafetyGuard.NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.Windows)), StringComparison.OrdinalIgnoreCase))
                return false;
            if (norm.Equals(SafetyGuard.NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), StringComparison.OrdinalIgnoreCase))
                return false;

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void AddSkipped(List<string> log, string entry)
    {
        // Cap log entries at 300 to avoid memory bloat if thousands of files are locked
        if (log.Count < 300)
            log.Add(entry);
    }
}
