using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Win32;
using WinXCleanup.Helpers;
using WinXCleanup.Models;

namespace WinXCleanup.Services;

public interface IAppDiscoveryService
{
    Task<List<InstalledApp>> GetInstalledAppsAsync(CancellationToken cancellationToken = default);
    (byte[] Pixels, int Width, int Height)? ExtractAppIconPixels(InstalledApp app);
    WriteableBitmap? CreateBitmapFromPixels(byte[] pixels, int width, int height);
}

public sealed class AppDiscoveryService : IAppDiscoveryService
{
    private const string UninstallSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public Task<List<InstalledApp>> GetInstalledAppsAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var results = new List<InstalledApp>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var targets = new (RegistryHive Hive, RegistryView View)[]
            {
                (RegistryHive.LocalMachine, RegistryView.Registry64),
                (RegistryHive.LocalMachine, RegistryView.Registry32),
                (RegistryHive.CurrentUser, RegistryView.Registry64),
                (RegistryHive.CurrentUser, RegistryView.Registry32),
            };

            foreach (var (hive, view) in targets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ScanHive(hive, view, results, seen, cancellationToken);
            }

            results.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
            return results;
        }, cancellationToken);
    }

    private static void ScanHive(
        RegistryHive hive,
        RegistryView view,
        List<InstalledApp> results,
        HashSet<string> seen,
        CancellationToken ct)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var uninstallKey = baseKey.OpenSubKey(UninstallSubKey, false);
            if (uninstallKey == null) return;

            string hivePrefix = hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM";
            string viewPrefix = (hive == RegistryHive.LocalMachine && view == RegistryView.Registry32)
                ? @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
                : UninstallSubKey;

            foreach (string subName in uninstallKey.GetSubKeyNames())
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var appKey = uninstallKey.OpenSubKey(subName, false);
                    if (appKey == null) continue;

                    string? displayName = appKey.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(displayName)) continue;
                    displayName = displayName.Trim();

                    string? publisher = appKey.GetValue("Publisher") as string;
                    string? version = appKey.GetValue("DisplayVersion") as string;
                    string? installDateRaw = appKey.GetValue("InstallDate") as string;
                    string? installLocation = appKey.GetValue("InstallLocation") as string;
                    string? uninstallString = appKey.GetValue("UninstallString") as string;
                    string? quietUninstallString = appKey.GetValue("QuietUninstallString") as string;
                    string? displayIcon = appKey.GetValue("DisplayIcon") as string;
                    string? releaseType = appKey.GetValue("ReleaseType") as string;
                    string? parentKey = appKey.GetValue("ParentKeyName") as string;

                    int sysCompInt = 0;
                    object? sysCompObj = appKey.GetValue("SystemComponent");
                    if (sysCompObj is int i) sysCompInt = i;

                    long estimatedKb = 0;
                    object? sizeObj = appKey.GetValue("EstimatedSize");
                    if (sizeObj is int si && si > 0) estimatedKb = si;
                    else if (sizeObj is long sl && sl > 0) estimatedKb = sl;

                    bool isUpdate = !string.IsNullOrEmpty(releaseType) &&
                                    (releaseType.Contains("Update", StringComparison.OrdinalIgnoreCase) ||
                                     releaseType.Contains("Hotfix", StringComparison.OrdinalIgnoreCase) ||
                                     releaseType.Contains("Security Update", StringComparison.OrdinalIgnoreCase));

                    bool isSystem = sysCompInt == 1 || isUpdate || !string.IsNullOrWhiteSpace(parentKey);

                    // Deduplicate identical entries surfaced by both 64/32 CU views
                    string dedupeKey = $"{hivePrefix}|{displayName}|{version ?? ""}|{publisher ?? ""}";
                    if (!seen.Add(dedupeKey))
                        continue;

                    DateTime? parsedDate = ParseInstallDate(installDateRaw);

                    // Try inferring size from InstallLocation if registry didn't supply EstimatedSize (fast skip for huge roots)
                    string cleanLoc = CleanPathValue(installLocation);

                    results.Add(new InstalledApp
                    {
                        RegistryKeyPath = $@"{hivePrefix}\{viewPrefix}\{subName}",
                        Hive = hive,
                        View = view,
                        DisplayName = displayName,
                        Publisher = string.IsNullOrWhiteSpace(publisher) ? "Unknown Publisher" : publisher.Trim(),
                        DisplayVersion = version?.Trim() ?? string.Empty,
                        RawInstallDate = installDateRaw?.Trim() ?? string.Empty,
                        InstallDate = parsedDate,
                        EstimatedSizeKb = estimatedKb,
                        InstallLocation = cleanLoc,
                        UninstallString = uninstallString?.Trim() ?? string.Empty,
                        QuietUninstallString = quietUninstallString?.Trim() ?? string.Empty,
                        DisplayIcon = displayIcon?.Trim() ?? string.Empty,
                        IsSystemComponent = isSystem,
                        IsWindowsUpdate = isUpdate,
                        ReleaseType = releaseType?.Trim() ?? string.Empty,
                        ParentKeyName = parentKey?.Trim() ?? string.Empty
                    });
                }
                catch { }
            }
        }
        catch { }
    }

    public (byte[] Pixels, int Width, int Height)? ExtractAppIconPixels(InstalledApp app)
    {
        try
        {
            var (exePath, iconIndex) = ParseIconSource(app.DisplayIcon);

            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            {
                // Fallback: try parsing executable from UninstallString
                var (uExe, _) = ParseIconSource(app.UninstallString);
                if (!string.IsNullOrWhiteSpace(uExe) && File.Exists(uExe) &&
                    !Path.GetFileName(uExe).Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase))
                {
                    exePath = uExe;
                    iconIndex = 0;
                }
                else
                {
                    return null;
                }
            }

            nint hIconLarge = nint.Zero;
            nint hIconSmall = nint.Zero;
            try
            {
                uint count = NativeMethods.ExtractIconEx(exePath, iconIndex, out hIconLarge, out hIconSmall, 1);
                nint chosen = hIconLarge != nint.Zero ? hIconLarge : hIconSmall;
                if (count > 0 && chosen != nint.Zero)
                {
                    return NativeMethods.ExtractIconBgra(chosen);
                }

                // Fallback to SHGetFileInfo
                var shfi = new NativeMethods.SHFILEINFO();
                nint res = NativeMethods.SHGetFileInfo(
                    exePath,
                    0,
                    out shfi,
                    (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(),
                    NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON);

                if (res != nint.Zero && shfi.hIcon != nint.Zero)
                {
                    try
                    {
                        return NativeMethods.ExtractIconBgra(shfi.hIcon);
                    }
                    finally
                    {
                        NativeMethods.DestroyIcon(shfi.hIcon);
                    }
                }
            }
            finally
            {
                if (hIconLarge != nint.Zero) NativeMethods.DestroyIcon(hIconLarge);
                if (hIconSmall != nint.Zero) NativeMethods.DestroyIcon(hIconSmall);
            }
        }
        catch { }

        return null;
    }

    public WriteableBitmap? CreateBitmapFromPixels(byte[] pixels, int width, int height)
    {
        try
        {
            var bmp = new WriteableBitmap(width, height);
            using var stream = bmp.PixelBuffer.AsStream();
            stream.Write(pixels, 0, pixels.Length);
            bmp.Invalidate();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static DateTime? ParseInstallDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        raw = raw.Trim();
        if (DateTime.TryParseExact(raw, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return dt;
        if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
            return dt;
        return null;
    }

    private static string CleanPathValue(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string cleaned = raw.Trim().Trim('"').Trim();
        return Environment.ExpandEnvironmentVariables(cleaned);
    }

    private static (string? Path, int IconIndex) ParseIconSource(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (null, 0);

        string s = Environment.ExpandEnvironmentVariables(raw.Trim());
        int index = 0;

        // Handle trailing ",0" or ",-101"
        int commaIdx = s.LastIndexOf(',');
        if (commaIdx > 2 && int.TryParse(s[(commaIdx + 1)..].Trim(), out int parsedIdx))
        {
            index = parsedIdx;
            s = s[..commaIdx].Trim();
        }

        if (s.StartsWith('"'))
        {
            int endQuote = s.IndexOf('"', 1);
            if (endQuote > 1)
                s = s[1..endQuote];
            else
                s = s.Trim('"');
        }
        else
        {
            int exePos = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exePos > 0)
                s = s[..(exePos + 4)];
        }

        return (s.Trim(), index);
    }
}
