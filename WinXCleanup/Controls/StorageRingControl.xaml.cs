using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.UI;
using WinXCleanup.Helpers;

namespace WinXCleanup.Controls;

public sealed partial class StorageRingControl : UserControl
{
    private const double CenterX = 88;
    private const double CenterY = 88;
    private const double Radius = 78;

    public static readonly DependencyProperty UsedPercentageProperty =
        DependencyProperty.Register(
            nameof(UsedPercentage),
            typeof(double),
            typeof(StorageRingControl),
            new PropertyMetadata(0.0, OnTelemetryChanged));

    public static readonly DependencyProperty FreeBytesProperty =
        DependencyProperty.Register(
            nameof(FreeBytes),
            typeof(long),
            typeof(StorageRingControl),
            new PropertyMetadata(0L, OnTelemetryChanged));

    public static readonly DependencyProperty DriveLabelProperty =
        DependencyProperty.Register(
            nameof(DriveLabel),
            typeof(string),
            typeof(StorageRingControl),
            new PropertyMetadata("DRIVE C:", OnTelemetryChanged));

    public double UsedPercentage
    {
        get => (double)GetValue(UsedPercentageProperty);
        set => SetValue(UsedPercentageProperty, value);
    }

    public long FreeBytes
    {
        get => (long)GetValue(FreeBytesProperty);
        set => SetValue(FreeBytesProperty, value);
    }

    public string DriveLabel
    {
        get => (string)GetValue(DriveLabelProperty);
        set => SetValue(DriveLabelProperty, value);
    }

    public StorageRingControl()
    {
        InitializeComponent();
        UpdateVisuals();
    }

    private static void OnTelemetryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is StorageRingControl ring)
            ring.UpdateVisuals();
    }

    private void UpdateVisuals()
    {
        double pct = Math.Clamp(UsedPercentage, 0, 100);
        DriveLabelText.Text = string.IsNullOrWhiteSpace(DriveLabel) ? "DRIVE C:" : DriveLabel.ToUpperInvariant();
        PercentText.Text = $"{pct:0}%";
        FreeText.Text = FreeBytes > 0 ? $"{ByteFormatter.FormatShort(FreeBytes)} free" : "— free";

        // Dynamic health gradient (blue/violet -> amber/red when nearly full)
        if (pct >= 90)
        {
            UsedGradStart.Color = Color.FromArgb(255, 255, 69, 58);
            UsedGradEnd.Color = Color.FromArgb(255, 255, 159, 10);
        }
        else if (pct >= 75)
        {
            UsedGradStart.Color = Color.FromArgb(255, 255, 159, 10);
            UsedGradEnd.Color = Color.FromArgb(255, 255, 55, 95);
        }
        else
        {
            UsedGradStart.Color = Color.FromArgb(255, 10, 132, 255);
            UsedGradEnd.Color = Color.FromArgb(255, 125, 95, 255);
        }

        // Clamp just below 360 so PathFigure arc doesn't collapse
        double angleDeg = pct <= 0.1 ? 0.1 : Math.Min(pct * 3.6, 359.8);
        double startRad = -Math.PI / 2.0;
        double endRad = startRad + angleDeg * Math.PI / 180.0;

        var startPt = new Point(
            CenterX + Radius * Math.Cos(startRad),
            CenterY + Radius * Math.Sin(startRad));
        var endPt = new Point(
            CenterX + Radius * Math.Cos(endRad),
            CenterY + Radius * Math.Sin(endRad));

        UsedFigure.StartPoint = startPt;
        UsedArc.Point = endPt;
        UsedArc.IsLargeArc = angleDeg > 180.0;
        UsedArcPath.Visibility = pct > 0.2 ? Visibility.Visible : Visibility.Collapsed;
    }
}
