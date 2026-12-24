using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;
using WinXCleanup.Helpers;

namespace WinXCleanup.Models;

public enum LeftoverScanDepth
{
    Safe,
    Moderate
}

public enum LeftoverItemType
{
    File,
    Folder,
    Shortcut,
    RegistryKey
}

public enum LeftoverConfidence
{
    High,
    Medium
}

public sealed partial class InstalledApp : ObservableObject
{
    public string RegistryKeyPath { get; init; } = string.Empty;
    public RegistryHive Hive { get; init; }
    public RegistryView View { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public string Publisher { get; init; } = "Unknown Publisher";
    public string DisplayVersion { get; init; } = string.Empty;
    public string RawInstallDate { get; init; } = string.Empty;
    public DateTime? InstallDate { get; init; }
    public long EstimatedSizeKb { get; init; }
    public string InstallLocation { get; init; } = string.Empty;
    public string UninstallString { get; init; } = string.Empty;
    public string QuietUninstallString { get; init; } = string.Empty;
    public string DisplayIcon { get; init; } = string.Empty;
    public bool IsSystemComponent { get; init; }
    public bool IsWindowsUpdate { get; init; }
    public string ReleaseType { get; init; } = string.Empty;
    public string ParentKeyName { get; init; } = string.Empty;

    public string FormattedInstallDate => InstallDate?.ToString("yyyy-MM-dd") ?? "—";
    public string FormattedSize => ByteFormatter.FormatKilobytes(EstimatedSizeKb);
    public string FormattedVersion => string.IsNullOrWhiteSpace(DisplayVersion) ? "—" : DisplayVersion;
    public string ScopeBadge => Hive == RegistryHive.CurrentUser ? "User" : "Machine";
    public bool CanUninstall => !string.IsNullOrWhiteSpace(UninstallString) || !string.IsNullOrWhiteSpace(QuietUninstallString);
    public string InitialLetter => string.IsNullOrWhiteSpace(DisplayName) ? "?" : DisplayName.Trim()[..1].ToUpperInvariant();

    [ObservableProperty]
    private ImageSource? _iconImage;

    [ObservableProperty]
    private bool _hasIcon;
}

public sealed partial class LeftoverItem : ObservableObject
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string PathOrKey { get; init; } = string.Empty;
    public string DisplayValue { get; init; } = string.Empty;
    public LeftoverItemType ItemType { get; init; }
    public LeftoverConfidence Confidence { get; init; } = LeftoverConfidence.High;
    public long SizeBytes { get; init; }
    public int ItemCount { get; init; }
    public bool RequiresAdmin { get; init; }
    public string Detail { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isSelected = true;

    public string SizeText => ItemType == LeftoverItemType.RegistryKey ? "Registry" : ByteFormatter.Format(SizeBytes);
    public string ConfidenceText => Confidence == LeftoverConfidence.High ? "High" : "Medium";
    public string TypeText => ItemType switch
    {
        LeftoverItemType.RegistryKey => "Key",
        LeftoverItemType.Shortcut => "Shortcut",
        LeftoverItemType.Folder => "Folder",
        _ => "File"
    };
}

public sealed class LeftoverElevationItem
{
    public string PathOrKey { get; set; } = string.Empty;
    public LeftoverItemType ItemType { get; set; }
    public long SizeBytes { get; set; }
    public bool RequiresAdmin { get; set; }
}

public sealed class LeftoverElevationPayload
{
    public string AppName { get; set; } = string.Empty;
    public bool UseRecycleBin { get; set; } = true;
    public List<LeftoverElevationItem> Items { get; set; } = [];
}

public sealed class LeftoverRemovalResult
{
    public string AppName { get; init; } = string.Empty;
    public int RegistryKeysRemoved { get; init; }
    public int FilesRemoved { get; init; }
    public long BytesFreed { get; init; }
    public string? BackupFilePath { get; init; }
    public bool UsedRecycleBin { get; init; }
    public bool BackupFailed { get; init; }
    public string? ErrorMessage { get; init; }
    public TimeSpan Duration { get; init; }
    public List<string> SkippedItems { get; init; } = [];

    public string BytesFreedText => ByteFormatter.Format(BytesFreed);
    public bool HasBackup => !string.IsNullOrEmpty(BackupFilePath);
}
