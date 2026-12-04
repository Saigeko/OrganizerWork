using Microsoft.UI.Xaml;
using OrganizerWork.App.Services;
using OrganizerWork.Core.Services;

namespace OrganizerWork.App;

public partial class App : Application
{
    private MainWindow? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnAppUnhandledException;
    }

    private static void OnAppUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        try
        {
            var logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "OrganizerWork");
            Directory.CreateDirectory(logDir);
            File.AppendAllText(
                Path.Combine(logDir, "crash.log"),
                $"[{DateTimeOffset.Now:O}] {e.Message}\n{e.Exception}\n\n");
        }
        catch
        {
            // Ignore logging failures.
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var dataStore = new JsonDataStore();
        var templateService = new ProjectTemplateService();
        var detectorService = new ProjectDetectorService();
        var transferService = new FileTransferService();
        var workspaceService = new WorkspaceService(dataStore, templateService, detectorService, transferService);
        var inspectorService = new DirectoryInspectorService();
        var watcherService = new FolderWatcherService();
        var launcher = new WindowsDesktopLauncher();
        var updateService = new GitHubUpdateService();
        var appVersion = typeof(App).Assembly.GetName().Version ?? new Version(1, 0, 0, 0);

        _window = new MainWindow(
            dataStore,
            templateService,
            detectorService,
            workspaceService,
            inspectorService,
            watcherService,
            launcher,
            updateService,
            appVersion);
        _window.Activate();
    }
}
