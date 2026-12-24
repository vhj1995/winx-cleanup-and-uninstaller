using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinXCleanup.Models;
using WinXCleanup.ViewModels;

namespace WinXCleanup.Views;

public sealed partial class DiskCleanerView : UserControl
{
    public DiskCleanerViewModel? ViewModel
    {
        get => DataContext as DiskCleanerViewModel;
        set => DataContext = value;
    }

    public DiskCleanerView()
    {
        InitializeComponent();
    }

    private void ToggleExpandButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is CleanerCategory cat)
        {
            cat.IsExpanded = !cat.IsExpanded;
        }
    }

    private void ToggleBrowserExpand_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is BrowserCacheGroup group)
        {
            group.IsExpanded = !group.IsExpanded;
        }
    }

    private async void ViewCategoryButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not CleanerCategory cat || ViewModel == null)
            return;

        var entries = cat.SubItems
            .Where(s => s.Kind != CleanerSubItemKind.RecycleBin)
            .SelectMany(s => s.DiscoveredFiles)
            .ToList();

        if (entries.Count == 0)
            return;

        var dialog = new FilePreviewDialog(cat.Name, entries, ActualTheme, XamlRoot);
        await dialog.ShowAsync();

        if (dialog.ChangesApplied)
        {
            ViewModel.ApplyPreviewChanges(cat);
        }
    }

    private async void ViewBrowserButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not BrowserCacheGroup group || ViewModel == null)
            return;

        var entries = group.SubItems.SelectMany(s => s.DiscoveredFiles).ToList();
        if (entries.Count == 0)
            return;

        var dialog = new FilePreviewDialog($"{group.BrowserName} Cache Files", entries, ActualTheme, XamlRoot);
        await dialog.ShowAsync();

        if (dialog.ChangesApplied)
        {
            ViewModel.ApplyPreviewChanges(group);
        }
    }

    private async void ViewSubItemButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not CleanerSubItem sub || ViewModel == null)
            return;

        if (sub.DiscoveredFiles.Count == 0)
            return;

        var dialog = new FilePreviewDialog(sub.DisplayName, sub.DiscoveredFiles, ActualTheme, XamlRoot);
        await dialog.ShowAsync();

        if (dialog.ChangesApplied)
        {
            var parent = ViewModel.FindParentCategory(sub);
            ViewModel.ApplyPreviewChanges(sub, parent);
        }
    }

    private async void CleanSelectedButton_Click(object sender, RoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm == null || !vm.CanClean) return;

        bool needsUac = vm.NeedsElevationForSelected();
        var selectedNames = vm.GetSelectedCategories().Select(c => $"• {c.Name} ({c.SizeText})").ToList();

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock
        {
            Text = $"WinX Cleanup Free will permanently clean approximately {vm.SelectedJunkText} across {selectedNames.Count} selected category(ies).",
            TextWrapping = TextWrapping.Wrap
        });

        var listText = new TextBlock
        {
            Text = string.Join("\n", selectedNames),
            FontSize = 12,
            Opacity = 0.85,
            TextWrapping = TextWrapping.Wrap
        };
        body.Children.Add(listText);

        body.Children.Add(new TextBlock
        {
            Text = "Safety guarantee: Browser cookies, passwords, history, Windows Registry, and active locked files are never touched.",
            FontSize = 12,
            Opacity = 0.72,
            TextWrapping = TextWrapping.Wrap
        });

        if (needsUac)
        {
            body.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(40, 255, 159, 10)),
                Child = new TextBlock
                {
                    Text = "One or more selected categories require Administrator rights. Clicking 'Elevate & Clean' will relaunch with a Windows UAC prompt and resume automatically.",
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = needsUac ? "Administrator Elevation Required" : "Confirm Safe Cleanup",
            Content = body,
            PrimaryButtonText = needsUac ? "Elevate & Clean" : "Clean Now",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary)
            return;

        if (needsUac)
        {
            if (vm.RequestElevationAndRelaunch())
            {
                Application.Current.Exit();
            }
            return;
        }

        await vm.ExecuteCleanAsync();
    }
}
