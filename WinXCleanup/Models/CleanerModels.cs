using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using WinXCleanup.Helpers;

namespace WinXCleanup.Models;

public enum CleanerSubItemKind
{
    DirectoryContents,
    FilePattern,
    OldInstallers,
    RecycleBin
}

/// <summary>
/// Lightweight scanned file record stored in memory for categories with 10,000+ files.
/// </summary>
public sealed class ScannedFileEntry
{
    public string FullPath { get; init; } = string.Empty;
    public string RelativePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public DateTime LastModifiedUtc { get; init; }
    public bool IsSelected { get; set; } = true;
}

/// <summary>
/// UI-bound row wrapper used inside the virtualized FilePreviewDialog ListView.
/// </summary>
public sealed class PreviewFileRow : ObservableObject
{
    public ScannedFileEntry Entry { get; }

    public string FullPath => Entry.FullPath;
    public string RelativePath => Entry.RelativePath;
    public string FileName => Entry.FileName;
    public long SizeBytes => Entry.SizeBytes;
    public DateTime LastModifiedUtc => Entry.LastModifiedUtc;
    public string SizeText => ByteFormatter.Format(Entry.SizeBytes);
    public string ModifiedText => Entry.LastModifiedUtc == DateTime.MinValue
        ? "—"
        : Entry.LastModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    public bool IsSelected
    {
        get => Entry.IsSelected;
        set
        {
            if (Entry.IsSelected != value)
            {
                Entry.IsSelected = value;
                OnPropertyChanged();
            }
        }
    }

    public PreviewFileRow(ScannedFileEntry entry)
    {
        Entry = entry;
    }
}

public sealed partial class CleanerSubItem : ObservableObject
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string DisplayName { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public string[]? AdditionalPaths { get; init; }
    public CleanerSubItemKind Kind { get; init; } = CleanerSubItemKind.DirectoryContents;
    public bool RequiresAdmin { get; init; }
    public bool IsBrowserCache { get; init; }
    public string? BrowserGroupName { get; init; }
    public string? BrowserProfileName { get; init; }
    public string[]? FilePatterns { get; init; }
    public int? MinAgeDays { get; init; }

    [ObservableProperty]
    private bool _isSelected = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    private long _sizeBytes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ItemCountText))]
    private int _itemCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPreview))]
    private int _totalItemCount;

    private long _totalSizeBytes;
    public long TotalSizeBytes
    {
        get => _totalSizeBytes;
        set => SetProperty(ref _totalSizeBytes, value);
    }

    [ObservableProperty]
    private string _statusNote = string.Empty;

    public string SizeText => ByteFormatter.Format(SizeBytes);
    public string ItemCountText => ItemCount == 1 ? "1 item" : $"{ItemCount:N0} items";
    public bool CanPreview => Kind != CleanerSubItemKind.RecycleBin && TotalItemCount > 0;
    public bool HasCustomFileSelection { get; set; }

    /// <summary>
    /// Cached file list discovered during scan (used for OldInstallers / FilePattern precision cleaning).
    /// </summary>
    public List<string> MatchedFiles { get; set; } = [];

    /// <summary>
    /// Full scanned file metadata enabling the virtualized File Preview popup and per-file unchecking.
    /// </summary>
    public List<ScannedFileEntry> DiscoveredFiles { get; set; } = [];

    public IEnumerable<string> GetAllTargetPaths()
    {
        if (!string.IsNullOrWhiteSpace(Path))
            yield return Path;

        if (AdditionalPaths != null)
        {
            foreach (var p in AdditionalPaths)
            {
                if (!string.IsNullOrWhiteSpace(p))
                    yield return p;
            }
        }
    }

    public void RecalculateFromDiscoveredFiles()
    {
        if (Kind == CleanerSubItemKind.RecycleBin)
            return;

        long totalBytes = 0;
        long selectedBytes = 0;
        int totalCount = DiscoveredFiles.Count;
        int selectedCount = 0;

        foreach (var entry in DiscoveredFiles)
        {
            totalBytes += entry.SizeBytes;
            if (entry.IsSelected)
            {
                selectedBytes += entry.SizeBytes;
                selectedCount++;
            }
        }

        TotalSizeBytes = totalBytes;
        TotalItemCount = totalCount;
        SizeBytes = selectedBytes;
        ItemCount = selectedCount;
        HasCustomFileSelection = selectedCount < totalCount;

        if (HasCustomFileSelection)
        {
            StatusNote = $"{selectedCount:N0} of {totalCount:N0} selected";
        }
    }
}

