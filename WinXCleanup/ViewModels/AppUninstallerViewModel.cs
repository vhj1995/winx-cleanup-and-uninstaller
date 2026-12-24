using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using WinXCleanup.Helpers;
using WinXCleanup.Models;
using WinXCleanup.Services;

namespace WinXCleanup.ViewModels;

public enum AppSortOption
{
    Name,
    SizeDesc,
    Publisher,
    InstallDateDesc
}

public sealed partial class AppUninstallerViewModel : ObservableObject
{
    private readonly IAppDiscoveryService _discoveryService;
    private readonly IAppUninstallerService _uninstallerService;
    private readonly ILeftoverScannerService _leftoverScanner;
    private readonly ILeftoverCleanerService _leftoverCleaner;
    private DispatcherQueue? _dispatcher;
    private List<InstalledApp> _allApps = [];
    private CancellationTokenSource? _iconCts;
    private CancellationTokenSource? _operationCts;

    public ObservableCollection<InstalledApp> FilteredApps { get; } = [];
    public ObservableCollection<LeftoverItem> LeftoverRegistryItems { get; } = [];
    public ObservableCollection<LeftoverItem> LeftoverFileItems { get; } = [];

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasLoadedOnce;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private bool _hideSystemComponents = true;

    [ObservableProperty]
    private int _selectedSortIndex; // 0=Name, 1=Size, 2=Publisher, 3=InstallDate

    [ObservableProperty]
    private int _totalAppsCount;

    [ObservableProperty]
    private int _visibleAppsCount;

    [ObservableProperty]
    private InstalledApp? _selectedApp;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _busyMessage = string.Empty;

    // Leftover workflow state
    [ObservableProperty]
    private bool _isInLeftoverMode;

    [ObservableProperty]
    private InstalledApp? _uninstalledTargetApp;

    [ObservableProperty]
    private string _leftoverHeaderTitle = string.Empty;

