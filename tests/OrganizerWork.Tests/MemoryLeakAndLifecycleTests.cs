using System.Runtime.CompilerServices;
using OrganizerWork.Core.Services;
using OrganizerWork.Core.ViewModels;

namespace OrganizerWork.Tests;

public sealed class MemoryLeakAndLifecycleTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"OrganizerWork_Mem_{Guid.NewGuid():N}");
    private readonly string _settingsFile;

    public MemoryLeakAndLifecycleTests()
    {
        Directory.CreateDirectory(_tempRoot);
        _settingsFile = Path.Combine(_tempRoot, "test-settings.json");
    }

    [Fact]
    public async Task MainViewModel_AndWatcher_AreGarbageCollectedAfterDispose()
    {
        var watcher = new FolderWatcherService(TimeSpan.FromMilliseconds(50));
        using var store = new JsonDataStore();
        var templates = new ProjectTemplateService();
        var detector = new ProjectDetectorService();
        var transfer = new FileTransferService();
        using var workspace = new WorkspaceService(store, templates, detector, transfer);
        var inspector = new DirectoryInspectorService();
        var dispatcher = new ImmediateDispatcher();
        var launcher = new NoOpLauncher();

        WeakReference vmRef = await CreateInitializeAndDisposeViewModelAsync(
            store, templates, detector, workspace, inspector, watcher, dispatcher, launcher);

        for (var i = 0; i < 4 && vmRef.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            await Task.Delay(25);
        }

        Assert.False(vmRef.IsAlive);
        watcher.Dispose();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<WeakReference> CreateInitializeAndDisposeViewModelAsync(
        JsonDataStore store,
        ProjectTemplateService templates,
        ProjectDetectorService detector,
        WorkspaceService workspace,
        DirectoryInspectorService inspector,
        FolderWatcherService watcher,
        IUiDispatcher dispatcher,
        IDesktopLauncher launcher)
    {
        var vm = new MainViewModel(
            store,
            templates,
            detector,
            workspace,
            inspector,
            watcher,
            dispatcher,
            launcher,
            _settingsFile);

        await vm.SetWorkspaceRootAsync(_tempRoot);
        await vm.CreateProjectAsync(
            "LeakCheckGame",
            Core.Models.ProjectCategory.GodotGame,
            Core.Models.ProjectStatus.Planned,
            Core.Models.ProjectPriority.Medium,
            "Memory test",
            ["godot"],
            null,
            createReadme: true,
            createGitIgnore: false);

        var weakRef = new WeakReference(vm);
        vm.Dispose();
        return weakRef;
    }

    [Fact]
    public async Task RefreshWorkspace_ReusesExistingViewModelsAndAvoidsResetFlicker()
    {
        using var watcher = new FolderWatcherService(TimeSpan.FromMilliseconds(50));
        using var store = new JsonDataStore();
        var templates = new ProjectTemplateService();
        var detector = new ProjectDetectorService();
        var transfer = new FileTransferService();
        using var workspace = new WorkspaceService(store, templates, detector, transfer);
        var inspector = new DirectoryInspectorService();

        using var vm = new MainViewModel(
            store,
            templates,
            detector,
            workspace,
            inspector,
            watcher,
            new ImmediateDispatcher(),
            new NoOpLauncher(),
            _settingsFile);

        await vm.SetWorkspaceRootAsync(_tempRoot);
        var created = await vm.CreateProjectAsync(
            "PerfProject",
            Core.Models.ProjectCategory.DesktopOrConsoleApp,
            Core.Models.ProjectStatus.InProgress,
            Core.Models.ProjectPriority.High,
            "Perf check",
            ["csharp"],
            null,
            createReadme: true,
            createGitIgnore: false);

        Assert.NotNull(created);
        var initialInstance = vm.FilteredProjects.Single();

        var resetFired = false;
        vm.FilteredProjects.CollectionChanged += (_, args) =>
        {
            if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
            {
                resetFired = true;
            }
        };

        await vm.RefreshWorkspaceAsync(importUnregistered: true);

        Assert.False(resetFired);
        Assert.Same(initialInstance, vm.FilteredProjects.Single());
    }

    [Fact]
    public async Task DirectoryInspector_ListsChildrenAndStatsWithoutGitNoise()
    {
        var projDir = Directory.CreateDirectory(Path.Combine(_tempRoot, "InspectedApp")).FullName;
        var srcDir = Directory.CreateDirectory(Path.Combine(projDir, "src")).FullName;
        var gitDir = Directory.CreateDirectory(Path.Combine(projDir, ".git")).FullName;

        await File.WriteAllTextAsync(Path.Combine(projDir, "README.md"), "hello");
        await File.WriteAllTextAsync(Path.Combine(srcDir, "Program.cs"), "Console.WriteLine();");
        await File.WriteAllTextAsync(Path.Combine(gitDir, "HEAD"), "ref: refs/heads/main");
        await File.WriteAllTextAsync(Path.Combine(gitDir, "index"), new string('x', 500));

        var inspector = new DirectoryInspectorService();
        var children = await inspector.ListChildrenAsync(projDir, includeHidden: false);
        var stats = await inspector.GetRuntimeStatsAsync(projDir);

        Assert.True(stats.DirectoryExists);
        Assert.Equal("main", stats.GitBranch);
        Assert.Equal(2, stats.SampledFilesCount); // README.md + Program.cs (excludes .git)
        Assert.Equal(3, stats.TopLevelItemsCount); // src, .git, README.md
        Assert.Contains(children, c => c.Name == "src" && c.IsDirectory);
        Assert.Contains(children, c => c.Name == "README.md" && !c.IsDirectory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public void Enqueue(Action action) => action();
    }

    private sealed class NoOpLauncher : IDesktopLauncher
    {
        public bool OpenFolderInExplorer(string folderPath) => true;
        public bool OpenInVsCode(string folderPath) => true;
        public bool OpenTerminal(string folderPath) => true;
        public bool OpenWithDefaultApp(string filePath) => true;
        public bool OpenUrl(string url) => true;
    }
}
