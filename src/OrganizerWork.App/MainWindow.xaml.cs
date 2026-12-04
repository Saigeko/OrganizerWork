using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using OrganizerWork.App.Services;
using OrganizerWork.App.Views;
using OrganizerWork.Core.Models;
using OrganizerWork.Core.Services;
using Windows.Graphics;
using WinRT.Interop;

namespace OrganizerWork.App;

public sealed partial class MainWindow : Window
{
    private readonly JsonDataStore _dataStore;
    private readonly WorkspaceService _workspaceService;
    private readonly FolderWatcherService _watcherService;
    private readonly GitHubUpdateService _updateService;
    private readonly MainPage _mainPage;
    private bool _disposed;

    public MainWindow(
        JsonDataStore dataStore,
        ProjectTemplateService templateService,
        ProjectDetectorService detectorService,
        WorkspaceService workspaceService,
        DirectoryInspectorService inspectorService,
        FolderWatcherService watcherService,
        IDesktopLauncher launcher,
        GitHubUpdateService updateService,
        Version appVersion)
    {
        _dataStore = dataStore;
        _workspaceService = workspaceService;
        _watcherService = watcherService;
        _updateService = updateService;

        InitializeComponent();

        var hwnd = WindowNative.GetWindowHandle(this);
        _mainPage = new MainPage(
            hwnd,
            dataStore,
            templateService,
            detectorService,
            workspaceService,
            inspectorService,
            watcherService,
            launcher,
            updateService,
            appVersion);

        Content = _mainPage;
        ConfigureWindowChrome(hwnd);
        _mainPage.AppearanceRequested += OnMainPageAppearanceRequested;
        _mainPage.UpdateInstallRequested += OnUpdateInstallRequested;
        Closed += OnWindowClosed;
    }

    private void ConfigureWindowChrome(IntPtr hwnd)
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(_mainPage.TitleBarElement);

        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);
        appWindow.Resize(new SizeInt32(1380, 860));

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "OrganizerWork.ico");
        if (File.Exists(iconPath))
        {
            appWindow.SetIcon(iconPath);
        }

        LiquidGlassThemeService.ApplyToWindow(
            this,
            _mainPage,
            new UiAppearanceSettings(),
            _mainPage.GlassPanels);
    }

    private void OnMainPageAppearanceRequested(object? sender, UiAppearanceSettings appearance)
    {
        if (!_disposed)
        {
            LiquidGlassThemeService.ApplyToWindow(
                this,
                _mainPage,
                appearance,
                _mainPage.GlassPanels);
        }
    }

    private void OnUpdateInstallRequested(object? sender, EventArgs e)
    {
        if (!_disposed)
        {
            Close();
        }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Closed -= OnWindowClosed;
        _mainPage.AppearanceRequested -= OnMainPageAppearanceRequested;
        _mainPage.UpdateInstallRequested -= OnUpdateInstallRequested;
        Content = null;

        _mainPage.Dispose();
        _updateService.Dispose();
        _watcherService.Dispose();
        _workspaceService.Dispose();
        _dataStore.Dispose();
    }
}
