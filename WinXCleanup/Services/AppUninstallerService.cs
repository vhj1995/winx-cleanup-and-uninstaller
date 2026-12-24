using System.Diagnostics;
using System.Text.RegularExpressions;
using WinXCleanup.Helpers;
using WinXCleanup.Models;

namespace WinXCleanup.Services;

public sealed class UninstallRunResult
{
    public bool Launched { get; init; }
    public bool RestorePointCreated { get; init; }
    public string RestorePointMessage { get; init; } = string.Empty;
    public int ExitCode { get; init; }
    public string? ErrorMessage { get; init; }
}

public interface IAppUninstallerService
{
    Task<UninstallRunResult> RunNativeUninstallerAsync(
        InstalledApp app,
        bool createRestorePoint,
        IProgress<string>? statusProgress,
        CancellationToken cancellationToken);
}

public sealed partial class AppUninstallerService : IAppUninstallerService
{
    [GeneratedRegex(@"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}")]
    private static partial Regex GuidRegex();

    public async Task<UninstallRunResult> RunNativeUninstallerAsync(
        InstalledApp app,
        bool createRestorePoint,
        IProgress<string>? statusProgress,
        CancellationToken cancellationToken)
    {
        bool rpCreated = false;
        string rpMessage = string.Empty;

        if (createRestorePoint)
        {
            statusProgress?.Report("Creating System Restore Point...");
            (rpCreated, rpMessage) = await TryCreateRestorePointAsync($"Before uninstalling {app.DisplayName}").ConfigureAwait(false);
        }

        string cmd = !string.IsNullOrWhiteSpace(app.UninstallString)
            ? app.UninstallString
            : app.QuietUninstallString;

        if (string.IsNullOrWhiteSpace(cmd))
        {
            return new UninstallRunResult
            {
                Launched = false,
                RestorePointCreated = rpCreated,
                RestorePointMessage = rpMessage,
                ErrorMessage = "No uninstall command is registered for this application."
            };
        }

        var (fileName, arguments) = ParseUninstallCommand(cmd);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return new UninstallRunResult
            {
                Launched = false,
                RestorePointCreated = rpCreated,
                RestorePointMessage = rpMessage,
                ErrorMessage = $"Could not parse uninstall command: {cmd}"
            };
        }

        statusProgress?.Report($"Launching native uninstaller for {app.DisplayName}...");

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = true
            };

            using var proc = Process.Start(startInfo);
            if (proc == null)
            {
                return new UninstallRunResult
                {
                    Launched = false,
                    RestorePointCreated = rpCreated,
                    RestorePointMessage = rpMessage,
                    ErrorMessage = "The native uninstaller did not start."
                };
            }

            statusProgress?.Report($"Waiting for {app.DisplayName} uninstaller to finish...");
            await ProcessHelper.WaitForProcessTreeAsync(proc, cancellationToken).ConfigureAwait(false);

            int exitCode = 0;
            try
            {
                if (proc.HasExited)
                    exitCode = proc.ExitCode;
            }
            catch { }

            return new UninstallRunResult
            {
                Launched = true,
                RestorePointCreated = rpCreated,
                RestorePointMessage = rpMessage,
                ExitCode = exitCode
            };
        }
        catch (OperationCanceledException)
        {
            return new UninstallRunResult
            {
                Launched = true,
                RestorePointCreated = rpCreated,
                RestorePointMessage = rpMessage,
                ErrorMessage = "Waiting for uninstaller was cancelled."
            };
        }
        catch (Exception ex)
        {
            return new UninstallRunResult
            {
                Launched = false,
                RestorePointCreated = rpCreated,
                RestorePointMessage = rpMessage,
                ErrorMessage = ex.Message
            };
        }
    }

    private static (string FileName, string Arguments) ParseUninstallCommand(string raw)
    {
        string cmd = Environment.ExpandEnvironmentVariables(raw.Trim());
        if (string.IsNullOrWhiteSpace(cmd))
            return (string.Empty, string.Empty);

        // Handle MsiExec cleanly: convert /I{GUID} to /X{GUID} for uninstall
        if (cmd.Contains("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            var match = GuidRegex().Match(cmd);
            if (match.Success)
            {
                string msiExe = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
                return (msiExe, $"/X{match.Value}");
            }
        }

        // Quoted executable: "C:\Path\unins000.exe" /args
        if (cmd.StartsWith('"'))
        {
            int endQuote = cmd.IndexOf('"', 1);
            if (endQuote > 1)
            {
                string exe = cmd[1..endQuote].Trim();
                string args = cmd[(endQuote + 1)..].Trim();
                return (exe, args);
            }
        }

        // Unquoted path containing .exe
        int exeIndex = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIndex > 0)
        {
            string exe = cmd[..(exeIndex + 4)].Trim();
            string args = cmd[(exeIndex + 4)..].Trim();
            if (File.Exists(exe))
                return (exe, args);
        }

        // Fallback split on first space
        int spaceIdx = cmd.IndexOf(' ');
        if (spaceIdx > 0)
            return (cmd[..spaceIdx].Trim(), cmd[(spaceIdx + 1)..].Trim());

        return (cmd, string.Empty);
    }

    private static Task<(bool Created, string Message)> TryCreateRestorePointAsync(string description)
    {
        return Task.Run(() =>
        {
            if (!ProcessHelper.IsElevated())
            {
                return (false, "Restore Point requires Administrator rights — skipped cleanly.");
            }

            try
            {
                string safeDesc = description.Length > 200 ? description[..200] : description;
                var info = new NativeMethods.RESTOREPOINTINFO
                {
                    dwEventType = NativeMethods.BEGIN_SYSTEM_CHANGE,
                    dwRestorePtType = NativeMethods.APPLICATION_UNINSTALL,
                    llSequenceNumber = 0,
                    szDescription = safeDesc
                };

                bool ok = NativeMethods.SRSetRestorePoint(ref info, out var status);
                if (!ok || status.nStatus != NativeMethods.ERROR_SUCCESS)
                {
                    return (false, $"System Restore returned status {status.nStatus} (System Protection may be off or throttled).");
                }

                // Close restore point sequence
                info.dwEventType = NativeMethods.END_SYSTEM_CHANGE;
                info.llSequenceNumber = status.llSequenceNumber;
                NativeMethods.SRSetRestorePoint(ref info, out _);

                return (true, $"Created System Restore Point #{status.llSequenceNumber}.");
            }
            catch (Exception ex)
            {
                return (false, $"Could not create restore point: {ex.Message}");
            }
        });
    }
}
