using System.Diagnostics;
using System.Runtime.InteropServices;
using WinXCleanup.Helpers;
using WinXCleanup.Models;

namespace WinXCleanup.Services;

public interface IStorageScanner
{
    List<CleanerCategory> CreateDefaultCategories();
    Task ScanAsync(
        IReadOnlyList<CleanerCategory> categories,
        IProgress<ScanProgressInfo>? progress,
        Action<CleanerCategory>? onCategoryCompleted,
        CancellationToken cancellationToken);
}

public sealed class StorageScanner : IStorageScanner
{
    public List<CleanerCategory> CreateDefaultCategories()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string downloads = Path.Combine(userProfile, "Downloads");

        var categories = new List<CleanerCategory>
        {
            BuildUserTempCategory(localAppData),
            BuildSystemTempCategory(windowsDir),
            BuildWindowsUpdateCategory(windowsDir, programData),
            BuildRecycleBinCategory(),
            BuildShaderAndThumbCategory(localAppData),
            BuildWerAndCrashDumpsCategory(localAppData, programData, windowsDir),
            BuildBrowserCachesCategory(localAppData, appData),
            BuildDownloadsCategory(downloads),
        };

        return categories;
    }

    private static CleanerCategory BuildUserTempCategory(string localAppData)
    {
        var cat = new CleanerCategory
        {
            Id = "user_temp",
            Name = "User Temporary Files",
            Description = "Temporary files created by user apps (%TEMP%) that are safe to remove.",
            IconGlyph = "\uE74D",
            AccentHex = "#0A84FF",
            RequiresAdmin = false,
            DefaultSelected = true,
            IsSelected = true
        };

        string tempPath = Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar);
        cat.SubItems.Add(new CleanerSubItem
        {
            DisplayName = "User Temp Folder (%TEMP%)",
            Path = tempPath,
            Kind = CleanerSubItemKind.DirectoryContents
        });

        string altTemp = Path.Combine(localAppData, "Temp");
        if (!string.Equals(altTemp, tempPath, StringComparison.OrdinalIgnoreCase))
        {
            cat.SubItems.Add(new CleanerSubItem
            {
                DisplayName = "LocalAppData Temp",
                Path = altTemp,
                Kind = CleanerSubItemKind.DirectoryContents
            });
        }

        return cat;
    }

    private static CleanerCategory BuildSystemTempCategory(string windowsDir)
    {
        var cat = new CleanerCategory
        {
            Id = "system_temp",
            Name = "System Temporary Files",
            Description = "Windows system temp directory (C:\\Windows\\Temp). Requires Administrator rights.",
            IconGlyph = "\uE770",
            AccentHex = "#5E5CE6",
            RequiresAdmin = true,
            DefaultSelected = false,
            IsSelected = false
        };

        cat.SubItems.Add(new CleanerSubItem
        {
            DisplayName = "Windows Temp",
            Path = Path.Combine(windowsDir, "Temp"),
            Kind = CleanerSubItemKind.DirectoryContents,
            RequiresAdmin = true
        });

        return cat;
    }

    private static CleanerCategory BuildWindowsUpdateCategory(string windowsDir, string programData)
    {
        var cat = new CleanerCategory
        {
            Id = "windows_update",
            Name = "Windows Update & Delivery Cache",
            Description = "Downloaded update packages & peer delivery optimization caches.",
            IconGlyph = "\uE895",
            AccentHex = "#BF5AF2",
            RequiresAdmin = true,
            DefaultSelected = false,
            IsSelected = false
        };

        cat.SubItems.Add(new CleanerSubItem
        {
            DisplayName = "SoftwareDistribution Downloads",
            Path = Path.Combine(windowsDir, "SoftwareDistribution", "Download"),
            Kind = CleanerSubItemKind.DirectoryContents,
            RequiresAdmin = true
        });

        cat.SubItems.Add(new CleanerSubItem
        {
            DisplayName = "Delivery Optimization Cache",
            Path = Path.Combine(programData, "Microsoft", "Windows", "DeliveryOptimization"),
            Kind = CleanerSubItemKind.DirectoryContents,
            RequiresAdmin = true
        });

        cat.SubItems.Add(new CleanerSubItem
        {
            DisplayName = "NetworkService Delivery Cache",
            Path = Path.Combine(windowsDir, "ServiceProfiles", "NetworkService", "AppData", "Local", "Microsoft", "Windows", "DeliveryOptimization", "Cache"),
            Kind = CleanerSubItemKind.DirectoryContents,
            RequiresAdmin = true
        });

        return cat;
    }

    private static CleanerCategory BuildRecycleBinCategory()
    {
        var cat = new CleanerCategory
        {
            Id = "recycle_bin",
            Name = "Recycle Bin",
            Description = "Deleted files across all fixed drives waiting to be emptied permanently.",
            IconGlyph = "\uE74D",
            AccentHex = "#FF9F0A",
            RequiresAdmin = false,
            DefaultSelected = true,
            IsSelected = true
        };

        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            cat.SubItems.Add(new CleanerSubItem
            {
                DisplayName = $"Recycle Bin ({drive.Name.TrimEnd('\\')})",
                Path = drive.Name,
                Kind = CleanerSubItemKind.RecycleBin
            });
        }

        return cat;
    }

    private static CleanerCategory BuildShaderAndThumbCategory(string localAppData)
    {
        var cat = new CleanerCategory
        {
            Id = "shader_thumb",
            Name = "DirectX Shader & Thumbnail Cache",
            Description = "Regenerable GPU shader caches and Windows Explorer thumbnail databases.",
            IconGlyph = "\uE7F4",
            AccentHex = "#30D158",
            RequiresAdmin = false,
            DefaultSelected = true,
            IsSelected = true
        };

        cat.SubItems.Add(new CleanerSubItem
        {
            DisplayName = "DirectX Shader Cache (D3DSCache)",
            Path = Path.Combine(localAppData, "D3DSCache"),
            Kind = CleanerSubItemKind.DirectoryContents
        });

        cat.SubItems.Add(new CleanerSubItem
        {
            DisplayName = "Microsoft DirectX Shader Cache",
            Path = Path.Combine(localAppData, "Microsoft", "DirectX Shader Cache"),
            Kind = CleanerSubItemKind.DirectoryContents
        });

        cat.SubItems.Add(new CleanerSubItem
        {
            DisplayName = "NVIDIA DXCache",
            Path = Path.Combine(localAppData, "NVIDIA", "DXCache"),
            Kind = CleanerSubItemKind.DirectoryContents
        });

        cat.SubItems.Add(new CleanerSubItem
        {
            DisplayName = "AMD DxCache",
            Path = Path.Combine(localAppData, "AMD", "DxCache"),
            Kind = CleanerSubItemKind.DirectoryContents
        });

        cat.SubItems.Add(new CleanerSubItem
        {
            DisplayName = "Windows Thumbnail & Icon Cache",
            Path = Path.Combine(localAppData, "Microsoft", "Windows", "Explorer"),
            Kind = CleanerSubItemKind.FilePattern,
            FilePatterns = ["thumbcache_*.db", "iconcache_*.db"]
        });

        return cat;
    }

    private static CleanerCategory BuildWerAndCrashDumpsCategory(string localAppData, string programData, string windowsDir)
    {
        var cat = new CleanerCategory
        {
            Id = "wer_dumps",
            Name = "Error Reports & Crash Dumps",
            Description = "Windows Error Reporting logs and application crash dump files.",
            IconGlyph = "\uE7BA",
            AccentHex = "#FF453A",
            RequiresAdmin = true,
            DefaultSelected = true,
            IsSelected = true
        };

        cat.SubItems.Add(new CleanerSubItem
        {
            DisplayName = "User Crash Dumps",
            Path = Path.Combine(localAppData, "CrashDumps"),
            Kind = CleanerSubItemKind.DirectoryContents
        });

        cat.SubItems.Add(new CleanerSubItem
        {
            DisplayName = "User WER Reports",
            Path = Path.Combine(localAppData, "Microsoft", "Windows", "WER"),
            Kind = CleanerSubItemKind.DirectoryContents
        });

        cat.SubItems.Add(new CleanerSubItem
        {
            DisplayName = "System WER Report Archive",
            Path = Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportArchive"),
            Kind = CleanerSubItemKind.DirectoryContents,
            RequiresAdmin = true
        });

        cat.SubItems.Add(new CleanerSubItem
        {
            DisplayName = "System WER Report Queue",
            Path = Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportQueue"),
            Kind = CleanerSubItemKind.DirectoryContents,
            RequiresAdmin = true
        });

        cat.SubItems.Add(new CleanerSubItem
        {
            DisplayName = "Kernel Minidumps",
            Path = Path.Combine(windowsDir, "Minidump"),
            Kind = CleanerSubItemKind.DirectoryContents,
            RequiresAdmin = true
        });

        return cat;
    }

    private static CleanerCategory BuildBrowserCachesCategory(string localAppData, string appData)
    {
        var cat = new CleanerCategory
        {
            Id = "browser_cache",
            Name = "Browser Caches (Safe Only)",
            Description = "Select browsers or individual profiles below. Cache folders ONLY — never touches cookies, logins, or history.",
            IconGlyph = "\uE774",
            AccentHex = "#64D2FF",
            RequiresAdmin = false,
            DefaultSelected = true,
            IsSelected = true,
            IsExpanded = true
        };

        // Chromium browsers (strictly cache folders only)
        TryAddChromiumBrowser(cat, "Google Chrome", "#4285F4", ["chrome"], Path.Combine(localAppData, "Google", "Chrome", "User Data"), alwaysShow: true);
        TryAddChromiumBrowser(cat, "Google Chrome Beta", "#34A853", ["chrome"], Path.Combine(localAppData, "Google", "Chrome Beta", "User Data"), alwaysShow: false);
        TryAddChromiumBrowser(cat, "Google Chrome Dev", "#FBBC05", ["chrome"], Path.Combine(localAppData, "Google", "Chrome Dev", "User Data"), alwaysShow: false);
        TryAddChromiumBrowser(cat, "Google Chrome Canary", "#EA4335", ["chrome"], Path.Combine(localAppData, "Google", "Chrome SxS", "User Data"), alwaysShow: false);
        TryAddChromiumBrowser(cat, "Microsoft Edge", "#0078D7", ["msedge"], Path.Combine(localAppData, "Microsoft", "Edge", "User Data"), alwaysShow: true);
        TryAddChromiumBrowser(cat, "Brave", "#FB542B", ["brave"], Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data"), alwaysShow: true);

        // Mozilla Firefox (discovered via profiles.ini + LocalAppData fallback; cache folders ONLY)
        TryAddFirefoxBrowser(cat, localAppData, appData);

        return cat;
    }

    private static void TryAddChromiumBrowser(
        CleanerCategory cat,
        string browserName,
        string accentHex,
        string[] processNames,
        string userDataDir,
        bool alwaysShow)
    {
        bool installed = Directory.Exists(userDataDir);
        if (!installed && !alwaysShow)
            return;

        if (!installed)
            return; // Show only detected browsers as selectable rows

        var profileDirs = new List<string>();
        try
        {
            string defaultDir = Path.Combine(userDataDir, "Default");
            if (Directory.Exists(defaultDir))
                profileDirs.Add(defaultDir);

            foreach (var dir in Directory.EnumerateDirectories(userDataDir, "Profile *").OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                profileDirs.Add(dir);

            string guestDir = Path.Combine(userDataDir, "Guest Profile");
            if (Directory.Exists(guestDir))
                profileDirs.Add(guestDir);
        }
        catch { }

        string[][] cacheSegments =
        [
            ["Cache"],
            ["Code Cache"],
            ["GPUCache"],
            ["Service Worker", "CacheStorage"]
        ];

        var group = new BrowserCacheGroup
        {
            BrowserName = browserName,
            IconGlyph = "\uE774",
            AccentHex = accentHex,
            ProcessNames = processNames,
            IsInstalled = true,
            IsRunning = IsAnyProcessRunning(processNames),
            IsSelected = true
        };

        foreach (var profileDir in profileDirs)
        {
            string profileName = Path.GetFileName(profileDir);
            var validPaths = new List<string>();
            foreach (var segs in cacheSegments)
            {
                string full = Path.Combine([profileDir, .. segs]);
                if (Directory.Exists(full))
                    validPaths.Add(full);
            }

            if (validPaths.Count == 0)
                continue;

            var sub = new CleanerSubItem
            {
                DisplayName = $"{browserName} • {profileName}",
                Path = validPaths[0],
                AdditionalPaths = validPaths.Count > 1 ? validPaths[1..].ToArray() : null,
                Kind = CleanerSubItemKind.DirectoryContents,
                IsBrowserCache = true,
                BrowserGroupName = browserName,
                BrowserProfileName = profileName,
                IsSelected = true
            };

            group.SubItems.Add(sub);
            cat.SubItems.Add(sub);
        }

        group.ProfileCount = Math.Max(profileDirs.Count, group.SubItems.Count);
        if (group.SubItems.Count > 0 || profileDirs.Count > 0)
        {
            cat.BrowserGroups.Add(group);
        }
    }

    private static void TryAddFirefoxBrowser(CleanerCategory cat, string localAppData, string appData)
    {
        var profileMap = new Dictionary<string, (string DisplayName, string LocalProfilePath)>(StringComparer.OrdinalIgnoreCase);

        // 1. Discover profiles from %APPDATA%\Mozilla\Firefox\profiles.ini
        string firefoxRoaming = Path.Combine(appData, "Mozilla", "Firefox");
        string profilesIni = Path.Combine(firefoxRoaming, "profiles.ini");
        string firefoxLocalProfiles = Path.Combine(localAppData, "Mozilla", "Firefox", "Profiles");

        if (File.Exists(profilesIni))
        {
            try
            {
                string? currentName = null;
                string? currentPath = null;
                bool isRelative = true;

                void FlushProfile()
                {
                    if (string.IsNullOrWhiteSpace(currentPath)) return;

                    string resolvedRoaming = isRelative
                        ? Path.GetFullPath(Path.Combine(firefoxRoaming, currentPath.Replace('/', Path.DirectorySeparatorChar)))
                        : currentPath.Replace('/', Path.DirectorySeparatorChar);

                    string folderName = Path.GetFileName(resolvedRoaming.TrimEnd(Path.DirectorySeparatorChar));
                    string candidateLocal = Path.Combine(firefoxLocalProfiles, folderName);
                    string label = string.IsNullOrWhiteSpace(currentName) ? folderName : currentName;

                    if (Directory.Exists(candidateLocal))
                        profileMap[candidateLocal] = (label, candidateLocal);
                    else if (Directory.Exists(resolvedRoaming))
                        profileMap[resolvedRoaming] = (label, resolvedRoaming);
                }

                foreach (var rawLine in File.ReadAllLines(profilesIni))
                {
                    string line = rawLine.Trim();
                    if (line.StartsWith('[') && line.EndsWith(']'))
                    {
                        FlushProfile();
                        currentName = null;
                        currentPath = null;
                        isRelative = true;
                        continue;
                    }

                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line[..eq].Trim();
                    string val = line[(eq + 1)..].Trim();

                    if (key.Equals("Name", StringComparison.OrdinalIgnoreCase))
                        currentName = val;
                    else if (key.Equals("Path", StringComparison.OrdinalIgnoreCase))
                        currentPath = val;
                    else if (key.Equals("IsRelative", StringComparison.OrdinalIgnoreCase))
                        isRelative = val != "0";
                }
                FlushProfile();
            }
            catch { }
        }

        // 2. Fallback: scan %LOCALAPPDATA%\Mozilla\Firefox\Profiles directly
        if (Directory.Exists(firefoxLocalProfiles))
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(firefoxLocalProfiles))
                {
                    if (!profileMap.ContainsKey(dir))
                        profileMap[dir] = (Path.GetFileName(dir), dir);
                }
            }
            catch { }
        }

        if (profileMap.Count == 0)
            return;

        string[] processNames = ["firefox"];
        var group = new BrowserCacheGroup
        {
            BrowserName = "Mozilla Firefox",
            IconGlyph = "\uE774",
            AccentHex = "#FF7139",
            ProcessNames = processNames,
            IsInstalled = true,
            IsRunning = IsAnyProcessRunning(processNames),
            IsSelected = true
        };

        // Strictly cache folders ONLY — never places.sqlite, cookies.sqlite, logins.json, key4.db
        string[] cacheDirs = ["cache2", "startupCache", "thumbnails"];
        foreach (var (_, (label, profileDir)) in profileMap.OrderBy(kv => kv.Value.DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            var validPaths = new List<string>();
            foreach (var subName in cacheDirs)
            {
                string target = Path.Combine(profileDir, subName);
                if (Directory.Exists(target))
                    validPaths.Add(target);
            }

            if (validPaths.Count == 0)
                continue;

            var sub = new CleanerSubItem
            {
                DisplayName = $"Mozilla Firefox • {label}",
                Path = validPaths[0],
                AdditionalPaths = validPaths.Count > 1 ? validPaths[1..].ToArray() : null,
                Kind = CleanerSubItemKind.DirectoryContents,
                IsBrowserCache = true,
                BrowserGroupName = "Mozilla Firefox",
                BrowserProfileName = label,
                IsSelected = true
            };

            group.SubItems.Add(sub);
            cat.SubItems.Add(sub);
        }

        group.ProfileCount = Math.Max(profileMap.Count, group.SubItems.Count);
        cat.BrowserGroups.Add(group);
    }

    private static bool IsAnyProcessRunning(string[] processNames)
    {
        foreach (var name in processNames)
        {
            try
            {
                var procs = Process.GetProcessesByName(name);
                bool any = procs.Length > 0;
                foreach (var p in procs) p.Dispose();
                if (any) return true;
            }
            catch { }
        }
        return false;
    }

    private static CleanerCategory BuildDownloadsCategory(string downloadsPath)
    {
        var cat = new CleanerCategory
        {
            Id = "downloads_installers",
            Name = "Old Installers in Downloads",
            Description = "Flags .exe and .msi installer files older than 30 days. Unchecked by default for safety.",
            IconGlyph = "\uE896",
            AccentHex = "#FF375F",
            RequiresAdmin = false,
            DefaultSelected = false,
            IsSelected = false
        };

        cat.SubItems.Add(new CleanerSubItem
        {
            DisplayName = "Installers > 30 days (.exe, .msi)",
            Path = downloadsPath,
            Kind = CleanerSubItemKind.OldInstallers,
            FilePatterns = ["*.exe", "*.msi"],
            MinAgeDays = 30
        });

        return cat;
    }

    public async Task ScanAsync(
        IReadOnlyList<CleanerCategory> categories,
        IProgress<ScanProgressInfo>? progress,
        Action<CleanerCategory>? onCategoryCompleted,
        CancellationToken cancellationToken)
    {
        int total = categories.Count;
        int completed = 0;
        long totalBytes = 0;
        int totalItems = 0;
        object syncLock = new();

        await Parallel.ForEachAsync(
            categories,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 6),
                CancellationToken = cancellationToken
            },
            async (category, ct) =>
            {
                await Task.Yield();
                ct.ThrowIfCancellationRequested();

                // Refresh live browser running state on each scan
                foreach (var group in category.BrowserGroups)
                {
                    group.IsRunning = IsAnyProcessRunning(group.ProcessNames);
                }

                foreach (var sub in category.SubItems)
                {
                    ct.ThrowIfCancellationRequested();
                    ScanSubItem(sub, ct);
                }

                long catBytes = 0;
                int catItems = 0;
                foreach (var sub in category.SubItems)
                {
                    catBytes += sub.SizeBytes;
                    catItems += sub.ItemCount;
                }

                int doneNow;
                long bytesNow;
                int itemsNow;
                lock (syncLock)
                {
                    completed++;
                    totalBytes += catBytes;
                    totalItems += catItems;
                    doneNow = completed;
                    bytesNow = totalBytes;
                    itemsNow = totalItems;
                }

                onCategoryCompleted?.Invoke(category);

                progress?.Report(new ScanProgressInfo
                {
                    CurrentCategory = category.Name,
                    CompletedCategories = doneNow,
                    TotalCategories = total,
                    TotalBytesFound = bytesNow,
                    TotalItemsFound = itemsNow
                });
            }).ConfigureAwait(false);
    }

    private static void ScanSubItem(CleanerSubItem sub, CancellationToken ct)
    {
        sub.MatchedFiles.Clear();
        sub.DiscoveredFiles = [];
        sub.HasCustomFileSelection = false;

        switch (sub.Kind)
        {
            case CleanerSubItemKind.RecycleBin:
                var (rbBytes, rbCount) = QueryRecycleBin(sub.Path);
                sub.SizeBytes = rbBytes;
                sub.TotalSizeBytes = rbBytes;
                sub.ItemCount = rbCount;
                sub.TotalItemCount = rbCount;
                sub.StatusNote = rbCount > 0 ? $"{rbCount:N0} deleted items" : "Empty";
                break;

            case CleanerSubItemKind.FilePattern:
                ScanFilePatterns(sub, ct);
                break;

            case CleanerSubItemKind.OldInstallers:
                ScanOldInstallers(sub, ct);
                break;

            case CleanerSubItemKind.DirectoryContents:
            default:
                ScanDirectoryTargets(sub, ct);
                break;
        }
    }

    private static (long Bytes, int Count) QueryRecycleBin(string driveRoot)
    {
        try
        {
            var info = new NativeMethods.SHQUERYRBINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.SHQUERYRBINFO>()
            };

            int hr = NativeMethods.SHQueryRecycleBin(driveRoot, ref info);
            if (hr == 0)
            {
                return (Math.Max(0, info.i64Size), (int)Math.Clamp(info.i64NumItems, 0, int.MaxValue));
            }
        }
        catch { }
        return (0, 0);
    }

    private static void ScanFilePatterns(CleanerSubItem sub, CancellationToken ct)
    {
        if (!Directory.Exists(sub.Path) || sub.FilePatterns == null || sub.FilePatterns.Length == 0)
        {
            sub.SizeBytes = 0;
            sub.TotalSizeBytes = 0;
            sub.ItemCount = 0;
            sub.TotalItemCount = 0;
            sub.StatusNote = "Not found";
            return;
        }

        long bytes = 0;
        var entries = new List<ScannedFileEntry>();

        foreach (var pattern in sub.FilePatterns)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                foreach (var file in Directory.EnumerateFiles(sub.Path, pattern, SearchOption.TopDirectoryOnly))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var fi = new FileInfo(file);
                        bytes += fi.Length;
                        sub.MatchedFiles.Add(file);
                        entries.Add(new ScannedFileEntry
                        {
                            FullPath = file,
                            FileName = fi.Name,
                            RelativePath = fi.Name,
                            SizeBytes = fi.Length,
                            LastModifiedUtc = fi.LastWriteTimeUtc,
                            IsSelected = true
                        });
                    }
                    catch (UnauthorizedAccessException) { }
                    catch (IOException) { }
                }
            }
            catch (UnauthorizedAccessException)
            {
                sub.StatusNote = "Access denied (Admin needed)";
            }
            catch (IOException) { }
        }

        sub.DiscoveredFiles = entries;
        sub.SizeBytes = bytes;
        sub.TotalSizeBytes = bytes;
        sub.ItemCount = entries.Count;
        sub.TotalItemCount = entries.Count;
        if (string.IsNullOrEmpty(sub.StatusNote))
            sub.StatusNote = entries.Count > 0 ? $"{entries.Count:N0} cache files" : "Clean";
    }

    private static void ScanOldInstallers(CleanerSubItem sub, CancellationToken ct)
    {
        if (!Directory.Exists(sub.Path) || sub.FilePatterns == null)
        {
            sub.SizeBytes = 0;
            sub.TotalSizeBytes = 0;
            sub.ItemCount = 0;
            sub.TotalItemCount = 0;
            sub.StatusNote = "Not found";
            return;
        }

        int minAge = sub.MinAgeDays ?? 30;
        DateTime cutoffUtc = DateTime.UtcNow.AddDays(-minAge);
        long bytes = 0;
        var entries = new List<ScannedFileEntry>();

        foreach (var pattern in sub.FilePatterns)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                foreach (var file in Directory.EnumerateFiles(sub.Path, pattern, SearchOption.TopDirectoryOnly))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var fi = new FileInfo(file);
                        if (fi.LastWriteTimeUtc < cutoffUtc)
                        {
                            bytes += fi.Length;
                            sub.MatchedFiles.Add(file);
                            entries.Add(new ScannedFileEntry
                            {
                                FullPath = file,
                                FileName = fi.Name,
                                RelativePath = fi.Name,
                                SizeBytes = fi.Length,
                                LastModifiedUtc = fi.LastWriteTimeUtc,
                                IsSelected = true
                            });
                        }
                    }
                    catch (UnauthorizedAccessException) { }
                    catch (IOException) { }
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }

        sub.DiscoveredFiles = entries;
        sub.SizeBytes = bytes;
        sub.TotalSizeBytes = bytes;
        sub.ItemCount = entries.Count;
        sub.TotalItemCount = entries.Count;
        sub.StatusNote = entries.Count > 0 ? $"{entries.Count:N0} old installer(s) > {minAge}d" : $"No installers older than {minAge}d";
    }

    private static void ScanDirectoryTargets(CleanerSubItem sub, CancellationToken ct)
    {
        long bytes = 0;
        bool hitAccessDenied = false;
        bool anyDirExists = false;
        var entries = new List<ScannedFileEntry>();

        foreach (var rootDir in sub.GetAllTargetPaths())
        {
            if (!Directory.Exists(rootDir))
                continue;

            anyDirExists = true;
            string rootNorm = rootDir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string rootLabel = Path.GetFileName(rootDir.TrimEnd(Path.DirectorySeparatorChar));

            // Iterative stack traversal avoids deep recursion crashes and skips reparse points safely
            var stack = new Stack<string>();
            stack.Push(rootDir);

            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                string current = stack.Pop();

                try
                {
                    foreach (var file in Directory.EnumerateFiles(current))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (sub.IsBrowserCache && SafetyGuard.IsProtectedBrowserDataFile(file))
                            continue;

                        try
                        {
                            var fi = new FileInfo(file);
                            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0)
                                continue;

                            long len = fi.Length;
                            bytes += len;

                            string rel = file.StartsWith(rootNorm, StringComparison.OrdinalIgnoreCase)
                                ? file[rootNorm.Length..]
                                : fi.Name;
                            if (sub.AdditionalPaths is { Length: > 0 } && !string.IsNullOrEmpty(rootLabel))
                                rel = Path.Combine(rootLabel, rel);

                            entries.Add(new ScannedFileEntry
                            {
                                FullPath = file,
                                FileName = fi.Name,
                                RelativePath = rel,
                                SizeBytes = len,
                                LastModifiedUtc = fi.LastWriteTimeUtc,
                                IsSelected = true
                            });
                        }
                        catch (UnauthorizedAccessException)
                        {
                            hitAccessDenied = true;
                        }
                        catch (IOException) { }
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    hitAccessDenied = true;
                }
                catch (DirectoryNotFoundException) { }
                catch (IOException) { }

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
                        }
                        catch (UnauthorizedAccessException)
                        {
                            hitAccessDenied = true;
                        }
                        catch (IOException) { }
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    hitAccessDenied = true;
                }
                catch (DirectoryNotFoundException) { }
                catch (IOException) { }
            }
        }

        sub.DiscoveredFiles = entries;
        sub.SizeBytes = bytes;
        sub.TotalSizeBytes = bytes;
        sub.ItemCount = entries.Count;
        sub.TotalItemCount = entries.Count;

        if (!anyDirExists)
        {
            sub.StatusNote = "Not found";
            return;
        }

        sub.StatusNote = hitAccessDenied && entries.Count == 0
            ? "Requires Admin to read"
            : hitAccessDenied
                ? "Partial (Admin for locked items)"
                : entries.Count > 0 ? "Ready" : "Clean";
    }
}
