namespace WinXCleanup.Models;

public sealed class UpdateInfo
{
    public string TagName { get; init; } = string.Empty;
    public Version Version { get; init; } = new(0, 0, 0);
    public string ReleaseUrl { get; init; } = string.Empty;
    public string DownloadUrl { get; init; } = string.Empty;
    public string AssetName { get; init; } = string.Empty;
    public string ChecksumUrl { get; init; } = string.Empty;
    public long AssetSizeBytes { get; init; }
    public string ReleaseNotes { get; init; } = string.Empty;
    public DateTimeOffset? PublishedAt { get; init; }
    public string VersionText => $"v{Version.Major}.{Version.Minor}.{Math.Max(0, Version.Build)}";
}

public sealed class UpdateCheckResult
{
    public bool Success { get; init; }
    public bool IsUpdateAvailable { get; init; }
    public UpdateInfo? Update { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed class UpdateDownloadResult
{
    public bool Success { get; init; }
    public string? StagedExePath { get; init; }
    public string? StagingDirectory { get; init; }
    public string? VerifiedSha256 { get; init; }
    public string? ErrorMessage { get; init; }
}
