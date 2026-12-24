using Microsoft.UI.Xaml;
using WinXCleanup.Helpers;
using WinXCleanup.Services;
using WinXCleanup.ViewModels;

namespace WinXCleanup;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    private static void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        try
        {
            string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiskCleaner");
            Directory.CreateDirectory(logDir);
            string logPath = Path.Combine(logDir, "crash.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {e.Message}\r\n{e.Exception}\r\n\r\n");
        }
        catch { }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Clean composition root (lightweight, zero background services)
        var settingsService = new SettingsService();
        settingsService.Load();

        var updateService = new UpdateService();

        var telemetryService = new DriveTelemetryService();
        var scanner = new StorageScanner();
        var cleaner = new StorageCleaner();
        var diskCleanerVm = new DiskCleanerViewModel(telemetryService, scanner, cleaner);

        var discovery = new AppDiscoveryService();
        var uninstaller = new AppUninstallerService();
        var leftoverScanner = new LeftoverScannerService();
        var leftoverCleaner = new LeftoverCleanerService();
        var uninstallerVm = new AppUninstallerViewModel(discovery, uninstaller, leftoverScanner, leftoverCleaner);

        var mainVm = new MainViewModel(diskCleanerVm, uninstallerVm, settingsService, updateService);

        // Parse optional post-UAC / post-update launch arguments
        string[] rawArgs = Environment.GetCommandLineArgs().Skip(1).ToArray();
        var uacArgs = UacArgs.Parse(rawArgs);

        var mainWindow = new MainWindow(mainVm, uacArgs);
        _window = mainWindow;
        _window.Activate();
    }
}
