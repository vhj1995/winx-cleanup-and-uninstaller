using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinXCleanup.Helpers;
using WinXCleanup.Models;
using WinXCleanup.Services;

namespace WinXCleanup.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    public const string FullAppTitle = "WinX Cleanup Free - Disc Cleaner with Uninstaller";

    private readonly ISettingsService _settingsService;
    public IUpdateService UpdateService { get; }

    public DiskCleanerViewModel DiskCleaner { get; }
    public AppUninstallerViewModel AppUninstaller { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDiskCleanerActive))]
    [NotifyPropertyChangedFor(nameof(IsAppUninstallerActive))]
    private int _selectedTabIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLiquidGlassStyle))]
    [NotifyPropertyChangedFor(nameof(IsModernFluentStyle))]
    private AppVisualStyle _visualStyle = AppVisualStyle.LiquidGlass;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSystemColorMode))]
    [NotifyPropertyChangedFor(nameof(IsLightColorMode))]
    [NotifyPropertyChangedFor(nameof(IsDarkColorMode))]
    private AppColorMode _colorMode = AppColorMode.System;

    [ObservableProperty]
    private bool _autoCheckUpdates = true;

    [ObservableProperty]
    private bool _isCheckingForUpdates;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdateAvailable))]
    [NotifyPropertyChangedFor(nameof(UpdatePillText))]
    private UpdateInfo? _availableUpdate;

    [ObservableProperty]
    private string _updateStatusText = string.Empty;

    [ObservableProperty]
    private string? _postUpdateBannerMessage;

    public bool IsDiskCleanerActive => SelectedTabIndex == 0;
    public bool IsAppUninstallerActive => SelectedTabIndex == 1;
    public bool IsElevated => ProcessHelper.IsElevated();
    public string PrivilegeLabel => IsElevated ? "Admin" : "Standard User";
    public string CurrentVersionText => UpdateService.CurrentVersionText;

    public bool IsLiquidGlassStyle => VisualStyle == AppVisualStyle.LiquidGlass;
    public bool IsModernFluentStyle => VisualStyle == AppVisualStyle.ModernFluent;
    public bool IsSystemColorMode => ColorMode == AppColorMode.System;
    public bool IsLightColorMode => ColorMode == AppColorMode.Light;
    public bool IsDarkColorMode => ColorMode == AppColorMode.Dark;

    public bool HasUpdateAvailable => AvailableUpdate != null;
    public string UpdatePillText => AvailableUpdate != null
        ? $"Update Available ({AvailableUpdate.VersionText})"
        : string.Empty;

    public event Action<AppVisualStyle, AppColorMode>? ThemeSettingsChanged;

    public MainViewModel(
        DiskCleanerViewModel diskCleaner,
        AppUninstallerViewModel appUninstaller,
        ISettingsService settingsService,
        IUpdateService updateService)
    {
        DiskCleaner = diskCleaner;
        AppUninstaller = appUninstaller;
        _settingsService = settingsService;
        UpdateService = updateService;

        VisualStyle = settingsService.Current.VisualStyle;
        ColorMode = settingsService.Current.ColorMode;
        AutoCheckUpdates = settingsService.Current.AutoCheckUpdates;
        UpdateStatusText = $"Current version: {CurrentVersionText}";
    }

    partial void OnAutoCheckUpdatesChanged(bool value)
    {
        _settingsService.Current.AutoCheckUpdates = value;
        _settingsService.Save();
    }

    [RelayCommand]
    private void SelectTab(string indexStr)
    {
        if (int.TryParse(indexStr, out int index))
        {
            SelectedTabIndex = index;
            if (index == 1 && !AppUninstaller.HasLoadedOnce && !AppUninstaller.IsLoading)
            {
                _ = AppUninstaller.LoadAppsCommand.ExecuteAsync(null);
            }
        }
    }

    public void SetVisualStyle(AppVisualStyle style)
    {
        if (VisualStyle == style) return;
        VisualStyle = style;
        _settingsService.Current.VisualStyle = style;
        _settingsService.Save();
        ThemeSettingsChanged?.Invoke(VisualStyle, ColorMode);
    }

    public void SetColorMode(AppColorMode mode)
    {
        if (ColorMode == mode) return;
        ColorMode = mode;
        _settingsService.Current.ColorMode = mode;
        _settingsService.Save();
        ThemeSettingsChanged?.Invoke(VisualStyle, ColorMode);
    }

    public async Task CheckForUpdatesAsync(bool silentOnError)
    {
        if (IsCheckingForUpdates) return;

        IsCheckingForUpdates = true;
        if (!silentOnError)
        {
            UpdateStatusText = "Checking GitHub Releases...";
        }

        try
        {
            var result = await UpdateService.CheckForUpdatesAsync();
            if (result.Success && result.IsUpdateAvailable && result.Update != null)
            {
                AvailableUpdate = result.Update;
                UpdateStatusText = $"New version {result.Update.VersionText} is available!";
            }
            else if (result.Success)
            {
                AvailableUpdate = null;
                UpdateStatusText = $"You're up to date ({CurrentVersionText}).";
            }
            else if (!silentOnError)
            {
                UpdateStatusText = result.ErrorMessage ?? "Could not check for updates.";
            }
        }
        catch
        {
            if (!silentOnError)
                UpdateStatusText = "Could not reach GitHub.";
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    [RelayCommand]
    private void DismissPostUpdateBanner()
    {
        PostUpdateBannerMessage = null;
    }

    public void ShowPostUpdateBanner()
    {
        PostUpdateBannerMessage = $"Updated to {CurrentVersionText} — all settings and backups preserved.";
    }
}
