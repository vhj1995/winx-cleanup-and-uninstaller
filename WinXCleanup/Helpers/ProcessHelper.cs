using System.Diagnostics;
using System.Security.Principal;

namespace WinXCleanup.Helpers;

public static class ProcessHelper
{
    public static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static bool RelaunchElevated(string arguments)
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath))
                return false;

            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory
            };

            var process = Process.Start(startInfo);
            return process != null;
        }
        catch
        {
            // User declined UAC prompt or failed to start
            return false;
        }
    }

    /// <summary>
    /// Waits for the launched uninstaller process and any child processes it spawns to exit.
    /// </summary>
    public static async Task WaitForProcessTreeAsync(Process rootProcess, CancellationToken cancellationToken)
    {
        int rootPid;
        try
        {
            rootPid = rootProcess.Id;
        }
        catch
        {
            return;
        }

        // Track PIDs belonging to this tree
        var trackedPids = new HashSet<int> { rootPid };

        try
        {
            await rootProcess.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Process may already have exited
        }

        // Poll briefly for child processes spawned by installers/uninstallers (common with NSIS/Inno/MSI wrappers)
        var deadline = DateTime.UtcNow.AddMinutes(10);
        int idleChecks = 0;

        while (DateTime.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
        {
            var running = GetChildProcessIds(trackedPids);
            if (running.Count == 0)
            {
                idleChecks++;
                if (idleChecks >= 2)
                    break;
            }
            else
            {
                idleChecks = 0;
                foreach (var pid in running)
                    trackedPids.Add(pid);
            }

            await Task.Delay(700, cancellationToken).ConfigureAwait(false);
        }
    }

    private static List<int> GetChildProcessIds(HashSet<int> parentPids)
    {
        var activeChildren = new List<int>();
        nint snapshot = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.TH32CS_SNAPPROCESS, 0);
        if (snapshot == nint.Zero || snapshot == new nint(-1))
            return activeChildren;

        try
        {
            var entry = new NativeMethods.PROCESSENTRY32
            {
                dwSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.PROCESSENTRY32>()
            };

            if (NativeMethods.Process32First(snapshot, ref entry))
            {
                do
                {
                    int pid = (int)entry.th32ProcessID;
                    int ppid = (int)entry.th32ParentProcessID;
                    if (parentPids.Contains(ppid) && pid != ppid && pid != Environment.ProcessId)
                    {
                        activeChildren.Add(pid);
                    }
                }
                while (NativeMethods.Process32Next(snapshot, ref entry));
            }
        }
        finally
        {
            NativeMethods.CloseHandle(snapshot);
        }

        return activeChildren;
    }
}