public sealed partial class BrowserCacheGroup : ObservableObject
{
    public string BrowserName { get; init; } = string.Empty;
    public string IconGlyph { get; init; } = "\uE774";
    public string AccentHex { get; init; } = "#0A84FF";
    public string[] ProcessNames { get; init; } = [];
    public bool IsInstalled { get; init; } = true;
    public int ProfileCount { get; set; }

    public ObservableCollection<CleanerSubItem> SubItems { get; } = [];

    [ObservableProperty]
    private bool _isSelected = true;

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    private long _sizeBytes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ItemCountText))]
    private int _itemCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPreview))]
    private int _totalItemCount;

    [ObservableProperty]
    private string _statusNote = string.Empty;

    public string SizeText => ByteFormatter.Format(SizeBytes);
    public string ItemCountText => ItemCount == 1 ? "1 item" : $"{ItemCount:N0} items";
    public string ProfileCountText => !IsInstalled
        ? "Not detected"
        : ProfileCount == 1
            ? "1 profile"
            : $"{ProfileCount} profiles";
    public bool HasMultipleProfiles => ProfileCount > 1;
    public bool CanPreview => TotalItemCount > 0;

    public void RecalculateTotals()
    {
        long selectedBytes = 0;
        int selectedCount = 0;
        int totalCount = 0;

        foreach (var sub in SubItems)
        {
            totalCount += sub.TotalItemCount;
            if (sub.IsSelected)
            {
                selectedBytes += sub.SizeBytes;
                selectedCount += sub.ItemCount;
            }
        }

        TotalItemCount = totalCount;
        SizeBytes = selectedBytes;
        ItemCount = selectedCount;
        StatusNote = IsRunning
            ? "Running — locked files will be skipped safely"
            : selectedCount > 0
                ? "Cache only • Safe"
                : totalCount > 0
                    ? "Unselected"
                    : "Clean";
    }
}

public sealed partial class CleanerCategory : ObservableObject
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string IconGlyph { get; init; } = "\uE74D";
    public string AccentHex { get; init; } = "#007AFF";
    public bool RequiresAdmin { get; init; }
    public bool DefaultSelected { get; init; } = true;

    public ObservableCollection<CleanerSubItem> SubItems { get; } = [];
    public ObservableCollection<BrowserCacheGroup> BrowserGroups { get; } = [];

    public bool IsBrowserCategory => Id == "browser_cache";
    public bool IsRegularCategory => !IsBrowserCategory;

    [ObservableProperty]
    private bool _isSelected = true;

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    [NotifyPropertyChangedFor(nameof(HasJunk))]
    private long _sizeBytes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ItemCountText))]
    private int _itemCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPreview))]
    private int _totalItemCount;

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private bool _isCleaned;

    [ObservableProperty]
    private string _statusText = "Ready to scan";

    public string SizeText => ByteFormatter.Format(SizeBytes);
    public string ItemCountText => ItemCount == 1 ? "1 item" : $"{ItemCount:N0} items";
    public bool HasJunk => SizeBytes > 0 || ItemCount > 0;
    public bool CanPreview => Id != "recycle_bin" && TotalItemCount > 0 && !IsScanning;

    partial void OnIsScanningChanged(bool value)
    {
        OnPropertyChanged(nameof(CanPreview));
    }

    public void RecalculateTotals()
    {
        long selectedBytes = 0;
        int selectedCount = 0;
        int totalCount = 0;

        foreach (var group in BrowserGroups)
        {
            group.RecalculateTotals();
        }

        foreach (var sub in SubItems)
        {
            totalCount += sub.Kind == CleanerSubItemKind.RecycleBin ? sub.ItemCount : sub.TotalItemCount;
            if (sub.IsSelected)
            {
                selectedBytes += sub.SizeBytes;
                selectedCount += sub.ItemCount;
            }
        }

        TotalItemCount = totalCount;
        SizeBytes = selectedBytes;
        ItemCount = selectedCount;
    }
}
