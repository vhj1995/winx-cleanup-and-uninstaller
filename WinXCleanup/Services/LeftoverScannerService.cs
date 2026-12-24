using System.Text.RegularExpressions;
using Microsoft.Win32;
using WinXCleanup.Helpers;
using WinXCleanup.Models;

namespace WinXCleanup.Services;

public sealed class LeftoverScanResult
{
    public List<LeftoverItem> RegistryItems { get; init; } = [];
    public List<LeftoverItem> FileItems { get; init; } = [];
}

public interface ILeftoverScannerService
{
    Task<LeftoverScanResult> ScanLeftoversAsync(
        InstalledApp targetApp,
        IReadOnlyList<InstalledApp> remainingInstalledApps,
        LeftoverScanDepth depth,
        CancellationToken cancellationToken);
}

public sealed class LeftoverScannerService : ILeftoverScannerService
{
    public Task<LeftoverScanResult> ScanLeftoversAsync(
        InstalledApp targetApp,
        IReadOnlyList<InstalledApp> remainingInstalledApps,
        LeftoverScanDepth depth,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            var fileItems = new List<LeftoverItem>();
            var regItems = new List<LeftoverItem>();
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var (appTokens, publisherTokens, cleanAppName, cleanPublisher) = BuildMatchTokens(targetApp, depth);

            // Build set of folders/publishers belonging to OTHER currently installed apps so we never flag shared vendor folders!
            var activeAppNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var activePublishers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var activeInstallPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var other in remainingInstalledApps)
            {
                if (string.Equals(other.RegistryKeyPath, targetApp.RegistryKeyPath, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.IsNullOrWhiteSpace(other.DisplayName))
                    activeAppNames.Add(other.DisplayName.Trim());
                if (!string.IsNullOrWhiteSpace(other.Publisher) && !other.Publisher.Equals("Unknown Publisher", StringComparison.OrdinalIgnoreCase))
                    activePublishers.Add(NormalizeToken(other.Publisher));
                if (!string.IsNullOrWhiteSpace(other.InstallLocation))
                {
                    try { activeInstallPaths.Add(SafetyGuard.NormalizePath(other.InstallLocation)); } catch { }
                }
            }

            // 1. Original InstallLocation (highest confidence)
            if (!string.IsNullOrWhiteSpace(targetApp.InstallLocation) && Directory.Exists(targetApp.InstallLocation))
            {
                try
                {
                    string norm = SafetyGuard.NormalizePath(targetApp.InstallLocation);
                    if (SafetyGuard.IsSafeLeftoverPath(norm) &&
                        !IsSharedWithActiveApp(norm, activeInstallPaths) &&
                        seenPaths.Add(norm))
                    {
                        var (size, count) = MeasurePath(norm, cancellationToken);
                        fileItems.Add(new LeftoverItem
                        {
                            PathOrKey = norm,
                            DisplayValue = norm,
                            ItemType = LeftoverItemType.Folder,
                            Confidence = LeftoverConfidence.High,
                            SizeBytes = size,
                            ItemCount = count,
                            RequiresAdmin = SafetyGuard.RequiresAdminForPath(norm),
                            Detail = "Original installation folder"
                        });
                    }
                }
                catch { }
            }

            // 2. Scan AppData, LocalAppData, ProgramData, Program Files roots
            var searchRoots = new (string Path, string Label, bool IsProgramFiles)[]
            {
                (Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AppData (Roaming)", false),
                (Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppData (Local)", false),
                (Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ProgramData", false),
                (Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Program Files", true),
                (Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Program Files (x86)", true),
            };

            foreach (var (root, label, isProgramFiles) in searchRoots)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                    continue;

                ScanFolderRoot(
                    root, label, isProgramFiles,
                    appTokens, publisherTokens, cleanAppName, cleanPublisher,
                    activeAppNames, activePublishers, activeInstallPaths,
                    depth, seenPaths, fileItems, cancellationToken);
            }

            // 3. Orphaned Desktop & Start Menu shortcuts (.lnk)
            var shortcutRoots = new (string Path, string Label)[]
            {
                (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "User Desktop"),
                (Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Public Desktop"),
                (Environment.GetFolderPath(Environment.SpecialFolder.Programs), "User Start Menu"),
                (Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "All Users Start Menu"),
            };

            foreach (var (root, label) in shortcutRoots)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                    continue;

                ScanShortcuts(root, label, appTokens, cleanAppName, targetApp.InstallLocation, seenPaths, fileItems, cancellationToken);
            }

            // 4. Registry Leftovers: HKCU\Software, HKLM\Software, HKLM\Software\WOW6432Node
            var regTargets = new (RegistryHive Hive, RegistryView View, string SubPath, string DisplayPrefix)[]
            {
                (RegistryHive.CurrentUser, RegistryView.Registry64, "Software", @"HKCU\Software"),
                (RegistryHive.LocalMachine, RegistryView.Registry64, "SOFTWARE", @"HKLM\SOFTWARE"),
                (RegistryHive.LocalMachine, RegistryView.Registry32, "SOFTWARE", @"HKLM\SOFTWARE\WOW6432Node"),
            };

            foreach (var (hive, view, subPath, prefix) in regTargets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ScanRegistryRoot(
                    hive, view, subPath, prefix,
                    appTokens, publisherTokens, cleanAppName, cleanPublisher,
                    activePublishers, depth, seenKeys, regItems, cancellationToken);
            }

            // Also include the app's own stale Uninstall key if it still remains after uninstall
            TryAddStaleUninstallKey(targetApp, seenKeys, regItems);

            // Order High confidence first, then by size / path
            fileItems = fileItems
                .OrderBy(i => i.Confidence)
                .ThenByDescending(i => i.SizeBytes)
                .ThenBy(i => i.PathOrKey, StringComparer.OrdinalIgnoreCase)
                .ToList();

            regItems = regItems
                .OrderBy(i => i.Confidence)
                .ThenBy(i => i.PathOrKey, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new LeftoverScanResult
            {
                RegistryItems = regItems,
                FileItems = fileItems
            };
        }, cancellationToken);
    }

    private static void ScanFolderRoot(
        string root,
        string label,
        bool isProgramFiles,
        HashSet<string> appTokens,
        HashSet<string> publisherTokens,
        string cleanAppName,
        string cleanPublisher,
        HashSet<string> activeAppNames,
        HashSet<string> activePublishers,
        HashSet<string> activeInstallPaths,
        LeftoverScanDepth depth,
        HashSet<string> seenPaths,
        List<LeftoverItem> results,
        CancellationToken ct)
    {
        IEnumerable<string> dirs;
        try { dirs = Directory.EnumerateDirectories(root); }
        catch { return; }

        foreach (var dir in dirs)
        {
            ct.ThrowIfCancellationRequested();
            string name = Path.GetFileName(dir);
            if (string.IsNullOrWhiteSpace(name) || SafetyGuard.IsGenericName(name))
                continue;

            string norm;
            try { norm = SafetyGuard.NormalizePath(dir); }
            catch { continue; }

            if (!SafetyGuard.IsSafeLeftoverPath(norm))
                continue;

            // Check direct match on app name
            var confidence = EvaluateNameMatch(name, appTokens, cleanAppName, depth);
            if (confidence != null)
            {
                if (!IsSharedWithActiveApp(norm, activeInstallPaths) && seenPaths.Add(norm))
                {
                    var (size, count) = MeasurePath(norm, ct);
                    results.Add(new LeftoverItem
                    {
                        PathOrKey = norm,
                        DisplayValue = norm,
                        ItemType = LeftoverItemType.Folder,
                        Confidence = confidence.Value,
                        SizeBytes = size,
                        ItemCount = count,
                        RequiresAdmin = isProgramFiles || SafetyGuard.RequiresAdminForPath(norm),
                        Detail = $"Matched app name in {label}"
                    });
                }
                continue;
            }

            // Check vendor/publisher parent folder ONLY for nested app subfolder (never delete shared vendor folder!)
            if (!string.IsNullOrEmpty(cleanPublisher) && !SafetyGuard.IsGenericName(cleanPublisher))
            {
                string normDirName = NormalizeToken(name);
                bool matchesPublisher = normDirName.Equals(cleanPublisher, StringComparison.OrdinalIgnoreCase) ||
                                        publisherTokens.Contains(normDirName);

                if (matchesPublisher)
                {
                    try
                    {
                        var children = Directory.EnumerateDirectories(dir).ToList();
                        bool hasOtherAppChild = false;
                        var matchedChildren = new List<(string Path, LeftoverConfidence Conf)>();

                        foreach (var child in children)
                        {
                            string childName = Path.GetFileName(child);
                            var childConf = EvaluateNameMatch(childName, appTokens, cleanAppName, depth);
                            if (childConf != null)
                            {
                                matchedChildren.Add((child, childConf.Value));
                            }
                            else
                            {
                                hasOtherAppChild = true;
                            }
                        }

                        // Always add specific matching child folders
                        foreach (var (childPath, childConf) in matchedChildren)
                        {
                            string cNorm = SafetyGuard.NormalizePath(childPath);
                            if (SafetyGuard.IsSafeLeftoverPath(cNorm) &&
                                !IsSharedWithActiveApp(cNorm, activeInstallPaths) &&
                                seenPaths.Add(cNorm))
                            {
                                var (size, count) = MeasurePath(cNorm, ct);
                                results.Add(new LeftoverItem
                                {
                                    PathOrKey = cNorm,
                                    DisplayValue = cNorm,
                                    ItemType = LeftoverItemType.Folder,
                                    Confidence = childConf,
                                    SizeBytes = size,
                                    ItemCount = count,
                                    RequiresAdmin = isProgramFiles || SafetyGuard.RequiresAdminForPath(cNorm),
                                    Detail = $"Vendor subfolder in {label}"
                                });
                            }
                        }

                        // Only consider the vendor folder itself if NO other apps use it and it has no other child dirs
                        if (depth == LeftoverScanDepth.Moderate &&
                            matchedChildren.Count == 0 &&
                            !hasOtherAppChild &&
                            !activePublishers.Contains(normDirName) &&
                            !IsSharedWithActiveApp(norm, activeInstallPaths) &&
                            seenPaths.Add(norm))
                        {
                            var (size, count) = MeasurePath(norm, ct);
                            results.Add(new LeftoverItem
                            {
                                PathOrKey = norm,
                                DisplayValue = norm,
                                ItemType = LeftoverItemType.Folder,
                                Confidence = LeftoverConfidence.Medium,
                                SizeBytes = size,
                                ItemCount = count,
                                RequiresAdmin = isProgramFiles || SafetyGuard.RequiresAdminForPath(norm),
                                Detail = $"Publisher folder in {label} (no other installed apps)"
                            });
                        }
                    }
                    catch { }
                }
            }
        }
    }

    private static void ScanShortcuts(
        string root,
        string label,
        HashSet<string> appTokens,
        string cleanAppName,
        string installLocation,
        HashSet<string> seenPaths,
        List<LeftoverItem> results,
        CancellationToken ct)
    {
        try
        {
            foreach (var lnk in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                string fileName = Path.GetFileNameWithoutExtension(lnk);
                if (SafetyGuard.IsGenericName(fileName)) continue;

                var conf = EvaluateNameMatch(fileName, appTokens, cleanAppName, LeftoverScanDepth.Safe);
                if (conf != null && SafetyGuard.IsSafeLeftoverPath(lnk) && seenPaths.Add(lnk))
                {
                    long len = 0;
                    try { len = new FileInfo(lnk).Length; } catch { }
                    results.Add(new LeftoverItem
                    {
                        PathOrKey = lnk,
                        DisplayValue = lnk,
                        ItemType = LeftoverItemType.Shortcut,
                        Confidence = conf.Value,
                        SizeBytes = len,
                        ItemCount = 1,
                        RequiresAdmin = SafetyGuard.RequiresAdminForPath(lnk),
                        Detail = $"Orphaned shortcut in {label}"
                    });
                }
            }
        }
        catch { }

        // Empty Start Menu folders matching app name
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                ct.ThrowIfCancellationRequested();
                string dirName = Path.GetFileName(dir);
                var conf = EvaluateNameMatch(dirName, appTokens, cleanAppName, LeftoverScanDepth.Safe);
                if (conf != null && SafetyGuard.IsSafeLeftoverPath(dir) && seenPaths.Add(dir))
                {
                    var (size, count) = MeasurePath(dir, ct);
                    results.Add(new LeftoverItem
                    {
                        PathOrKey = dir,
                        DisplayValue = dir,
                        ItemType = LeftoverItemType.Folder,
                        Confidence = conf.Value,
                        SizeBytes = size,
                        ItemCount = count,
                        RequiresAdmin = SafetyGuard.RequiresAdminForPath(dir),
                        Detail = $"Start Menu folder in {label}"
                    });
                }
            }
        }
        catch { }
    }

    private static void ScanRegistryRoot(
        RegistryHive hive,
        RegistryView view,
        string subPath,
        string displayPrefix,
        HashSet<string> appTokens,
        HashSet<string> publisherTokens,
        string cleanAppName,
        string cleanPublisher,
        HashSet<string> activePublishers,
        LeftoverScanDepth depth,
        HashSet<string> seenKeys,
        List<LeftoverItem> results,
        CancellationToken ct)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var root = baseKey.OpenSubKey(subPath, false);
            if (root == null) return;

            bool requiresAdmin = hive == RegistryHive.LocalMachine;

            foreach (string name in root.GetSubKeyNames())
            {
                ct.ThrowIfCancellationRequested();
                if (SafetyGuard.IsGenericName(name)) continue;

                string fullDisplay = $@"{displayPrefix}\{name}";
                string normalizedFull = SafetyGuard.NormalizeRegistryKey(fullDisplay);
                if (!SafetyGuard.IsSafeLeftoverRegistryKey(normalizedFull))
                    continue;

                var conf = EvaluateNameMatch(name, appTokens, cleanAppName, depth);
                if (conf != null)
                {
                    if (seenKeys.Add(normalizedFull))
                    {
                        results.Add(new LeftoverItem
                        {
                            PathOrKey = normalizedFull,
                            DisplayValue = fullDisplay,
                            ItemType = LeftoverItemType.RegistryKey,
                            Confidence = conf.Value,
                            SizeBytes = 0,
                            ItemCount = 1,
                            RequiresAdmin = requiresAdmin,
                            Detail = "Matched application name"
                        });
                    }
                    continue;
                }

                // Check publisher key -> inspect children ONLY (never wipe shared publisher key!)
                if (!string.IsNullOrEmpty(cleanPublisher) && !SafetyGuard.IsGenericName(cleanPublisher))
                {
                    string normKeyName = NormalizeToken(name);
                    if (normKeyName.Equals(cleanPublisher, StringComparison.OrdinalIgnoreCase) ||
                        publisherTokens.Contains(normKeyName))
                    {
                        try
                        {
                            using var pubKey = root.OpenSubKey(name, false);
                            if (pubKey == null) continue;

                            var children = pubKey.GetSubKeyNames();
                            int matchedCount = 0;

                            foreach (var child in children)
                            {
                                var childConf = EvaluateNameMatch(child, appTokens, cleanAppName, depth);
                                if (childConf != null)
                                {
                                    matchedCount++;
                                    string childFull = $@"{displayPrefix}\{name}\{child}";
                                    string normChild = SafetyGuard.NormalizeRegistryKey(childFull);
                                    if (SafetyGuard.IsSafeLeftoverRegistryKey(normChild) && seenKeys.Add(normChild))
                                    {
                                        results.Add(new LeftoverItem
                                        {
                                            PathOrKey = normChild,
                                            DisplayValue = childFull,
                                            ItemType = LeftoverItemType.RegistryKey,
                                            Confidence = childConf.Value,
                                            SizeBytes = 0,
                                            ItemCount = 1,
                                            RequiresAdmin = requiresAdmin,
                                            Detail = "Publisher subkey for app"
                                        });
                                    }
                                }
                            }

                            if (depth == LeftoverScanDepth.Moderate &&
                                children.Length == 0 &&
                                !activePublishers.Contains(normKeyName) &&
                                seenKeys.Add(normalizedFull))
                            {
                                results.Add(new LeftoverItem
                                {
                                    PathOrKey = normalizedFull,
                                    DisplayValue = fullDisplay,
                                    ItemType = LeftoverItemType.RegistryKey,
                                    Confidence = LeftoverConfidence.Medium,
                                    SizeBytes = 0,
                                    ItemCount = 1,
                                    RequiresAdmin = requiresAdmin,
                                    Detail = "Empty publisher key (no other apps)"
                                });
                            }
                        }
                        catch { }
                    }
                }
            }
        }
        catch { }
    }

    private static void TryAddStaleUninstallKey(InstalledApp app, HashSet<string> seenKeys, List<LeftoverItem> results)
    {
        if (string.IsNullOrWhiteSpace(app.RegistryKeyPath)) return;
        try
        {
            string norm = SafetyGuard.NormalizeRegistryKey(app.RegistryKeyPath);
            // Uninstall keys live under Microsoft\Windows\CurrentVersion\Uninstall — skip normal blocklist check?
            // NO! Strictly respect SafetyGuard blocklist: never touch HKLM\SOFTWARE\Microsoft!
            if (!SafetyGuard.IsSafeLeftoverRegistryKey(norm))
                return;

            if (seenKeys.Add(norm))
            {
                results.Add(new LeftoverItem
                {
                    PathOrKey = norm,
                    DisplayValue = app.RegistryKeyPath,
                    ItemType = LeftoverItemType.RegistryKey,
                    Confidence = LeftoverConfidence.High,
                    RequiresAdmin = app.Hive == RegistryHive.LocalMachine,
                    Detail = "Remaining uninstall entry"
                });
            }
        }
        catch { }
    }

    private static (HashSet<string> AppTokens, HashSet<string> PubTokens, string CleanApp, string CleanPub)
        BuildMatchTokens(InstalledApp app, LeftoverScanDepth depth)
    {
        string rawName = StripVersionAndArch(app.DisplayName);
        string cleanApp = NormalizeToken(rawName);
        string cleanPub = NormalizeToken(app.Publisher.Equals("Unknown Publisher", StringComparison.OrdinalIgnoreCase) ? "" : app.Publisher);

        var appTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(cleanApp) && !SafetyGuard.IsGenericName(cleanApp))
            appTokens.Add(cleanApp);

        // Also add compact version without spaces (e.g. "7-Zip" -> "7zip", "Notepad++" -> "notepad++")
        string rawNoSpace = rawName.Replace(" ", "").Trim();
        if (rawNoSpace.Length >= 4 && !SafetyGuard.IsGenericName(rawNoSpace))
            appTokens.Add(rawNoSpace);

        if (depth == LeftoverScanDepth.Moderate)
        {
            foreach (var part in rawName.Split([' ', '-', '_', '.', '(', ')'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (part.Length >= 5 && !SafetyGuard.IsGenericName(part))
                    appTokens.Add(part);
            }
        }

        var pubTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(cleanPub) && !SafetyGuard.IsGenericName(cleanPub))
            pubTokens.Add(cleanPub);

        return (appTokens, pubTokens, cleanApp, cleanPub);
    }

    private static LeftoverConfidence? EvaluateNameMatch(
        string candidateName,
        HashSet<string> appTokens,
        string cleanAppName,
        LeftoverScanDepth depth)
    {
        string normCandidate = NormalizeToken(candidateName);
        if (string.IsNullOrWhiteSpace(normCandidate) || normCandidate.Length < 3)
            return null;

        // Exact normalized match => High confidence
        if (!string.IsNullOrEmpty(cleanAppName) &&
            (normCandidate.Equals(cleanAppName, StringComparison.OrdinalIgnoreCase) ||
             candidateName.Equals(cleanAppName, StringComparison.OrdinalIgnoreCase)))
        {
            return LeftoverConfidence.High;
        }

        foreach (var token in appTokens)
        {
            string normToken = NormalizeToken(token);
            if (normToken.Length < 3 || SafetyGuard.IsGenericName(normToken))
                continue;

            if (normCandidate.Equals(normToken, StringComparison.OrdinalIgnoreCase))
                return LeftoverConfidence.High;

            if (depth == LeftoverScanDepth.Moderate && normToken.Length >= 5 &&
                normCandidate.Contains(normToken, StringComparison.OrdinalIgnoreCase))
            {
                return LeftoverConfidence.Medium;
            }

            if (normToken.Length >= 6 &&
                normCandidate.StartsWith(normToken, StringComparison.OrdinalIgnoreCase))
            {
                return LeftoverConfidence.Medium;
            }
        }

        return null;
    }

    private static bool IsSharedWithActiveApp(string path, HashSet<string> activeInstallPaths)
    {
        string withSep = path + Path.DirectorySeparatorChar;
        foreach (var active in activeInstallPaths)
        {
            if (active.Equals(path, StringComparison.OrdinalIgnoreCase) ||
                active.StartsWith(withSep, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(active + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string StripVersionAndArch(string name)
    {
        string s = Regex.Replace(name, @"\s*\((64-?bit|32-?bit|x64|x86)\)\s*", " ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s+\d+(\.\d+)+.*$", "");
        s = Regex.Replace(s, @"\s+(x64|x86|64-?bit|32-?bit)$", "", RegexOptions.IgnoreCase);
        return s.Trim();
    }

    private static string NormalizeToken(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        return new string(s.Where(c => char.IsLetterOrDigit(c) || c == '+').ToArray()).ToLowerInvariant();
    }

    private static (long Bytes, int Count) MeasurePath(string path, CancellationToken ct)
    {
        long bytes = 0;
        int count = 0;

        if (File.Exists(path))
        {
            try { return (new FileInfo(path).Length, 1); }
            catch { return (0, 1); }
        }

        if (!Directory.Exists(path)) return (0, 0);

        var stack = new Stack<string>();
        stack.Push(path);
        int safetyCap = 0;

        while (stack.Count > 0 && safetyCap < 10_000)
        {
            ct.ThrowIfCancellationRequested();
            string cur = stack.Pop();
            try
            {
                foreach (var f in Directory.EnumerateFiles(cur))
                {
                    safetyCap++;
                    try
                    {
                        bytes += new FileInfo(f).Length;
                        count++;
                    }
                    catch { }
                    if (safetyCap >= 10_000) break;
                }
            }
            catch { }

            try
            {
                foreach (var d in Directory.EnumerateDirectories(cur))
                {
                    try
                    {
                        var di = new DirectoryInfo(d);
                        if ((di.Attributes & FileAttributes.ReparsePoint) == 0)
                            stack.Push(d);
                    }
                    catch { }
                }
            }
            catch { }
        }

        return (bytes, count);
    }
}