    [ObservableProperty]
    private string _leftoverStatusText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSafeDepth))]
    [NotifyPropertyChangedFor(nameof(IsModerateDepth))]
    private LeftoverScanDepth _scanDepth = LeftoverScanDepth.Safe;

    [ObservableProperty]
    private bool _isScanningLeftovers;

    [ObservableProperty]
    private bool _hasScannedLeftovers;

    [ObservableProperty]
    private bool _isRegistrySectionExpanded = true;

    [ObservableProperty]
    private bool _isFilesSectionExpanded = true;

    [ObservableProperty]
    private bool _useRecycleBin = true;

    [ObservableProperty]
    private int _selectedRegistryCount;

    [ObservableProperty]
    private int _selectedFileCount;

    [ObservableProperty]
    private long _selectedFileBytes;

    [ObservableProperty]
    private bool _leftoversNeedAdmin;

    [ObservableProperty]
    private LeftoverRemovalResult? _removalSummary;

    [ObservableProperty]
    private bool _showRemovalSummary;

    [ObservableProperty]
    private string? _bannerMessage;

    public bool IsSafeDepth => ScanDepth == LeftoverScanDepth.Safe;
    public bool IsModerateDepth => ScanDepth == LeftoverScanDepth.Moderate;
    public string SelectedFileSizeText => ByteFormatter.Format(SelectedFileBytes);
    public bool HasAnyLeftovers => LeftoverRegistryItems.Count > 0 || LeftoverFileItems.Count > 0;
    public bool CanDeleteLeftovers => (SelectedRegistryCount + SelectedFileCount) > 0 && !IsBusy && !IsScanningLeftovers;
    public string BackupDirectoryDisplay => SafetyGuard.BackupDirectory;

    public AppUninstallerViewModel(
        IAppDiscoveryService discoveryService,
        IAppUninstallerService uninstallerService,
        ILeftoverScannerService leftoverScanner,
        ILeftoverCleanerService leftoverCleaner)
    {
        _discoveryService = discoveryService;
        _uninstallerService = uninstallerService;
        _leftoverScanner = leftoverScanner;
        _leftoverCleaner = leftoverCleaner;
    }

    public void AttachDispatcher(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilterAndSort();
    partial void OnHideSystemComponentsChanged(bool value) => ApplyFilterAndSort();
    partial void OnSelectedSortIndexChanged(int value) => ApplyFilterAndSort();

    [RelayCommand]
    public async Task LoadAppsAsync()
    {
        if (IsLoading) return;

        IsLoading = true;
        BannerMessage = null;
        _iconCts?.Cancel();

        try
        {
            _allApps = await _discoveryService.GetInstalledAppsAsync();
            TotalAppsCount = _allApps.Count;
            HasLoadedOnce = true;
            ApplyFilterAndSort();
            _ = LoadIconsInBackgroundAsync(_allApps);
        }
        catch (Exception ex)
        {
            BannerMessage = $"Failed to read installed apps: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ApplyFilterAndSort()
    {
        IEnumerable<InstalledApp> query = _allApps;

        if (HideSystemComponents)
            query = query.Where(a => !a.IsSystemComponent && !a.IsWindowsUpdate);

        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            string q = SearchQuery.Trim();
            query = query.Where(a =>
                a.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                a.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        query = SelectedSortIndex switch
        {
            1 => query.OrderByDescending(a => a.EstimatedSizeKb).ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase),
            2 => query.OrderBy(a => a.Publisher, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase),
            3 => query.OrderByDescending(a => a.InstallDate ?? DateTime.MinValue).ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase),
            _ => query.OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
        };

        FilteredApps.Clear();
        foreach (var app in query)
            FilteredApps.Add(app);

        VisibleAppsCount = FilteredApps.Count;
    }

    private async Task LoadIconsInBackgroundAsync(List<InstalledApp> apps)
    {
        _iconCts?.Dispose();
        _iconCts = new CancellationTokenSource();
        var ct = _iconCts.Token;

        // Prioritize non-system apps first for snappy visual feedback
        var ordered = apps
            .Where(a => !a.HasIcon)
            .OrderBy(a => a.IsSystemComponent)
            .ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        await Task.Run(() =>
        {
            foreach (var app in ordered)
            {
                if (ct.IsCancellationRequested) break;

                var extracted = _discoveryService.ExtractAppIconPixels(app);
                if (extracted == null) continue;

                var (pixels, width, height) = extracted.Value;
                _dispatcher?.TryEnqueue(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    var bmp = _discoveryService.CreateBitmapFromPixels(pixels, width, height);
                    if (bmp != null)
                    {
                        app.IconImage = bmp;
                        app.HasIcon = true;
                    }
                });
            }
        }, ct);
    }

    public async Task StartUninstallWorkflowAsync(InstalledApp app, bool createRestorePoint)
    {
        if (IsBusy) return;

        BannerMessage = null;
        ShowRemovalSummary = false;
        RemovalSummary = null;
        UninstalledTargetApp = app;
        LeftoverHeaderTitle = $"Uninstall & Leftovers — {app.DisplayName}";
        LeftoverStatusText = createRestorePoint
            ? "Creating System Restore Point before running native uninstaller..."
            : $"Launching native uninstaller for {app.DisplayName}...";

        IsBusy = true;
        BusyMessage = LeftoverStatusText;
        IsInLeftoverMode = true;
        HasScannedLeftovers = false;
        ClearLeftovers();

        _operationCts?.Dispose();
        _operationCts = new CancellationTokenSource();
        var progress = new Progress<string>(msg =>
        {
            BusyMessage = msg;
            LeftoverStatusText = msg;
        });

        try
        {
            var result = await _uninstallerService.RunNativeUninstallerAsync(
                app,
                createRestorePoint,
                progress,
                _operationCts.Token);

            // Refresh installed apps list after native uninstaller exits
            _allApps = await _discoveryService.GetInstalledAppsAsync();
            TotalAppsCount = _allApps.Count;
            ApplyFilterAndSort();

            if (!string.IsNullOrEmpty(result.RestorePointMessage))
            {
                BannerMessage = result.RestorePointMessage;
            }

            if (!result.Launched)
            {
                LeftoverStatusText = result.ErrorMessage ?? "Uninstaller could not be launched.";
                return;
            }

            LeftoverStatusText = "Native uninstaller exited. Click Scan Leftovers to find remaining files & registry keys.";
        }
        catch (Exception ex)
        {
            LeftoverStatusText = $"Error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task ScanLeftoversAsync()
    {
        if (UninstalledTargetApp == null || IsScanningLeftovers || IsBusy)
            return;

        IsScanningLeftovers = true;
        HasScannedLeftovers = false;
        ShowRemovalSummary = false;
        ClearLeftovers();
        LeftoverStatusText = $"Scanning remnants ({ScanDepth} depth) with hard-coded OS safety blocklist...";

        _operationCts?.Dispose();
        _operationCts = new CancellationTokenSource();

        try
        {
            // Refresh app list to make shared-vendor checks accurate
            _allApps = await _discoveryService.GetInstalledAppsAsync();
            TotalAppsCount = _allApps.Count;
            ApplyFilterAndSort();

            var result = await _leftoverScanner.ScanLeftoversAsync(
                UninstalledTargetApp,
                _allApps,
                ScanDepth,
                _operationCts.Token);

            foreach (var reg in result.RegistryItems)
            {
                reg.PropertyChanged += OnLeftoverSelectionChanged;
                LeftoverRegistryItems.Add(reg);
            }

            foreach (var file in result.FileItems)
            {
                file.PropertyChanged += OnLeftoverSelectionChanged;
                LeftoverFileItems.Add(file);
            }

            HasScannedLeftovers = true;
            UpdateLeftoverSelectionCounts();

            LeftoverStatusText = HasAnyLeftovers
                ? $"Found {LeftoverRegistryItems.Count} registry entries and {LeftoverFileItems.Count} files/folders. Review checkboxes carefully."
                : $"Clean uninstall! No safe-to-remove remnants found for {UninstalledTargetApp.DisplayName}.";
        }
        catch (OperationCanceledException)
        {
            LeftoverStatusText = "Leftover scan cancelled.";
        }
        catch (Exception ex)
        {
            LeftoverStatusText = $"Leftover scan failed: {ex.Message}";
        }
        finally
        {
            IsScanningLeftovers = false;
            OnPropertyChanged(nameof(HasAnyLeftovers));
            OnPropertyChanged(nameof(CanDeleteLeftovers));
        }
    }

    [RelayCommand]
    private void SetScanDepth(string depthStr)
    {
        if (Enum.TryParse<LeftoverScanDepth>(depthStr, true, out var depth))
        {
            ScanDepth = depth;
        }
    }

    [RelayCommand]
    private void SelectAllRegistry()
    {
        foreach (var item in LeftoverRegistryItems) item.IsSelected = true;
        UpdateLeftoverSelectionCounts();
    }

    [RelayCommand]
    private void DeselectAllRegistry()
    {
        foreach (var item in LeftoverRegistryItems) item.IsSelected = false;
        UpdateLeftoverSelectionCounts();
    }

    [RelayCommand]
    private void SelectAllFiles()
    {
        foreach (var item in LeftoverFileItems) item.IsSelected = true;
        UpdateLeftoverSelectionCounts();
    }

    [RelayCommand]
    private void DeselectAllFiles()
    {
        foreach (var item in LeftoverFileItems) item.IsSelected = false;
        UpdateLeftoverSelectionCounts();
    }

    [RelayCommand]
    private void ToggleRegistrySection() => IsRegistrySectionExpanded = !IsRegistrySectionExpanded;

    [RelayCommand]
    private void ToggleFilesSection() => IsFilesSectionExpanded = !IsFilesSectionExpanded;

    [RelayCommand]
    private void CloseLeftoverMode()
    {
        IsInLeftoverMode = false;
        ShowRemovalSummary = false;
        UninstalledTargetApp = null;
        ClearLeftovers();
        BannerMessage = null;
    }

    public List<LeftoverItem> GetCheckedLeftovers() =>
        LeftoverRegistryItems.Where(i => i.IsSelected)
            .Concat(LeftoverFileItems.Where(i => i.IsSelected))
            .ToList();

    public bool NeedsElevationForCheckedLeftovers() =>
        !ProcessHelper.IsElevated() && GetCheckedLeftovers().Any(i => i.RequiresAdmin);

    public bool RequestElevationForLeftovers()
    {
        var items = GetCheckedLeftovers();
        if (items.Count == 0 || UninstalledTargetApp == null) return false;

        try
        {
            Directory.CreateDirectory(SafetyGuard.PendingDirectory);
            string payloadPath = Path.Combine(SafetyGuard.PendingDirectory, $"leftovers_{Guid.NewGuid():N}.json");
            var payload = new LeftoverElevationPayload
            {
                AppName = UninstalledTargetApp.DisplayName,
                UseRecycleBin = UseRecycleBin,
                Items = items.Select(i => new LeftoverElevationItem
                {
                    PathOrKey = i.PathOrKey,
                    ItemType = i.ItemType,
                    SizeBytes = i.SizeBytes,
                    RequiresAdmin = i.RequiresAdmin
                }).ToList()
            };

            File.WriteAllText(payloadPath, JsonSerializer.Serialize(payload));
            string args = UacArgs.BuildLeftoverCleanArgs(payloadPath);
            bool started = ProcessHelper.RelaunchElevated(args);
            if (!started)
            {
                try { File.Delete(payloadPath); } catch { }
                BannerMessage = "Administrator elevation was cancelled. Uncheck HKLM / Program Files items to remove user items only.";
            }
            return started;
        }
        catch (Exception ex)
        {
            BannerMessage = $"Failed to prepare elevated cleanup: {ex.Message}";
            return false;
        }
    }

    public async Task ExecuteLeftoverRemovalAsync()
    {
        var checkedItems = GetCheckedLeftovers();
        if (checkedItems.Count == 0 || UninstalledTargetApp == null || IsBusy)
            return;

        IsBusy = true;
        BusyMessage = "Creating mandatory .reg backup and removing selected leftovers...";
        ShowRemovalSummary = false;

        try
        {
            var result = await _leftoverCleaner.RemoveLeftoversAsync(
                UninstalledTargetApp.DisplayName,
                checkedItems,
                UseRecycleBin,
                CancellationToken.None);

            RemovalSummary = result;
            ShowRemovalSummary = true;

            if (result.BackupFailed)
            {
                BannerMessage = result.ErrorMessage;
                LeftoverStatusText = "Registry deletion aborted because backup failed.";
            }
            else
            {
                LeftoverStatusText = $"Removed {result.RegistryKeysRemoved} registry key(s) and {result.FilesRemoved} file/folder item(s) ({result.BytesFreedText}).";

                // Remove deleted items from lists
                foreach (var item in checkedItems)
                {
                    if (item.ItemType == LeftoverItemType.RegistryKey && !result.SkippedItems.Any(s => s.StartsWith(item.PathOrKey, StringComparison.OrdinalIgnoreCase)))
                        LeftoverRegistryItems.Remove(item);
                    else if (item.ItemType != LeftoverItemType.RegistryKey && !result.SkippedItems.Any(s => s.StartsWith(item.PathOrKey, StringComparison.OrdinalIgnoreCase)))
                        LeftoverFileItems.Remove(item);
                }

                UpdateLeftoverSelectionCounts();
            }
        }
        catch (Exception ex)
        {
            BannerMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasAnyLeftovers));
            OnPropertyChanged(nameof(CanDeleteLeftovers));
        }
    }

    public async Task ResumeElevatedLeftoverRemovalAsync(string payloadPath)
    {
        if (string.IsNullOrWhiteSpace(payloadPath) || !File.Exists(payloadPath))
        {
            BannerMessage = "Elevated cleanup payload could not be found.";
            return;
        }

        try
        {
            string json = await File.ReadAllTextAsync(payloadPath);
            try { File.Delete(payloadPath); } catch { }

            var payload = JsonSerializer.Deserialize<LeftoverElevationPayload>(json);
            if (payload == null || payload.Items.Count == 0)
                return;

            IsInLeftoverMode = true;
            LeftoverHeaderTitle = $"Leftover Cleanup — {payload.AppName}";
            LeftoverStatusText = "Running elevated leftover removal with mandatory .reg backup...";
            IsBusy = true;
            BusyMessage = LeftoverStatusText;

            var items = payload.Items.Select(i => new LeftoverItem
            {
                PathOrKey = i.PathOrKey,
                DisplayValue = i.PathOrKey,
                ItemType = i.ItemType,
                SizeBytes = i.SizeBytes,
                RequiresAdmin = i.RequiresAdmin
            }).ToList();

            var result = await _leftoverCleaner.RemoveLeftoversAsync(
                payload.AppName,
                items,
                payload.UseRecycleBin,
                CancellationToken.None);

            RemovalSummary = result;
            ShowRemovalSummary = true;
            HasScannedLeftovers = true;
            LeftoverStatusText = result.BackupFailed
                ? (result.ErrorMessage ?? "Registry backup failed — aborted.")
                : $"Elevated cleanup complete: removed {result.RegistryKeysRemoved} registry key(s) and {result.FilesRemoved} file/folder item(s).";
        }
        catch (Exception ex)
        {
            BannerMessage = $"Elevated leftover cleanup failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ClearLeftovers()
    {
        foreach (var item in LeftoverRegistryItems)
            item.PropertyChanged -= OnLeftoverSelectionChanged;
        foreach (var item in LeftoverFileItems)
            item.PropertyChanged -= OnLeftoverSelectionChanged;

        LeftoverRegistryItems.Clear();
        LeftoverFileItems.Clear();
        UpdateLeftoverSelectionCounts();
    }

    private void OnLeftoverSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LeftoverItem.IsSelected))
            UpdateLeftoverSelectionCounts();
    }

    private void UpdateLeftoverSelectionCounts()
    {
        int regCount = LeftoverRegistryItems.Count(i => i.IsSelected);
        int fileCount = LeftoverFileItems.Count(i => i.IsSelected);
        long bytes = LeftoverFileItems.Where(i => i.IsSelected).Sum(i => i.SizeBytes);
        bool needsAdmin = !ProcessHelper.IsElevated() &&
                          (LeftoverRegistryItems.Any(i => i.IsSelected && i.RequiresAdmin) ||
                           LeftoverFileItems.Any(i => i.IsSelected && i.RequiresAdmin));

        SelectedRegistryCount = regCount;
        SelectedFileCount = fileCount;
        SelectedFileBytes = bytes;
        LeftoversNeedAdmin = needsAdmin;

        OnPropertyChanged(nameof(SelectedFileSizeText));
        OnPropertyChanged(nameof(HasAnyLeftovers));
        OnPropertyChanged(nameof(CanDeleteLeftovers));
    }
}
