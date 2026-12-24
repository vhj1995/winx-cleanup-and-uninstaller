using System.Globalization;

namespace WinXCleanup.Helpers;

public static class ByteFormatter
{
    private const double KB = 1024.0;
    private const double MB = KB * 1024.0;
    private const double GB = MB * 1024.0;
    private const double TB = GB * 1024.0;

    public static string Format(long bytes)
    {
        if (bytes <= 0) return "0 B";
        if (bytes < KB) return $"{bytes} B";
        if (bytes < MB) return $"{(bytes / KB).ToString("0.0", CultureInfo.InvariantCulture)} KB";
        if (bytes < GB) return $"{(bytes / MB).ToString("0.0", CultureInfo.InvariantCulture)} MB";
        if (bytes < TB) return $"{(bytes / GB).ToString("0.00", CultureInfo.InvariantCulture)} GB";
        return $"{(bytes / TB).ToString("0.00", CultureInfo.InvariantCulture)} TB";
    }

    public static string FormatShort(long bytes)
    {
        if (bytes <= 0) return "0 MB";
        if (bytes < MB) return $"{(bytes / KB).ToString("0", CultureInfo.InvariantCulture)} KB";
        if (bytes < GB) return $"{(bytes / MB).ToString("0.0", CultureInfo.InvariantCulture)} MB";
        return $"{(bytes / GB).ToString("0.00", CultureInfo.InvariantCulture)} GB";
    }

    public static string FormatKilobytes(long kb)
    {
        if (kb <= 0) return "—";
        return Format(kb * 1024L);
    }
}
