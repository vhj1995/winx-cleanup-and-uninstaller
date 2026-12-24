using WinXCleanup.Helpers;

namespace WinXCleanup.Models;

public sealed class DriveTelemetry
{
    public string DriveName { get; init; } = "C:\\";
    public string VolumeLabel { get; init; } = "Local Disk";
    public long TotalBytes { get; init; }
    public long FreeBytes { get; init; }
    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
    public double UsedPercentage => TotalBytes > 0 ? Math.Clamp((double)UsedBytes / TotalBytes * 100.0, 0, 100) : 0;

    public string TotalText => ByteFormatter.Format(TotalBytes);
    public string FreeText => ByteFormatter.Format(FreeBytes);
    public string UsedText => ByteFormatter.Format(UsedBytes);
    public string UsedPercentText => $"{UsedPercentage:0}%";
    public string DisplayTitle => string.IsNullOrWhiteSpace(VolumeLabel) ? $"Drive {DriveName}" : $"{VolumeLabel} ({DriveName.TrimEnd('\\')})";
}

public sealed class ScanProgressInfo
{
    public string CurrentCategory { get; init; } = string.Empty;
    public int CompletedCategories { get; init; }
    public int TotalCategories { get; init; }
    public long TotalBytesFound { get; init; }
    public int TotalItemsFound { get; init; }
    public double PercentComplete => TotalCategories > 0 ? (double)CompletedCategories / TotalCategories * 100.0 : 0;
}

public sealed class CleanupProgressInfo
{
    public string CurrentCategory { get; init; } = string.Empty;
    public string CurrentAction { get; init; } = string.Empty;
    public int CompletedCategories { get; init; }
    public int TotalCategories { get; init; }
    public long BytesFreedSoFar { get; init; }
    public int FilesDeletedSoFar { get; init; }
    public int FilesSkippedSoFar { get; init; }
    public double PercentComplete => TotalCategories > 0 ? (double)CompletedCategories / TotalCategories * 100.0 : 0;
}

public sealed class CleanupResult
{
    public long BytesFreed { get; init; }
    public int FilesDeleted { get; init; }
    public int FilesSkipped { get; init; }
    public TimeSpan Duration { get; init; }
    public bool WasCancelled { get; init; }
    public bool WasElevated { get; init; }
    public List<string> SkippedLog { get; init; } = [];
    public List<string> CategoriesCleaned { get; init; } = [];

    public string SpaceFreedText => ByteFormatter.Format(BytesFreed);
    public string DurationText => Duration.TotalSeconds < 1
        ? $"{Duration.TotalMilliseconds:0} ms"
        : $"{Duration.TotalSeconds:0.0} s";
    public bool HasSkipped => SkippedLog.Count > 0;
}
