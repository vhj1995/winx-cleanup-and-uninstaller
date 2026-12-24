using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;
using WinXCleanup.Helpers;
using WinXCleanup.Models;
using WinXCleanup.ViewModels;

namespace WinXCleanup;

public sealed partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly UacArgs _startupArgs;
    private bool _syncingTabSelection;
    private bool _syncingThemeControls;
    private bool _isInitialized;
    private AppVisualStyle _activeStyle = AppVisualStyle.LiquidGlass;

    public MainWindow(MainViewModel viewModel, UacArgs startupArgs)
    {
        _viewModel = viewModel;
        _startupArgs = startupArgs;

        InitializeComponent();

        Title = MainViewModel.FullAppTitle;
        RootGrid.DataContext = _viewModel;

        DiskCleanerTabView.ViewModel = _viewModel.DiskCleaner;
        AppUninstallerTabView.ViewModel = _viewModel.AppUninstaller;

        _viewModel.DiskCleaner.AttachDispatcher(DispatcherQueue);
        _viewModel.AppUninstaller.AttachDispatcher(DispatcherQueue);
        _viewModel.ThemeSettingsChanged += OnThemeSettingsChanged;

        RootGrid.ActualThemeChanged += OnRootActualThemeChanged;

        ConfigureWindowChrome();
        SyncSettingsControls();
        ApplyVisualStyleAndTheme(_viewModel.VisualStyle, _viewModel.ColorMode, forceDictionaryReload: _viewModel.VisualStyle != AppVisualStyle.LiquidGlass);

        // Enforce strictly mutually exclusive tab visibility from frame 0
        _isInitialized = true;
        SetActiveTab(0);

        if (_startupArgs.IsPostUpdate)
        {
            _viewModel.ShowPostUpdateBanner();
        }

        // Trigger optional post-UAC auto-resume & silent background update check after load
        RootGrid.Loaded += OnRootLoaded;
    }

    private void ConfigureWindowChrome()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDragArea);

        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = AppWindow.GetFromWindowId(windowId);

            if (appWindow != null)
            {
                string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
                if (File.Exists(iconPath))
                {
                    try { appWindow.SetIcon(iconPath); } catch { }
                }

                appWindow.Resize(new SizeInt32(1160, 780));

                var displayArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary);
                if (displayArea != null)
                {
                    var work = displayArea.WorkArea;
                    int x = work.X + (work.Width - 1160) / 2;
                    int y = work.Y + (work.Height - 780) / 2;
                    appWindow.Move(new PointInt32(Math.Max(work.X, x), Math.Max(work.Y, y)));
                }

                if (AppWindowTitleBar.IsCustomizationSupported())
                {
                    appWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
                    appWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
                }
            }
        }
        catch { }
    }

    private void SyncSettingsControls()
    {
        _syncingThemeControls = true;
        try
        {
            StyleRadioButtons.SelectedIndex = _viewModel.VisualStyle == AppVisualStyle.ModernFluent ? 1 : 0;
            ColorModeCombo.SelectedIndex = _viewModel.ColorMode switch
            {
                AppColorMode.Light => 1,
                AppColorMode.Dark => 2,
                _ => 0
            };
        }
        finally
        {
            _syncingThemeControls = false;
        }
    }

    private void OnThemeSettingsChanged(AppVisualStyle style, AppColorMode mode)
    {
        bool styleChanged = style != _activeStyle;
        ApplyVisualStyleAndTheme(style, mode, forceDictionaryReload: styleChanged);
    }

    private void ApplyVisualStyleAndTheme(AppVisualStyle style, AppColorMode mode, bool forceDictionaryReload)
    {
        // 1. Swap visual style ResourceDictionary (Liquid Glass vs Modern Fluent) cleanly at runtime
        if (forceDictionaryReload)
        {
            var merged = Application.Current.Resources.MergedDictionaries;
            string targetSource = style == AppVisualStyle.ModernFluent
                ? "ms-appx:///Themes/ModernFluentTheme.xaml"
                : "ms-appx:///Themes/LiquidGlassTheme.xaml";

            for (int i = merged.Count - 1; i >= 0; i--)
            {
                var src = merged[i].Source?.OriginalString ?? string.Empty;
                if (src.Contains("LiquidGlassTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
                    src.Contains("ModernFluentTheme.xaml", StringComparison.OrdinalIgnoreCase))
                {
                    merged.RemoveAt(i);
                }
            }

            merged.Add(new ResourceDictionary { Source = new Uri(targetSource) });
        }

        _activeStyle = style;

        // 2. Toggle ambient mesh gradient layer (Liquid Glass only)
        AmbientMeshCanvas.Visibility = style == AppVisualStyle.LiquidGlass
            ? Visibility.Visible
            : Visibility.Collapsed;

        // 3. Configure native Window.SystemBackdrop with clean Win10 solid fallback
        ApplySystemBackdrop(style);

        // 4. Resolve and apply ElementTheme
        ElementTheme targetTheme = mode switch
        {
            AppColorMode.Light => ElementTheme.Light,
            AppColorMode.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        if (forceDictionaryReload)
        {
            // Force WinUI 3 to re-resolve {ThemeResource} lookups across the live visual tree without losing ViewModel state
            ElementTheme currentResolved = RootGrid.ActualTheme;
            ElementTheme bounceTheme = currentResolved == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
            RootGrid.RequestedTheme = bounceTheme;
        }

        RootGrid.RequestedTheme = targetTheme;

        bool isDark = RootGrid.ActualTheme != ElementTheme.Light;
        ApplyWin10FallbackBackground(style, isDark);
        ApplyTitleBarButtonColors(isDark);
    }

    private void ApplySystemBackdrop(AppVisualStyle style)
    {
        try
        {
            if (style == AppVisualStyle.ModernFluent)
            {
                if (Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported())
                {
                    SystemBackdrop = new MicaBackdrop
                    {
                        Kind = Microsoft.UI.Composition.SystemBackdrops.MicaKind.Base
                    };
                }
                else
                {
                    // Solid surface fallback on Windows 10
                    SystemBackdrop = null;
                }
            }
            else
            {
                if (Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController.IsSupported())
                {
                    SystemBackdrop = new DesktopAcrylicBackdrop();
                }
                else if (Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported())
                {
                    SystemBackdrop = new MicaBackdrop
                    {
                        Kind = Microsoft.UI.Composition.SystemBackdrops.MicaKind.BaseAlt
                    };
                }
                else
                {
                    SystemBackdrop = null;
                }
            }
        }
        catch
        {
            SystemBackdrop = null;
        }
    }

    private void ApplyWin10FallbackBackground(AppVisualStyle style, bool isDark)
    {
        // When SystemBackdrop is null (e.g., Windows 10 for Mica), provide a crisp solid Fluent surface
        if (SystemBackdrop == null)
        {
            RootGrid.Background = new SolidColorBrush(
                isDark
                    ? Windows.UI.Color.FromArgb(255, 32, 32, 32)
                    : Windows.UI.Color.FromArgb(255, 243, 243, 243));
        }
        else
        {
            RootGrid.Background = null;
        }
    }

    private void OnRootActualThemeChanged(FrameworkElement sender, object args)
    {
        bool isDark = RootGrid.ActualTheme != ElementTheme.Light;
        ApplyWin10FallbackBackground(_activeStyle, isDark);
        ApplyTitleBarButtonColors(isDark);
    }

    private void ApplyTitleBarButtonColors(bool isDark)
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
            var appWindow = AppWindow.GetFromWindowId(windowId);
            if (appWindow != null && AppWindowTitleBar.IsCustomizationSupported())
            {
                appWindow.TitleBar.ButtonForegroundColor = isDark ? Colors.White : Colors.Black;
                appWindow.TitleBar.ButtonInactiveForegroundColor = isDark
                    ? Windows.UI.Color.FromArgb(140, 255, 255, 255)
                    : Windows.UI.Color.FromArgb(140, 0, 0, 0);
            }
        }
        catch { }
    }

    private void StyleRadioButtons_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || _syncingThemeControls) return;
        var style = StyleRadioButtons.SelectedIndex == 1
            ? AppVisualStyle.ModernFluent
            : AppVisualStyle.LiquidGlass;
        _viewModel.SetVisualStyle(style);
    }

    private void ColorModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || _syncingThemeControls) return;
        var mode = ColorModeCombo.SelectedIndex switch
        {
            1 => AppColorMode.Light,
            2 => AppColorMode.Dark,
            _ => AppColorMode.System
        };
        _viewModel.SetColorMode(mode);
    }

    private async void CheckForUpdatesButton_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.CheckForUpdatesAsync(silentOnError: false);
    }

    private async void UpdateAvailableButton_Click(object sender, RoutedEventArgs e)
    {
        var update = _viewModel.AvailableUpdate;
        if (update == null) return;

        SettingsFlyout?.Hide();
        await ShowUpdateDialogAsync(update);
    }

    private async Task ShowUpdateDialogAsync(UpdateInfo update)
    {
        var body = new StackPanel { Spacing = 12, MinWidth = 440, MaxWidth = 520 };

        body.Children.Add(new TextBlock
        {
            Text = $"A new portable release ({update.VersionText}) is available. You are currently on {_viewModel.CurrentVersionText}.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13
        });

        if (update.AssetSizeBytes > 0)
        {
            body.Children.Add(new TextBlock
            {
                Text = $"Package: {update.AssetName} ({ByteFormatter.Format(update.AssetSizeBytes)}) • SHA-256 verified in %TEMP%",
                FontSize = 11.5,
                Opacity = 0.78,
                TextWrapping = TextWrapping.Wrap
            });
        }

        if (!string.IsNullOrWhiteSpace(update.ReleaseNotes))
        {
            body.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12),
                MaxHeight = 220,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(24, 128, 128, 128)),
                Child = new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = new TextBlock
                    {
                        Text = update.ReleaseNotes.Trim(),
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap
                    }
                }
            });
        }

        var progressBar = new ProgressBar { Maximum = 100, Value = 0, Height = 6, Visibility = Visibility.Collapsed };
        var progressLabel = new TextBlock { FontSize = 12, Opacity = 0.85, Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
        body.Children.Add(progressBar);
        body.Children.Add(progressLabel);

        using var cts = new CancellationTokenSource();

        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.ActualTheme,
            Title = $"Update Available — {update.VersionText}",
            Content = body,
            PrimaryButtonText = "Download & Install",
            CloseButtonText = "Later",
            DefaultButton = ContentDialogButton.Primary
        };

        bool installing = false;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            if (installing)
            {
                args.Cancel = true;
                return;
            }

            args.Cancel = true;
            installing = true;
            var deferral = args.GetDeferral();
            bool deferralCompleted = false;
            void CompleteOnce()
            {
                if (!deferralCompleted)
                {
                    deferralCompleted = true;
                    deferral.Complete();
                }
            }

            try
            {
                dialog.IsPrimaryButtonEnabled = false;
                dialog.CloseButtonText = "Cancel";
                progressBar.Visibility = Visibility.Visible;
                progressLabel.Visibility = Visibility.Visible;
                progressLabel.Text = "Downloading update to %TEMP%...";

                var progress = new Progress<double>(pct =>
                {
                    progressBar.Value = pct;
                    progressLabel.Text = pct < 100
                        ? $"Downloading into %TEMP%... {pct:0}%"
                        : "Verifying SHA-256 checksum...";
                });

                var dlResult = await _viewModel.UpdateService.DownloadAndVerifyAsync(update, progress, cts.Token);
                if (!dlResult.Success || string.IsNullOrEmpty(dlResult.StagedExePath) || string.IsNullOrEmpty(dlResult.StagingDirectory))
                {
                    progressLabel.Text = dlResult.ErrorMessage ?? "Update failed.";
                    dialog.IsPrimaryButtonEnabled = true;
                    dialog.CloseButtonText = "Close";
                    installing = false;
                    return;
                }

                progressLabel.Text = "Checksum verified! Launching updater and restarting...";
                if (_viewModel.UpdateService.LaunchDetachedUpdater(dlResult.StagedExePath, dlResult.StagingDirectory, out string? launchErr))
                {
                    CompleteOnce();
                    dialog.Hide();
                    Application.Current.Exit();
                    return;
                }

                _viewModel.UpdateService.CleanupStagingDirectory(dlResult.StagingDirectory);
                progressLabel.Text = $"Could not start updater: {launchErr}";
                dialog.IsPrimaryButtonEnabled = true;
                dialog.CloseButtonText = "Close";
                installing = false;
            }
            finally
            {
                CompleteOnce();
            }
        };

        dialog.CloseButtonClick += (_, _) =>
        {
            if (installing)
                cts.Cancel();
        };

        await dialog.ShowAsync();
    }

    private async void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        RootGrid.Loaded -= OnRootLoaded;

        if (_startupArgs.Action == StartupAction.CleanCategories && _startupArgs.CategoryIds.Count > 0)
        {
            SetActiveTab(0);
            await _viewModel.DiskCleaner.ResumeElevatedCleanupAsync(_startupArgs.CategoryIds);
        }
        else if (_startupArgs.Action == StartupAction.CleanLeftovers && !string.IsNullOrWhiteSpace(_startupArgs.LeftoverPayloadPath))
        {
            SetActiveTab(1);
            await _viewModel.AppUninstaller.ResumeElevatedLeftoverRemovalAsync(_startupArgs.LeftoverPayloadPath);
        }

        // Silent background update check once on startup (if enabled in Settings)
        if (_viewModel.AutoCheckUpdates)
        {
            _ = _viewModel.CheckForUpdatesAsync(silentOnError: true);
        }
    }

    private void TabSegmented_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || _syncingTabSelection || TabSegmented == null)
            return;

        int index = TabSegmented.SelectedIndex;
        if (index is 0 or 1)
        {
            SetActiveTab(index);
        }
    }

    private void SetActiveTab(int index)
    {
        _syncingTabSelection = true;
        try
        {
            if (TabSegmented != null && TabSegmented.SelectedIndex != index)
            {
                TabSegmented.SelectedIndex = index;
            }
        }
        finally
        {
            _syncingTabSelection = false;
        }

        _viewModel.SelectTabCommand.Execute(index.ToString());

        // Strict mutually exclusive visibility — never Opacity="0"
        if (DiskCleanerHost != null && AppUninstallerHost != null)
        {
            DiskCleanerHost.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
            AppUninstallerHost.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
