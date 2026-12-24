using WinXCleanup.Models;

namespace WinXCleanup.Services;

public interface IDriveTelemetryService
{
    DriveTelemetry GetSystemDriveTelemetry();
}

public sealed class DriveTelemetryService : IDriveTelemetryService
{
    public DriveTelemetry GetSystemDriveTelemetry()
    {
        try
        {
            string sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var drive = new DriveInfo(sysRoot);
            if (drive.IsReady)
            {
                return new DriveTelemetry
                {
                    DriveName = drive.Name,
                    VolumeLabel = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Windows" : drive.VolumeLabel,
                    TotalBytes = drive.TotalSize,
                    FreeBytes = drive.AvailableFreeSpace
                };
            }
        }
        catch
        {
            // Fallback gracefully if drive query fails
        }

        return new DriveTelemetry
        {
            DriveName = "C:\\",
            VolumeLabel = "Local Disk",
            TotalBytes = 0,
            FreeBytes = 0
        };
    }
}
