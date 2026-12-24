using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using WinXCleanup.Helpers;
using WinXCleanup.Models;
using WinXCleanup.Services;

namespace WinXCleanup.ViewModels;

public sealed partial class DiskCleanerViewModel : ObservableObject
{
    private readonly IDriveTelemetryService _telemetryService;
    private readonly IStorageScanner _scanner;
    private readonly IStorageCleaner _cleaner;
    private DispatcherQueue? _dispatcher;
    private CancellationTokenSource? _activeCts;
    private bool _syncingSelection;

    public ObservableCollection<CleanerCategory> Categories { get; } = [];
    public ObservableCollection<string> SkippedLogEntries { get; } = [];

    [ObservableProperty]
    private DriveTelemetry _driveInfo = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanClean))]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    private bool _isScanning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanClean))]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    private bool _isCleaning;

    [ObservableProperty]
    private bool _hasScanned;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalJunkText))]
    private long _totalJunkBytes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedJunkText))]
    [NotifyPropertyChangedFor(nameof(CanClean))]
    private long _selectedJunkBytes;

    [ObservableProperty]
    private int _selectedCategoryCount;

    [ObservableProperty]
    private int _totalItemsFound;

    [ObservableProperty]
    private bool _requiresAdminForSelection;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _statusHeadline = "Ready to analyze your storage";

    [ObservableProperty]
    private string _statusDetail = "Read-only scan calculates exact reclaimable space before deleting anything.";

    [ObservableProperty]
    private CleanupResult? _cleanupSummary;

    [ObservableProperty]
    private bool _showSummary;

    [ObservableProperty]
    private bool _isSkippedLogExpanded;

    [ObservableProperty]
    private long _liveBytesFreed;

    [ObservableProperty]
    private int _liveFilesDeleted;

    [ObservableProperty]
    private int _liveFilesSkipped;

    [ObservableProperty]
    private string? _bannerMessage;

    public bool IsBusy => IsScanning || IsCleaning;
    public bool IsElevated => ProcessHelper.IsElevated();
    public string TotalJunkText => ByteFormatter.Format(TotalJunkBytes);
    public string SelectedJunkText => ByteFormatter.Format(SelectedJunkBytes);
    public string LiveBytesFreedText => ByteFormatter.Format(LiveBytesFreed);
    public bool CanClean => HasScanned && !IsBusy && SelectedCategoryCount > 0 && SelectedJunkBytes > 0;

    public DiskCleanerViewModel(
        IDriveTelemetryService telemetryService,
        IStorageScanner scanner,
        IStorageCleaner cleaner)
    {
        _telemetryService = telemetryService;
        _scanner = scanner;
        _cleaner = cleaner;

        DriveInfo = _telemetryService.GetSystemDriveTelemetry();

        foreach (var cat in _scanner.CreateDefaultCategories())
        {
            AttachCategoryListeners(cat);
            Categories.Add(cat);
        }

        RecalculateSelectionSummary();
    }

    public void AttachDispatcher(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
    }

    private void AttachCategoryListeners(CleanerCategory category)
    {
        category.PropertyChanged += OnCategoryPropertyChanged;
        foreach (var group in category.BrowserGroups)
        {
            group.PropertyChanged += (s, e) => OnBrowserGroupPropertyChanged(category, group, e);
        }
        foreach (var sub in category.SubItems)
        {
            sub.PropertyChanged += (s, e) => OnSubItemPropertyChanged(category, sub, e);
        }
    }

    private void OnCategoryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncingSelection) return;

        if (sender is CleanerCategory cat && e.PropertyName == nameof(CleanerCategory.IsSelected))
        {
            if (cat.IsBrowserCategory)
            {
                _syncingSelection = true;
                try
                {
                    foreach (var group in cat.BrowserGroups)
                        group.IsSelected = cat.IsSelected;
                    foreach (var sub in cat.SubItems)
                        sub.IsSelected = cat.IsSelected;
                    cat.RecalculateTotals();
                }
                finally
                {
                    _syncingSelection = false;
                }
            }
            RecalculateSelectionSummary();
        }
        else if (e.PropertyName == nameof(CleanerCategory.SizeBytes))
        {
            RecalculateSelectionSummary();
        }
    }

    private void OnBrowserGroupPropertyChanged(CleanerCategory category, BrowserCacheGroup group, PropertyChangedEventArgs e)
    {
        if (_syncingSelection || e.PropertyName != nameof(BrowserCacheGroup.IsSelected))
            return;

        _syncingSelection = true;
        try
        {
            foreach (var sub in group.SubItems)
                sub.IsSelected = group.IsSelected;

            group.RecalculateTotals();
            category.IsSelected = category.BrowserGroups.Any(g => g.IsSelected);
            category.RecalculateTotals();
        }
        finally
        {
            _syncingSelection = false;
        }

        RecalculateSelectionSummary();
    }

    private void OnSubItemPropertyChanged(CleanerCategory category, CleanerSubItem sub, PropertyChangedEventArgs e)
    {
        if (_syncingSelection || e.PropertyName != nameof(CleanerSubItem.IsSelected))
            return;

        _syncingSelection = true;
        try
        {
            if (category.IsBrowserCategory && !string.IsNullOrEmpty(sub.BrowserGroupName))
            {
                var group = category.BrowserGroups.FirstOrDefault(g => g.BrowserName == sub.BrowserGroupName);
                if (group != null)
                {
                    group.IsSelected = group.SubItems.Any(s => s.IsSelected);
                    group.RecalculateTotals();
                }
                category.IsSelected = category.BrowserGroups.Any(g => g.IsSelected);
            }

            category.RecalculateTotals();
        }
        finally
        {
            _syncingSelection = false;
        }

        RecalculateSelectionSummary();
    }

    public void ApplyPreviewChanges(CleanerCategory category)
    {
        foreach (var sub in category.SubItems)
            sub.RecalculateFromDiscoveredFiles();

        category.RecalculateTotals();
        RecalculateSelectionSummary();
    }

    public void ApplyPreviewChanges(BrowserCacheGroup group)
    {
        foreach (var sub in group.SubItems)
            sub.RecalculateFromDiscoveredFiles();

        group.RecalculateTotals();
        var parent = Categories.FirstOrDefault(c => c.IsBrowserCategory);
        parent?.RecalculateTotals();
        RecalculateSelectionSummary();
    }

    public void ApplyPreviewChanges(CleanerSubItem sub, CleanerCategory? parent)
    {
        sub.RecalculateFromDiscoveredFiles();
        if (parent != null)
        {
            if (parent.IsBrowserCategory && !string.IsNullOrEmpty(sub.BrowserGroupName))
            {
                var group = parent.BrowserGroups.FirstOrDefault(g => g.BrowserName == sub.BrowserGroupName);
                group?.RecalculateTotals();
            }
            parent.RecalculateTotals();
        }
        RecalculateSelectionSummary();
    }

    public CleanerCategory? FindParentCategory(BrowserCacheGroup group) =>
        Categories.FirstOrDefault(c => c.BrowserGroups.Contains(group));

    public CleanerCategory? FindParentCategory(CleanerSubItem sub) =>
        Categories.FirstOrDefault(c => c.SubItems.Contains(sub));

    public void RefreshDriveTelemetry()
    {
        DriveInfo = _telemetryService.GetSystemDriveTelemetry();
    }

    [RelayCommand]
    public async Task ScanAsync()
    {
        if (IsBusy) return;

        ShowSummary = false;
        BannerMessage = null;
        IsScanning = true;
        ProgressPercent = 0;
        StatusHeadline = "Scanning safe cleanup categories...";
        StatusDetail = "Dry-run read-only scan • No files will be removed.";

        foreach (var cat in Categories)
        {
            cat.IsScanning = true;
            cat.IsCleaned = false;
            cat.StatusText = "Scanning...";
        }

        _activeCts?.Dispose();
        _activeCts = new CancellationTokenSource();
        var ct = _activeCts.Token;

        var progress = new Progress<ScanProgressInfo>(info =>
        {
            ProgressPercent = info.PercentComplete;
            TotalJunkBytes = info.TotalBytesFound;
            TotalItemsFound = info.TotalItemsFound;
            StatusDetail = $"Scanned {info.CompletedCategories}/{info.TotalCategories}: {info.CurrentCategory}";
        });

        try
        {
            await _scanner.ScanAsync(
                Categories,
                progress,
                completedCat =>
                {
                    Enqueue(() =>
                    {
                        completedCat.RecalculateTotals();
                        completedCat.IsScanning = false;
                        completedCat.StatusText = completedCat.HasJunk
                            ? $"{completedCat.ItemCountText} found"
                            : "Clean";
                        RecalculateSelectionSummary();
                    });
                },
                ct);

            HasScanned = true;
            ProgressPercent = 100;
            RecalculateSelectionSummary();

            StatusHeadline = TotalJunkBytes > 0
                ? $"{ByteFormatter.Format(TotalJunkBytes)} reclaimable junk found"
                : "Your system is already spotless";
            StatusDetail = $"{TotalItemsFound:N0} items scanned across {Categories.Count} safe categories • Review checkboxes below.";
        }
        catch (OperationCanceledException)
        {
            StatusHeadline = "Scan cancelled";
            StatusDetail = "Run Scan Now anytime to calculate exact reclaimable space.";
            foreach (var cat in Categories)
            {
                cat.IsScanning = false;
                if (cat.StatusText == "Scanning...")
                    cat.StatusText = "Cancelled";
            }
        }
        catch (Exception ex)
        {
            StatusHeadline = "Scan encountered an issue";
            StatusDetail = ex.Message;
            foreach (var cat in Categories)
                cat.IsScanning = false;
        }
        finally
        {
            IsScanning = false;
            RefreshDriveTelemetry();
        }
    }

    [RelayCommand]
    private void CancelOperation()
    {
        _activeCts?.Cancel();
    }

    [RelayCommand]
    private void SelectAll()
    {
        _syncingSelection = true;
        try
        {
            foreach (var cat in Categories)
            {
                cat.IsSelected = true;
                foreach (var g in cat.BrowserGroups)
                    g.IsSelected = true;
                foreach (var s in cat.SubItems)
                    s.IsSelected = true;
                cat.RecalculateTotals();
            }
        }
        finally
        {
            _syncingSelection = false;
        }
        RecalculateSelectionSummary();
    }

    [RelayCommand]
    private void DeselectAll()
    {
        _syncingSelection = true;
        try
        {
            foreach (var cat in Categories)
            {
                cat.IsSelected = false;
                foreach (var g in cat.BrowserGroups)
                    g.IsSelected = false;
                foreach (var s in cat.SubItems)
                    s.IsSelected = false;
                cat.RecalculateTotals();
            }
        }
        finally
        {
            _syncingSelection = false;
        }
        RecalculateSelectionSummary();
    }

    [RelayCommand]
    private void ToggleExpand(CleanerCategory? category)
    {
        if (category == null) return;
        category.IsExpanded = !category.IsExpanded;
    }

    [RelayCommand]
    private void DismissSummary()
    {
        ShowSummary = false;
        IsSkippedLogExpanded = false;
    }

    [RelayCommand]
    private void ToggleSkippedLog()
    {
        IsSkippedLogExpanded = !IsSkippedLogExpanded;
    }

    public List<CleanerCategory> GetSelectedCategories() =>
        Categories.Where(c => c.IsSelected).ToList();

    public bool NeedsElevationForSelected() =>
        !ProcessHelper.IsElevated() && Categories.Any(c => c.IsSelected && c.RequiresAdmin);

    /// <summary>
    /// Relaunches the app with UAC elevation passing selected category IDs to auto-resume cleanup.
    /// Returns true if relaunch succeeded (caller should exit current window).
    /// </summary>
    public bool RequestElevationAndRelaunch()
    {
        var ids = GetSelectedCategories().Select(c => c.Id).ToList();
        if (ids.Count == 0) return false;

        string args = UacArgs.BuildCleanArgs(ids);
        bool started = ProcessHelper.RelaunchElevated(args);
        if (!started)
        {
            BannerMessage = "Administrator elevation was cancelled. Uncheck Admin categories to clean as a standard user.";
        }
        return started;
    }

    public async Task ExecuteCleanAsync()
    {
        if (IsBusy) return;

        var selected = GetSelectedCategories();
        if (selected.Count == 0) return;

        ShowSummary = false;
        IsSkippedLogExpanded = false;
        SkippedLogEntries.Clear();
        BannerMessage = null;
        IsCleaning = true;
        ProgressPercent = 0;
        LiveBytesFreed = 0;
        LiveFilesDeleted = 0;
        LiveFilesSkipped = 0;
        StatusHeadline = "Cleaning selected categories...";
        StatusDetail = "Active and locked files are safely skipped.";

        _activeCts?.Dispose();
        _activeCts = new CancellationTokenSource();
        var ct = _activeCts.Token;

        var progress = new Progress<CleanupProgressInfo>(info =>
        {
            ProgressPercent = info.PercentComplete;
            LiveBytesFreed = info.BytesFreedSoFar;
            LiveFilesDeleted = info.FilesDeletedSoFar;
            LiveFilesSkipped = info.FilesSkippedSoFar;
            StatusDetail = $"{info.CurrentAction} • Freed {ByteFormatter.Format(info.BytesFreedSoFar)}";
            OnPropertyChanged(nameof(LiveBytesFreedText));
        });

        try
        {
            var result = await _cleaner.CleanAsync(selected, progress, ct);
            CleanupSummary = result;

            foreach (var entry in result.SkippedLog)
                SkippedLogEntries.Add(entry);

            ShowSummary = true;
            ProgressPercent = 100;

            StatusHeadline = result.WasCancelled
                ? $"Cleanup cancelled — freed {result.SpaceFreedText}"
                : $"Freed {result.SpaceFreedText} in {result.DurationText}";
            StatusDetail = $"{result.FilesDeleted:N0} files removed • {result.FilesSkipped:N0} locked/skipped.";

            foreach (var cat in selected)
            {
                cat.IsCleaned = true;
                cat.StatusText = "Cleaned";
            }

            // Refresh Drive C: telemetry and quietly rescan selected categories so totals reflect reality
            RefreshDriveTelemetry();
            await _scanner.ScanAsync(
                selected,
                null,
                cat => Enqueue(() =>
                {
                    cat.RecalculateTotals();
                    cat.StatusText = cat.HasJunk ? $"{cat.ItemCountText} remaining" : "Clean";
                    RecalculateSelectionSummary();
                }),
                CancellationToken.None);

            RecalculateSelectionSummary();
        }
        catch (Exception ex)
        {
            StatusHeadline = "Cleanup encountered an error";
            StatusDetail = ex.Message;
            BannerMessage = ex.Message;
        }
        finally
        {
            IsCleaning = false;
            RefreshDriveTelemetry();
        }
    }

    public async Task ResumeElevatedCleanupAsync(IReadOnlyCollection<string> categoryIds)
    {
        if (categoryIds.Count == 0) return;

        var idSet = new HashSet<string>(categoryIds, StringComparer.OrdinalIgnoreCase);
        foreach (var cat in Categories)
        {
            cat.IsSelected = idSet.Contains(cat.Id);
        }

        BannerMessage = ProcessHelper.IsElevated()
            ? "Running with Administrator privileges — resuming your selected cleanup."
            : "Proceeding in standard user mode.";

        await ScanAsync();
        await ExecuteCleanAsync();
    }

    public void RecalculateSelectionSummary()
    {
        long total = 0;
        long selected = 0;
        int selectedCount = 0;
        int totalItems = 0;
        bool needsAdmin = false;

        foreach (var cat in Categories)
        {
            total += cat.SizeBytes;
            totalItems += cat.ItemCount;
            if (cat.IsSelected)
            {
                selectedCount++;
                foreach (var sub in cat.SubItems)
                {
                    if (sub.IsSelected)
                    {
                        selected += sub.SizeBytes;
                        if (sub.RequiresAdmin || cat.RequiresAdmin)
                            needsAdmin = true;
                    }
                }
            }
        }

        TotalJunkBytes = total;
        SelectedJunkBytes = selected;
        SelectedCategoryCount = selectedCount;
        TotalItemsFound = totalItems;
        RequiresAdminForSelection = !ProcessHelper.IsElevated() && needsAdmin;
        OnPropertyChanged(nameof(CanClean));
    }

    private void Enqueue(Action action)
    {
        if (_dispatcher != null && !_dispatcher.HasThreadAccess)
            _dispatcher.TryEnqueue(() => action());
        else
            action();
    }
}
