using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinXCleanup.Helpers;
using WinXCleanup.Models;
using WinXCleanup.ViewModels;

namespace WinXCleanup.Views;

public sealed partial class AppUninstallerView : UserControl
{
    public AppUninstallerViewModel? ViewModel
    {
        get => DataContext as AppUninstallerViewModel;
        set => DataContext = value;
    }

    public AppUninstallerView()
    {
        InitializeComponent();
    }

    private async void UninstallAppButton_Click(object sender, RoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm == null || sender is not Button btn || btn.Tag is not InstalledApp app)
            return;

        var restoreCheck = new CheckBox
        {
            Content = "Create a System Restore Point first (recommended)",
            IsChecked = ProcessHelper.IsElevated()
        };

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            Text = $"This will launch the official native uninstaller for {app.DisplayName} ({app.Publisher}). After it finishes, you can run a safe leftover scan with checkbox control.",
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(restoreCheck);

        if (!ProcessHelper.IsElevated())
        {
            panel.Children.Add(new TextBlock
            {
                Text = "Note: Creating a System Restore Point requires Administrator rights.",
                FontSize = 11.5,
                Opacity = 0.72,
                TextWrapping = TextWrapping.Wrap
            });
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = $"Uninstall {app.DisplayName}?",
            Content = panel,
            PrimaryButtonText = "Start Uninstall",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary
        };

        var res = await dialog.ShowAsync();
        if (res != ContentDialogResult.Primary)
            return;

        await vm.StartUninstallWorkflowAsync(app, restoreCheck.IsChecked == true);
    }

    private async void RemoveLeftoversButton_Click(object sender, RoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm == null || !vm.CanDeleteLeftovers) return;

        bool needsUac = vm.NeedsElevationForCheckedLeftovers();
        string modeText = vm.UseRecycleBin
            ? "Files/folders will be moved to the Recycle Bin."
            : "Files/folders will be PERMANENTLY deleted.";

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            Text = $"Remove {vm.SelectedRegistryCount} registry key(s) and {vm.SelectedFileCount} file/folder item(s) ({vm.SelectedFileSizeText})?",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(new TextBlock
        {
            Text = $"{modeText} Checked registry keys will be backed up to a timestamped .reg file in {SafetyGuard.BackupDirectory} BEFORE any deletion.",
            FontSize = 12,
            Opacity = 0.85,
            TextWrapping = TextWrapping.Wrap
        });

        if (needsUac)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "One or more selected leftovers are in HKLM or Program Files/ProgramData and require Administrator rights. Clicking 'Elevate & Remove' will show a Windows UAC prompt and continue automatically.",
                FontSize = 12,
                Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 194, 92)),
                TextWrapping = TextWrapping.Wrap
            });
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = needsUac ? "Administrator Elevation Required" : "Confirm Leftover Removal",
            Content = panel,
            PrimaryButtonText = needsUac ? "Elevate & Remove" : "Remove Selected",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary
        };

        var res = await dialog.ShowAsync();
        if (res != ContentDialogResult.Primary)
            return;

        if (needsUac)
        {
            if (vm.RequestElevationForLeftovers())
            {
                Application.Current.Exit();
            }
            return;
        }

        await vm.ExecuteLeftoverRemovalAsync();
    }

    private void OpenBackupFolderButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(SafetyGuard.BackupDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = SafetyGuard.BackupDirectory,
                UseShellExecute = true
            });
        }
        catch { }
    }

    private void SafeDepthButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel?.SetScanDepthCommand.Execute("Safe");
        UpdateDepthPillStyles(isSafe: true);
    }

    private void ModerateDepthButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel?.SetScanDepthCommand.Execute("Moderate");
        UpdateDepthPillStyles(isSafe: false);
    }

    private void UpdateDepthPillStyles(bool isSafe)
    {
        Microsoft.UI.Xaml.Media.Brush? activeBg = null;
        Microsoft.UI.Xaml.Media.Brush? activeBorder = null;
        Microsoft.UI.Xaml.Media.Brush? activeFg = null;
        Microsoft.UI.Xaml.Media.Brush? inactiveFg = null;
        var transparent = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);

        string dictKey = ActualTheme == ElementTheme.Light ? "Light" : "Dark";
        foreach (var dict in Application.Current.Resources.MergedDictionaries)
        {
            if (dict.ThemeDictionaries.TryGetValue(dictKey, out var obj) && obj is ResourceDictionary themeDict)
            {
                if (themeDict.ContainsKey("SegmentedActiveBrush"))
                {
                    activeBg = themeDict["SegmentedActiveBrush"] as Microsoft.UI.Xaml.Media.Brush;
                    activeBorder = themeDict["SegmentedActiveBorder"] as Microsoft.UI.Xaml.Media.Brush;
                    activeFg = themeDict["SegmentedActiveText"] as Microsoft.UI.Xaml.Media.Brush;
                    inactiveFg = themeDict["SegmentedInactiveText"] as Microsoft.UI.Xaml.Media.Brush;
                    break;
                }
            }
        }

        SafeDepthButton.Background = isSafe ? activeBg : transparent;
        SafeDepthButton.BorderBrush = isSafe ? activeBorder : transparent;
        if (activeFg != null && inactiveFg != null)
            SafeDepthButton.Foreground = isSafe ? activeFg : inactiveFg;

        ModerateDepthButton.Background = !isSafe ? activeBg : transparent;
        ModerateDepthButton.BorderBrush = !isSafe ? activeBorder : transparent;
        if (activeFg != null && inactiveFg != null)
            ModerateDepthButton.Foreground = !isSafe ? activeFg : inactiveFg;
    }
}
