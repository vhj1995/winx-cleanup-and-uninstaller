using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using WinXCleanup.Helpers;
using WinXCleanup.Models;

namespace WinXCleanup.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        bool flag = value is bool b && b;
        if (Invert) flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        bool flag = value is Visibility v && v == Visibility.Visible;
        return Invert ? !flag : flag;
    }
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is bool b ? !b : true;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        value is bool b ? !b : false;
}

public sealed class BytesToStringConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is long bytes ? ByteFormatter.Format(bytes) : "0 B";

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class HexToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is string hex && hex.StartsWith('#'))
        {
            string h = hex[1..];
            try
            {
                if (h.Length == 6)
                {
                    byte r = System.Convert.ToByte(h[0..2], 16);
                    byte g = System.Convert.ToByte(h[2..4], 16);
                    byte b = System.Convert.ToByte(h[4..6], 16);
                    return new SolidColorBrush(Color.FromArgb(255, r, g, b));
                }
                if (h.Length == 8)
                {
                    byte a = System.Convert.ToByte(h[0..2], 16);
                    byte r = System.Convert.ToByte(h[2..4], 16);
                    byte g = System.Convert.ToByte(h[4..6], 16);
                    byte b = System.Convert.ToByte(h[6..8], 16);
                    return new SolidColorBrush(Color.FromArgb(a, r, g, b));
                }
            }
            catch { }
        }
        return new SolidColorBrush(Color.FromArgb(255, 10, 132, 255));
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class HexToSoftBgBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is string hex && hex.StartsWith('#') && hex.Length == 7)
        {
            try
            {
                byte r = System.Convert.ToByte(hex[1..3], 16);
                byte g = System.Convert.ToByte(hex[3..5], 16);
                byte b = System.Convert.ToByte(hex[5..7], 16);
                return new SolidColorBrush(Color.FromArgb(40, r, g, b));
            }
            catch { }
        }
        return new SolidColorBrush(Color.FromArgb(40, 10, 132, 255));
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class ConfidenceToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is LeftoverConfidence c)
        {
            return c == LeftoverConfidence.High
                ? new SolidColorBrush(Color.FromArgb(255, 48, 209, 88))
                : new SolidColorBrush(Color.FromArgb(255, 255, 159, 10));
        }
        return new SolidColorBrush(Colors.Gray);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class NullOrEmptyToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        bool hasContent = value switch
        {
            null => false,
            string s => !string.IsNullOrWhiteSpace(s),
            _ => true
        };
        if (Invert) hasContent = !hasContent;
        return hasContent ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed class ExpandToChevronConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is bool expanded && expanded ? "\uE70E" : "\uE70D";

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
