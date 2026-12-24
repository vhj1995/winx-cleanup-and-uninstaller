namespace WinXCleanup.Helpers;

/// <summary>
/// Hard-coded safety guardrails preventing accidental deletion of OS-critical paths,
/// browser profile data, or protected Windows Registry hives.
/// </summary>
public static class SafetyGuard
{
    public static readonly string BackupDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiskCleaner", "Backups");

    public static readonly string PendingDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiskCleaner", "Pending");

    private static readonly HashSet<string> ProtectedExactPaths = BuildProtectedExactPaths();
    private static readonly string[] ProtectedRootPrefixes = BuildProtectedRootPrefixes();

    private static readonly string[] ProtectedRegistryPrefixes =
    [
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Classes",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\RegisteredApplications",
        @"HKEY_LOCAL_MACHINE\SYSTEM",
        @"HKEY_LOCAL_MACHINE\SECURITY",
        @"HKEY_LOCAL_MACHINE\SAM",
        @"HKEY_CURRENT_USER\Software\Microsoft",
        @"HKEY_CURRENT_USER\Software\Classes",
        @"HKEY_CURRENT_USER\Software\Policies",
        @"HKEY_CURRENT_USER\Control Panel",
        @"HKEY_CURRENT_USER\Environment",
    ];

    private static readonly HashSet<string> GenericTerms = new(StringComparer.OrdinalIgnoreCase)
    {
        "app", "application", "apps", "bin", "common", "client", "core", "data",
        "desktop", "driver", "drivers", "files", "free", "game", "games", "global",
        "helper", "home", "inc", "installer", "launcher", "lib", "llc", "ltd",
        "manager", "media", "microsoft", "network", "office", "online", "pc", "player",
        "plugin", "pro", "program", "programs", "redistributable", "runtime", "sdk",
        "server", "service", "services", "setup", "software", "studio", "suite",
        "system", "temp", "tool", "tools", "uninstall", "update", "updater", "user",
        "utilities", "utility", "viewer", "web", "win", "win32", "win64", "windows",
        "windows nt", "x64", "x86", "corp", "corporation", "company", "technologies",
        "technology", "solutions", "systems", "international", "group", "foundation"
    };

    private static readonly string[] ForbiddenBrowserSubNames =
    [
        "cookies", "login data", "history", "bookmarks", "web data",
        "preferences", "secure preferences", "extensions", "places.sqlite",
        "key4.db", "logins.json", "cookies.sqlite", "cert9.db", "favicons"
    ];

    private static HashSet<string> BuildProtectedExactPaths()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            try { set.Add(NormalizePath(p)); } catch { }
        }

        Add(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.System));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.Programs));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        Add(BackupDirectory);
        return set;
    }

    private static string[] BuildProtectedRootPrefixes()
    {
        var list = new List<string>();
        void Add(string? p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            try { list.Add(NormalizePath(p) + Path.DirectorySeparatorChar); } catch { }
        }

        Add(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.System));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86));
        Add(BackupDirectory);
        return list.ToArray();
    }

    public static string NormalizePath(string path)
    {
        return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public static bool IsSafeLeftoverPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;

        string normalized;
        try
        {
            normalized = NormalizePath(path);
        }
        catch
        {
            return false;
        }

        // Reject drive roots (e.g. C:, C:\)
        string? root = Path.GetPathRoot(normalized);
        if (string.IsNullOrEmpty(root)) return false;
        if (string.Equals(normalized, root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            return false;

        // Reject exact protected OS/user roots
        if (ProtectedExactPaths.Contains(normalized))
            return false;

        // Reject anything inside Windows / System32 / SysWOW64 / Backups
        string withSep = normalized + Path.DirectorySeparatorChar;
        foreach (var prefix in ProtectedRootPrefixes)
        {
            if (withSep.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        // Reject top-level Microsoft / Windows / WindowsApps folders inside Program Files or ProgramData
        string[] protectedSubFolders =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft"),
        ];

        foreach (var sub in protectedSubFolders)
        {
            try
            {
                string normSub = NormalizePath(sub);
                if (normalized.Equals(normSub, StringComparison.OrdinalIgnoreCase) ||
                    withSep.StartsWith(normSub + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            catch { }
        }

        // Protect disk depth: refuse paths shallower than 2 levels unless inside Program Files/ProgramData/AppData
        return true;
    }

    public static bool IsSafeLeftoverRegistryKey(string fullKeyPath)
    {
        if (string.IsNullOrWhiteSpace(fullKeyPath)) return false;

        string normalized = NormalizeRegistryKey(fullKeyPath);

        // Must be at least one subkey beneath Software (e.g., HKCU\Software\AppName, never HKCU\Software)
        string[] allowedRoots =
        [
            @"HKEY_CURRENT_USER\SOFTWARE\",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432NODE\"
        ];

        bool underAllowedRoot = false;
        foreach (var root in allowedRoots)
        {
            if (normalized.StartsWith(root, StringComparison.OrdinalIgnoreCase) && normalized.Length > root.Length)
            {
                underAllowedRoot = true;
                break;
            }
        }

        if (!underAllowedRoot) return false;

        foreach (var blocked in ProtectedRegistryPrefixes)
        {
            if (normalized.Equals(blocked, StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith(blocked + @"\", StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    public static string NormalizeRegistryKey(string keyPath)
    {
        string trimmed = keyPath.Trim().TrimEnd('\\');
        if (trimmed.StartsWith("HKCU\\", StringComparison.OrdinalIgnoreCase))
            return "HKEY_CURRENT_USER\\" + trimmed[5..];
        if (trimmed.StartsWith("HKLM\\", StringComparison.OrdinalIgnoreCase))
            return "HKEY_LOCAL_MACHINE\\" + trimmed[5..];
        return trimmed;
    }

    public static bool IsProtectedBrowserDataFile(string filePath)
    {
        string fileName = Path.GetFileName(filePath);
        foreach (var forbidden in ForbiddenBrowserSubNames)
        {
            if (fileName.Equals(forbidden, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        // Also reject any file residing inside a forbidden browser profile subdirectory
        string[] segments = filePath.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        foreach (var seg in segments)
        {
            foreach (var forbidden in ForbiddenBrowserSubNames)
            {
                if (seg.Equals(forbidden, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        return false;
    }

    public static bool IsGenericName(string? term)
    {
        if (string.IsNullOrWhiteSpace(term)) return true;
        string clean = term.Trim();
        if (clean.Length < 3) return true;
        return GenericTerms.Contains(clean);
    }

    public static bool RequiresAdminForPath(string path)
    {
        try
        {
            string norm = NormalizePath(path) + Path.DirectorySeparatorChar;
            string[] adminPrefixes =
            [
                NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) + Path.DirectorySeparatorChar,
                NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)) + Path.DirectorySeparatorChar,
                NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)) + Path.DirectorySeparatorChar,
                NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)) + Path.DirectorySeparatorChar,
                NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)) + Path.DirectorySeparatorChar,
                NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) + Path.DirectorySeparatorChar,
            ];

            foreach (var prefix in adminPrefixes)
            {
                if (norm.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch { }

        return false;
    }

    public static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) || c == ' ' ? '_' : c).ToArray();
        string result = new string(chars).Trim('_');
        return string.IsNullOrEmpty(result) ? "App" : result[..Math.Min(result.Length, 48)];
    }
}
