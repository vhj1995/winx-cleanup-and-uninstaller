using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinXCleanup.Helpers;
using WinXCleanup.Models;

namespace WinXCleanup.Views;

public sealed partial class FilePreviewDialog : ContentDialog
{
    private readonly List<ScannedFileEntry> _entries;
    private readonly List<PreviewFileRow> _allRows;
    private readonly Dictionary<ScannedFileEntry, bool> _originalSelection;
    private List<PreviewFileRow> _visibleRows = [];
    private DispatcherTimer? _searchTimer;
    private bool _applied;

    public bool ChangesApplied => _applied;

    public FilePreviewDialog(string title, IEnumerable<ScannedFileEntry> entries, ElementTheme theme, XamlRoot xamlRoot)
    {
        InitializeComponent();

        Title = title;
        XamlRoot = xamlRoot;
        RequestedTheme = theme;

        // Clamp dialog dimensions cleanly to the current window bounds while keeping finite height for virtualization
        double maxW = Math.Max(680, xamlRoot.Size.Width - 100);
        double maxH = Math.Max(360, xamlRoot.Size.Height - 210);
        DialogRoot.Width = Math.Min(920, maxW);
        DialogRoot.Height = Math.Min(540, maxH);

        _entries = entries.ToList();
        _originalSelection = new Dictionary<ScannedFileEntry, bool>(_entries.Count);
        _allRows = new List<PreviewFileRow>(_entries.Count);

        foreach (var entry in _entries)
        {
            _originalSelection[entry] = entry.IsSelected;
            _allRows.Add(new PreviewFileRow(entry));
        }

        PrimaryButtonClick += OnPrimaryButtonClick;
        Closed += OnDialogClosed;

        ApplyFilterAndSort();
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        _applied = true;
    }

    private void OnDialogClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        _searchTimer?.Stop();

        if (!_applied)
        {
            // Revert uncommitted checkbox toggles if user cancelled
            foreach (var (entry, wasSelected) in _originalSelection)
            {
                entry.IsSelected = wasSelected;
            }
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // Short debounce keeps filtering snappy on 10,000+ item lists
        if (_searchTimer == null)
        {
            _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _searchTimer.Tick += (_, _) =>
            {
                _searchTimer.Stop();
                ApplyFilterAndSort();
            };
        }

        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void SortCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FilesListView == null) return;
        ApplyFilterAndSort();
    }

    private void ApplyFilterAndSort()
    {
        string query = SearchBox?.Text?.Trim() ?? string.Empty;

        IEnumerable<PreviewFileRow> filtered = _allRows;
        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(r =>
                r.FileName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                r.FullPath.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        int sortIndex = SortCombo?.SelectedIndex ?? 0;
        filtered = sortIndex switch
        {
            1 => filtered.OrderBy(r => r.FileName, StringComparer.OrdinalIgnoreCase),
            2 => filtered.OrderByDescending(r => r.LastModifiedUtc),
            _ => filtered.OrderByDescending(r => r.SizeBytes)
        };

        _visibleRows = filtered.ToList();
        FilesListView.ItemsSource = _visibleRows;
        EmptyFilterText.Visibility = _visibleRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        UpdateFooter();
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _visibleRows)
            row.IsSelected = true;

        UpdateFooter();
    }

    private void DeselectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _visibleRows)
            row.IsSelected = false;

        UpdateFooter();
    }

    private void RowCheckBox_Click(object sender, RoutedEventArgs e)
    {
        UpdateFooter();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string fullPath || string.IsNullOrWhiteSpace(fullPath))
            return;

        try
        {
            if (File.Exists(fullPath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{fullPath}\"",
                    UseShellExecute = true
                });
            }
            else
            {
                string? dir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"\"{dir}\"",
                        UseShellExecute = true
                    });
                }
            }
        }
        catch
        {
            // Ignore explorer launch errors
        }
    }

    private void UpdateFooter()
    {
        int totalCount = _allRows.Count;
        int selectedCount = 0;
        long selectedBytes = 0;

        foreach (var row in _allRows)
        {
            if (row.Entry.IsSelected)
            {
                selectedCount++;
                selectedBytes += row.Entry.SizeBytes;
            }
        }

        FooterSummaryText.Text = $"{selectedCount:N0} of {totalCount:N0} files selected ({ByteFormatter.Format(selectedBytes)})";
        FilterCountText.Text = _visibleRows.Count < totalCount
            ? $"Showing {_visibleRows.Count:N0} filtered"
            : string.Empty;
    }
}
