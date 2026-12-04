using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OrganizerWork.Core.Models;
using OrganizerWork.Core.Services;

namespace OrganizerWork.Core.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly JsonDataStore _dataStore;
    private readonly ProjectTemplateService _templateService;
    private readonly ProjectDetectorService _detectorService;
    private readonly WorkspaceService _workspaceService;
    private readonly DirectoryInspectorService _inspectorService;
    private readonly FolderWatcherService _watcherService;
    private readonly IUiDispatcher _dispatcher;
    private readonly IDesktopLauncher _launcher;
    private readonly GitHubUpdateService? _updateService;
    private readonly Version _currentVersion;
    private readonly string? _settingsPathOverride;

    private readonly List<ProjectItemViewModel> _allProjects = [];

    private CancellationTokenSource? _refreshCts;
    private CancellationTokenSource? _selectionCts;
    private CancellationTokenSource? _transferCts;
    private CancellationTokenSource? _updateCts;
    private CancellationTokenSource? _searchDebounceCts;
    private AppSettings _settings = new();
    private bool _disposed;

    public MainViewModel(
        JsonDataStore dataStore,
        ProjectTemplateService templateService,
        ProjectDetectorService detectorService,
        WorkspaceService workspaceService,
        DirectoryInspectorService inspectorService,
        FolderWatcherService watcherService,
        IUiDispatcher dispatcher,
        IDesktopLauncher launcher,
        string? settingsPathOverride = null,
        GitHubUpdateService? updateService = null,
        Version? currentAppVersion = null)
    {
        _dataStore = dataStore;
        _templateService = templateService;
        _detectorService = detectorService;
        _workspaceService = workspaceService;
        _inspectorService = inspectorService;
        _watcherService = watcherService;
        _dispatcher = dispatcher;
        _launcher = launcher;
        _settingsPathOverride = settingsPathOverride;
        _updateService = updateService;
        _currentVersion = GitHubUpdateService.NormalizeVersion(currentAppVersion ?? new Version(1, 0, 0, 0));

        _watcherService.WorkspaceChanged += OnWorkspaceChangedExternally;
    }

    public ObservableCollection<ProjectItemViewModel> FilteredProjects { get; } = [];
    public ObservableCollection<FileEntryInfo> CurrentDirectoryEntries { get; } = [];
    public ObservableCollection<ProjectTaskViewModel> SelectedProjectTasks { get; } = [];

    public IReadOnlyList<CategoryMetadata> Categories => _templateService.GetAllCategories();

    [ObservableProperty]
    private string _workspaceRootPath = string.Empty;

    [ObservableProperty]
    private bool _useCategorySubfolders = true;

    [ObservableProperty]
    private DropTransferMode _defaultDropMode = DropTransferMode.Copy;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private string? _selectedCategoryKeyFilter;

    [ObservableProperty]
    private ProjectStatus? _selectedStatusFilter;

    [ObservableProperty]
    private bool _showPinnedOnly;

    [ObservableProperty]
    private ProjectItemViewModel? _selectedProject;

    [ObservableProperty]
    private string _currentBrowsePath = string.Empty;

    [ObservableProperty]
    private bool _canNavigateUp;

    [ObservableProperty]
    private string _editableDescription = string.Empty;

    [ObservableProperty]
    private string _editableNotes = string.Empty;

    [ObservableProperty]
    private string _editableTagsText = string.Empty;

    [ObservableProperty]
    private ProjectStatus _editableStatus;

    [ObservableProperty]
    private ProjectPriority _editablePriority;

    [ObservableProperty]
    private string _newTaskTitle = string.Empty;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isTransferring;

    [ObservableProperty]
    private double _transferProgressPercent;

    [ObservableProperty]
    private string _transferStatusText = string.Empty;

    [ObservableProperty]
    private string _statusMessage = "Готово к работе";

    [ObservableProperty]
    private int _totalProjectsCount;

    [ObservableProperty]
    private int _plannedProjectsCount;

    [ObservableProperty]
    private int _inProgressProjectsCount;

    [ObservableProperty]
    private bool _isMultiSelectMode;

    [ObservableProperty]
    private int _multiSelectedCount;

    [ObservableProperty]
    private ReleaseUpdateInfo? _availableUpdate;

    [ObservableProperty]
    private bool _isUpdateBannerDismissed;

    [ObservableProperty]
    private bool _isCheckingForUpdates;

    [ObservableProperty]
    private bool _isDownloadingUpdate;

    [ObservableProperty]
    private double _updateDownloadPercent;

    [ObservableProperty]
    private string _updateStatusText = "Проверка обновлений ещё не выполнялась";

    public string CurrentAppVersionText => GitHubUpdateService.FormatVersion(_currentVersion);
    public bool HasAvailableUpdate => AvailableUpdate is not null;
    public bool IsUpdateBannerVisible => AvailableUpdate is not null && !IsUpdateBannerDismissed;
    public string AvailableUpdateBannerTitle => AvailableUpdate is not null
        ? $"Доступна новая версия {GitHubUpdateService.FormatVersion(AvailableUpdate.ParsedVersion)}"
        : string.Empty;
    public string AvailableUpdateBannerMessage => AvailableUpdate is not null
        ? (string.IsNullOrWhiteSpace(AvailableUpdate.ReleaseNotes)
            ? $"Релиз {AvailableUpdate.Title} готов к загрузке с GitHub."
            : AvailableUpdate.ReleaseNotes.Replace('\r', ' ').Replace('\n', ' '))
        : string.Empty;
    public string AvailableUpdateNotes => AvailableUpdate?.ReleaseNotes ?? string.Empty;

    partial void OnAvailableUpdateChanged(ReleaseUpdateInfo? value)
    {
        OnPropertyChanged(nameof(HasAvailableUpdate));
        OnPropertyChanged(nameof(IsUpdateBannerVisible));
        OnPropertyChanged(nameof(AvailableUpdateBannerTitle));
        OnPropertyChanged(nameof(AvailableUpdateBannerMessage));
        OnPropertyChanged(nameof(AvailableUpdateNotes));
    }

    partial void OnIsUpdateBannerDismissedChanged(bool value) =>
        OnPropertyChanged(nameof(IsUpdateBannerVisible));

    public bool HasSelectedProject => SelectedProject is not null;
    public bool HasNoFilteredProjects => FilteredProjects.Count == 0 && !IsLoading;
    public bool ShowBulkActionsBar => IsMultiSelectMode || MultiSelectedCount > 1;
    public string BulkSelectionSummary => MultiSelectedCount > 0 ? $"Выбрано: {MultiSelectedCount}" : "Выберите проекты";

    partial void OnIsMultiSelectModeChanged(bool value) => OnPropertyChanged(nameof(ShowBulkActionsBar));

    partial void OnMultiSelectedCountChanged(int value)
    {
        OnPropertyChanged(nameof(ShowBulkActionsBar));
        OnPropertyChanged(nameof(BulkSelectionSummary));
    }

    partial void OnSearchQueryChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            _searchDebounceCts?.Cancel();
            ApplyFilters();
            return;
        }

        _ = ScheduleDebouncedFilterAsync();
    }

    private async Task ScheduleDebouncedFilterAsync()
    {
        var cts = ResetCts(ref _searchDebounceCts, CancellationToken.None);
        var token = cts.Token;

        try
        {
            await Task.Delay(120, token).ConfigureAwait(false);
            if (!token.IsCancellationRequested && !_disposed)
            {
                _dispatcher.Enqueue(ApplyFilters);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer keystroke.
        }
    }
    partial void OnSelectedCategoryKeyFilterChanged(string? value) => ApplyFilters();
    partial void OnSelectedStatusFilterChanged(ProjectStatus? value) => ApplyFilters();
    partial void OnShowPinnedOnlyChanged(bool value) => ApplyFilters();

    public UiAppearanceSettings AppearanceSettings => _settings.Appearance;
    public IReadOnlyList<CustomCategoryDefinition> CustomCategories => _settings.CustomCategories;

    public event EventHandler? AppearanceChanged;
    public event EventHandler? CategoriesChanged;
    public event EventHandler? UpdateInstallLaunched;

    partial void OnSelectedProjectChanged(ProjectItemViewModel? value)
    {
        OnPropertyChanged(nameof(HasSelectedProject));
        PopulateEditorFields(value);
        _ = LoadSelectedProjectDetailsAsync(value);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _settings = await _dataStore.LoadSettingsAsync(_settingsPathOverride, cancellationToken).ConfigureAwait(false);
        _settings.Appearance ??= new UiAppearanceSettings();
        _settings.CustomCategories ??= [];
        _templateService.SetCustomCategories(_settings.CustomCategories);

        if (string.IsNullOrWhiteSpace(_settings.RootWorkspacePath))
        {
            var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            _settings.RootWorkspacePath = Path.Combine(userHome, "DevProjects");
            await _dataStore.SaveSettingsAsync(_settings, _settingsPathOverride, cancellationToken).ConfigureAwait(false);
        }

        _dispatcher.Enqueue(() =>
        {
            WorkspaceRootPath = _settings.RootWorkspacePath;
            UseCategorySubfolders = _settings.UseCategorySubfolders;
            DefaultDropMode = _settings.DefaultDropMode;
            OnPropertyChanged(nameof(Categories));
            AppearanceChanged?.Invoke(this, EventArgs.Empty);
            CategoriesChanged?.Invoke(this, EventArgs.Empty);
        });

        await RefreshWorkspaceAsync(importUnregistered: true, cancellationToken).ConfigureAwait(false);
        _watcherService.Watch(_settings.RootWorkspacePath);

        if (_updateService is not null)
        {
            _ = CheckForUpdatesAsync(silent: true, cancellationToken);
        }
    }

    [RelayCommand]
    public void DismissUpdateBanner()
    {
        IsUpdateBannerDismissed = true;
    }

    [RelayCommand]
    public void CancelUpdateDownload()
    {
        _updateCts?.Cancel();
    }

    [RelayCommand]
    public void OpenAvailableReleasePage()
    {
        var url = AvailableUpdate?.HtmlUrl ?? $"{GitHubUpdateService.RepositoryWebUrl}/releases";
        _launcher.OpenUrl(url);
    }

    public async Task CheckForUpdatesAsync(bool silent = false, CancellationToken cancellationToken = default)
    {
        if (_disposed || _updateService is null || IsCheckingForUpdates)
        {
            return;
        }

        var cts = ResetCts(ref _updateCts, cancellationToken);

        _dispatcher.Enqueue(() =>
        {
            IsCheckingForUpdates = true;
            if (!silent)
            {
                UpdateStatusText = "Проверка обновлений на GitHub...";
            }
        });

        try
        {
            var result = await _updateService.CheckForUpdateAsync(_currentVersion, cts.Token).ConfigureAwait(false);

            _dispatcher.Enqueue(() =>
            {
                if (result.Status == UpdateCheckStatus.UpdateAvailable && result.AvailableUpdate is not null)
                {
                    var isDifferentTag = !string.Equals(AvailableUpdate?.TagName, result.AvailableUpdate.TagName, StringComparison.OrdinalIgnoreCase);
                    AvailableUpdate = result.AvailableUpdate;
                    if (isDifferentTag && !silent)
                    {
                        IsUpdateBannerDismissed = false;
                    }
                    else if (!silent)
                    {
                        IsUpdateBannerDismissed = false;
                    }
                }
                else if (result.Status == UpdateCheckStatus.UpToDate || result.Status == UpdateCheckStatus.NoReleasesPublished)
                {
                    AvailableUpdate = null;
                }

                UpdateStatusText = result.Message;
            });
        }
        catch (OperationCanceledException)
        {
            _dispatcher.Enqueue(() => UpdateStatusText = "Проверка обновлений отменена");
        }
        finally
        {
            _dispatcher.Enqueue(() => IsCheckingForUpdates = false);
        }
    }

    [RelayCommand]
    public async Task DownloadAndInstallUpdateAsync()
    {
        if (_disposed || _updateService is null || IsDownloadingUpdate)
        {
            return;
        }

        var release = AvailableUpdate;
        if (release is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(release.DownloadUrl))
        {
            _launcher.OpenUrl(release.HtmlUrl);
            return;
        }

        var cts = ResetCts(ref _updateCts, CancellationToken.None);
        var updatesDir = Path.Combine(Path.GetTempPath(), "OrganizerWorkUpdates");

        _dispatcher.Enqueue(() =>
        {
            IsDownloadingUpdate = true;
            UpdateDownloadPercent = 0;
            UpdateStatusText = $"Скачивание {release.AssetFileName ?? release.TagName}...";
        });

        var progress = new Progress<TransferProgress>(p =>
        {
            var pct = p.TotalBytes > 0
                ? Math.Clamp((double)p.ProcessedBytes / p.TotalBytes * 100.0, 0, 100)
                : 0;
            var mbDone = p.ProcessedBytes / (1024.0 * 1024.0);
            var mbTotal = p.TotalBytes / (1024.0 * 1024.0);

            _dispatcher.Enqueue(() =>
            {
                UpdateDownloadPercent = pct;
                UpdateStatusText = mbTotal > 0
                    ? $"Загрузка {release.TagName}: {mbDone:0.0} / {mbTotal:0.0} МБ ({pct:0}%)"
                    : $"Загрузка {release.TagName}: {mbDone:0.0} МБ";
            });
        });

        try
        {
            var installerPath = await _updateService.DownloadInstallerAsync(
                release,
                updatesDir,
                progress,
                cts.Token).ConfigureAwait(false);

            _dispatcher.Enqueue(() =>
            {
                UpdateDownloadPercent = 100;
                UpdateStatusText = "Установщик загружен, запускаем обновление...";
            });

            if (_launcher.OpenWithDefaultApp(installerPath))
            {
                _dispatcher.Enqueue(() => UpdateInstallLaunched?.Invoke(this, EventArgs.Empty));
            }
            else
            {
                _dispatcher.Enqueue(() => UpdateStatusText = $"Не удалось запустить {installerPath}");
            }
        }
        catch (OperationCanceledException)
        {
            _dispatcher.Enqueue(() => UpdateStatusText = "Загрузка обновления отменена");
        }
        catch (Exception ex)
        {
            _dispatcher.Enqueue(() => UpdateStatusText = $"Ошибка загрузки: {ex.Message}");
        }
        finally
        {
            _dispatcher.Enqueue(() => IsDownloadingUpdate = false);
        }
    }

    public async Task SaveAllSettingsAsync(
        string? newWorkspaceRoot,
        bool useCategorySubfolders,
        DropTransferMode defaultDropMode,
        UiAppearanceSettings appearance,
        IReadOnlyList<CustomCategoryDefinition> customCategories,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _settings.UseCategorySubfolders = useCategorySubfolders;
        _settings.DefaultDropMode = defaultDropMode;
        _settings.Appearance = appearance;
        _settings.CustomCategories = customCategories.ToList();
        _templateService.SetCustomCategories(_settings.CustomCategories);

        await _dataStore.SaveSettingsAsync(_settings, _settingsPathOverride, cancellationToken).ConfigureAwait(false);

        var rootChanged = !string.IsNullOrWhiteSpace(newWorkspaceRoot)
                          && !string.Equals(newWorkspaceRoot, _settings.RootWorkspacePath, StringComparison.OrdinalIgnoreCase);

        if (rootChanged)
        {
            await SetWorkspaceRootAsync(newWorkspaceRoot!, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var root = _settings.RootWorkspacePath;
            _dispatcher.Enqueue(() =>
            {
                UseCategorySubfolders = useCategorySubfolders;
                DefaultDropMode = defaultDropMode;
                foreach (var vm in _allProjects)
                {
                    vm.UpdateFromModel(vm.Model, root);
                }

                ApplyFilters();
            });
        }

        _dispatcher.Enqueue(() =>
        {
            OnPropertyChanged(nameof(Categories));
            AppearanceChanged?.Invoke(this, EventArgs.Empty);
            CategoriesChanged?.Invoke(this, EventArgs.Empty);
            StatusMessage = "Настройки, тема и категории сохранены";
        });
    }

    public async Task SetWorkspaceRootAsync(string newRootPath, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(newRootPath))
        {
            return;
        }

        var fullPath = Path.GetFullPath(newRootPath);
        Directory.CreateDirectory(fullPath);

        _settings.RootWorkspacePath = fullPath;
        if (!_settings.RecentWorkspacePaths.Contains(fullPath, StringComparer.OrdinalIgnoreCase))
        {
            _settings.RecentWorkspacePaths.Insert(0, fullPath);
            if (_settings.RecentWorkspacePaths.Count > 8)
            {
                _settings.RecentWorkspacePaths.RemoveAt(_settings.RecentWorkspacePaths.Count - 1);
            }
        }

        await _dataStore.SaveSettingsAsync(_settings, _settingsPathOverride, cancellationToken).ConfigureAwait(false);

        _dispatcher.Enqueue(() =>
        {
            WorkspaceRootPath = fullPath;
            SelectedProject = null;
        });

        await RefreshWorkspaceAsync(importUnregistered: true, cancellationToken).ConfigureAwait(false);
        _watcherService.Watch(fullPath);
    }

    public async Task UpdateWorkspacePreferencesAsync(
        bool useCategorySubfolders,
        DropTransferMode defaultDropMode,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _settings.UseCategorySubfolders = useCategorySubfolders;
        _settings.DefaultDropMode = defaultDropMode;
        await _dataStore.SaveSettingsAsync(_settings, _settingsPathOverride, cancellationToken).ConfigureAwait(false);

        _dispatcher.Enqueue(() =>
        {
            UseCategorySubfolders = useCategorySubfolders;
            DefaultDropMode = defaultDropMode;
        });
    }

    public ProjectDetectionResult DetectDroppedItems(IReadOnlyList<string> droppedPaths) =>
        _detectorService.DetectFromPaths(droppedPaths);

    public async Task RefreshWorkspaceAsync(bool importUnregistered = true, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var root = _settings.RootWorkspacePath;
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }

        var linkedCts = ResetCts(ref _refreshCts, cancellationToken);
        var token = linkedCts.Token;

        _dispatcher.Enqueue(() => IsLoading = true);

        try
        {
            var catalog = await _workspaceService
                .LoadAndSyncWorkspaceAsync(root, importUnregistered, token)
                .ConfigureAwait(false);

            var selectedId = SelectedProject?.Id;

            _dispatcher.Enqueue(() =>
            {
                var existingById = new Dictionary<Guid, ProjectItemViewModel>(_allProjects.Count);
                foreach (var vm in _allProjects)
                {
                    existingById[vm.Id] = vm;
                }

                _allProjects.Clear();
                foreach (var entry in catalog.Projects)
                {
                    if (existingById.TryGetValue(entry.Id, out var existingVm))
                    {
                        existingVm.UpdateFromModel(entry, root);
                        _allProjects.Add(existingVm);
                    }
                    else
                    {
                        _allProjects.Add(new ProjectItemViewModel(entry, root, _templateService));
                    }
                }

                UpdateCounters();
                ApplyFilters();

                if (selectedId.HasValue)
                {
                    SelectedProject = _allProjects.FirstOrDefault(p => p.Id == selectedId.Value)
                                      ?? FilteredProjects.FirstOrDefault();
                }
                else if (SelectedProject is null && FilteredProjects.Count > 0)
                {
                    SelectedProject = FilteredProjects[0];
                }

                StatusMessage = $"Проектов в базе: {_allProjects.Count} · {root}";
                IsLoading = false;
                OnPropertyChanged(nameof(HasNoFilteredProjects));
            });
        }
        catch (OperationCanceledException)
        {
            _dispatcher.Enqueue(() => IsLoading = false);
        }
        catch (Exception ex)
        {
            _dispatcher.Enqueue(() =>
            {
                IsLoading = false;
                StatusMessage = $"Ошибка сканирования: {ex.Message}";
            });
        }
    }

    public async Task<ProjectItemViewModel?> CreateProjectAsync(
        string name,
        ProjectCategory category,
        ProjectStatus status,
        ProjectPriority priority,
        string description,
        IReadOnlyList<string> tags,
        IReadOnlyList<string>? customSubfolders,
        bool createReadme,
        bool createGitIgnore,
        string? customCategoryId = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var root = _settings.RootWorkspacePath;
        if (string.IsNullOrWhiteSpace(root))
        {
            return null;
        }

        var entry = await _workspaceService.CreateProjectAsync(
            root,
            name,
            category,
            status,
            priority,
            description,
            tags,
            customSubfolders,
            _settings.UseCategorySubfolders,
            createReadme,
            createGitIgnore,
            customCategoryId,
            cancellationToken).ConfigureAwait(false);

        await RefreshWorkspaceAsync(importUnregistered: false, cancellationToken).ConfigureAwait(false);

        ProjectItemViewModel? createdVm = null;
        _dispatcher.Enqueue(() =>
        {
            createdVm = _allProjects.FirstOrDefault(p => p.Id == entry.Id);
            if (createdVm is not null)
            {
                SelectedProject = createdVm;
                StatusMessage = $"Создан проект «{createdVm.Name}» ({createdVm.RelativePath})";
            }
        });

        return createdVm;
    }

    public async Task ImportDroppedItemsAsProjectAsync(
        IReadOnlyList<string> droppedPaths,
        string projectName,
        ProjectCategory category,
        ProjectStatus status,
        ProjectPriority priority,
        string description,
        IReadOnlyList<string> tags,
        DropTransferMode mode,
        bool createTemplateSubfolders,
        bool createReadme,
        bool createGitIgnore,
        bool extractZipArchive,
        string? customCategoryId = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var root = _settings.RootWorkspacePath;
        if (string.IsNullOrWhiteSpace(root) || droppedPaths.Count == 0)
        {
            return;
        }

        var transferCts = ResetCts(ref _transferCts, cancellationToken);
        var progress = CreateTransferProgressReporter();

        _dispatcher.Enqueue(() =>
        {
            IsTransferring = true;
            TransferProgressPercent = 0;
            TransferStatusText = "Подготовка импорта...";
        });

        try
        {
            var entry = await _workspaceService.ImportDroppedItemsAsProjectAsync(
                root,
                droppedPaths,
                projectName,
                category,
                status,
                priority,
                description,
                tags,
                mode,
                _settings.UseCategorySubfolders,
                createTemplateSubfolders,
                createReadme,
                createGitIgnore,
                extractZipArchive,
                progress,
                customCategoryId,
                transferCts.Token).ConfigureAwait(false);

            await RefreshWorkspaceAsync(importUnregistered: false, transferCts.Token).ConfigureAwait(false);

            _dispatcher.Enqueue(() =>
            {
                var vm = _allProjects.FirstOrDefault(p => p.Id == entry.Id);
                if (vm is not null)
                {
                    SelectedProject = vm;
                }

                StatusMessage = $"Импортирован проект «{entry.Name}»";
            });
        }
        catch (OperationCanceledException)
        {
            _dispatcher.Enqueue(() => StatusMessage = "Импорт отменён");
        }
        finally
        {
            _dispatcher.Enqueue(() =>
            {
                IsTransferring = false;
                TransferProgressPercent = 0;
                TransferStatusText = string.Empty;
            });
        }
    }

    public async Task DropFilesIntoSelectedProjectAsync(
        IReadOnlyList<string> droppedPaths,
        string? relativeSubfolder,
        DropTransferMode mode,
        bool extractZipArchive = false,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var selected = SelectedProject;
        var root = _settings.RootWorkspacePath;
        if (selected is null || string.IsNullOrWhiteSpace(root) || droppedPaths.Count == 0)
        {
            return;
        }

        var transferCts = ResetCts(ref _transferCts, cancellationToken);
        var progress = CreateTransferProgressReporter();

        _dispatcher.Enqueue(() =>
        {
            IsTransferring = true;
            TransferProgressPercent = 0;
            TransferStatusText = $"Добавление файлов в «{selected.Name}»...";
        });

        try
        {
            await _workspaceService.AddFilesToProjectAsync(
                root,
                selected.Model,
                droppedPaths,
                relativeSubfolder,
                mode,
                extractZipArchive,
                progress,
                transferCts.Token).ConfigureAwait(false);

            await LoadSelectedProjectDetailsAsync(selected, transferCts.Token).ConfigureAwait(false);

            _dispatcher.Enqueue(() =>
            {
                selected.UpdateFromModel(selected.Model, root);
                StatusMessage = $"Файлы добавлены в «{selected.Name}»";
            });
        }
        catch (OperationCanceledException)
        {
            _dispatcher.Enqueue(() => StatusMessage = "Перенос файлов отменён");
        }
        finally
        {
            _dispatcher.Enqueue(() =>
            {
                IsTransferring = false;
                TransferProgressPercent = 0;
                TransferStatusText = string.Empty;
            });
        }
    }

    [RelayCommand]
    private void CancelTransfer()
    {
        _transferCts?.Cancel();
    }

    public async Task CreateSubfolderInSelectedAsync(string subfolderName, CancellationToken cancellationToken = default)
    {
        var selected = SelectedProject;
        if (selected is null || string.IsNullOrWhiteSpace(subfolderName))
        {
            return;
        }

        var targetPrefix = string.Empty;
        if (!string.IsNullOrWhiteSpace(CurrentBrowsePath)
            && !string.Equals(CurrentBrowsePath, selected.FullPath, StringComparison.OrdinalIgnoreCase)
            && PathSanitizer.IsSubPathOf(selected.FullPath, CurrentBrowsePath))
        {
            targetPrefix = Path.GetRelativePath(selected.FullPath, CurrentBrowsePath);
        }

        var relativeSubfolder = string.IsNullOrEmpty(targetPrefix)
            ? subfolderName.Trim()
            : Path.Combine(targetPrefix, subfolderName.Trim());

        await _workspaceService.CreateSubfolderInProjectAsync(
            _settings.RootWorkspacePath,
            selected.Model,
            relativeSubfolder,
            cancellationToken).ConfigureAwait(false);

        await LoadDirectoryEntriesAsync(CurrentBrowsePath, cancellationToken).ConfigureAwait(false);
        _dispatcher.Enqueue(() => StatusMessage = $"Создана подпапка «{subfolderName.Trim()}»");
    }

    public async Task RecreateSelectedDirectoryAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedProject;
        if (selected is null || string.IsNullOrWhiteSpace(selected.FullPath))
        {
            return;
        }

        Directory.CreateDirectory(selected.FullPath);
        var meta = _templateService.GetMetadata(selected.Category, selected.Model.CustomCategoryId);
        await ProjectTemplateService.EnsureSubfoldersExistAsync(selected.FullPath, meta.DefaultSubfolders, cancellationToken)
            .ConfigureAwait(false);

        await LoadSelectedProjectDetailsAsync(selected, cancellationToken).ConfigureAwait(false);
        _dispatcher.Enqueue(() =>
        {
            selected.UpdateFromModel(selected.Model, _settings.RootWorkspacePath);
            StatusMessage = $"Структура папок восстановлена для «{selected.Name}»";
        });
    }

    public async Task UpdateSelectedProjectFullAsync(
        string newName,
        ProjectCategory newCategory,
        ProjectStatus newStatus,
        ProjectPriority newPriority,
        string newDescription,
        string newNotes,
        IReadOnlyList<string> newTags,
        bool moveDirectoryOnDisk,
        bool addMissingCategorySubfolders,
        string? newCustomCategoryId = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var selected = SelectedProject;
        var root = _settings.RootWorkspacePath;
        if (selected is null || string.IsNullOrWhiteSpace(root))
        {
            return;
        }

        var updatedEntry = await _workspaceService.UpdateProjectFullAsync(
            root,
            selected.Model,
            newName,
            newCategory,
            newStatus,
            newPriority,
            newDescription,
            newNotes,
            newTags,
            _settings.UseCategorySubfolders,
            moveDirectoryOnDisk,
            addMissingCategorySubfolders,
            newCustomCategoryId,
            cancellationToken).ConfigureAwait(false);

        _dispatcher.Enqueue(() =>
        {
            selected.UpdateFromModel(updatedEntry, root);
            PopulateEditorFields(selected);
            UpdateCounters();
            ApplyFilters();
            StatusMessage = $"Обновлён проект «{selected.Name}» ({selected.RelativePath})";
        });

        await LoadSelectedProjectDetailsAsync(selected, cancellationToken).ConfigureAwait(false);
    }

    [RelayCommand]
    public async Task SaveSelectedProjectMetadataAsync()
    {
        var selected = SelectedProject;
        if (selected is null)
        {
            return;
        }

        var entry = selected.Model;
        entry.Description = EditableDescription.Trim();
        entry.Notes = EditableNotes;
        entry.Status = EditableStatus;
        entry.Priority = EditablePriority;
        entry.Tags = EditableTagsText
            .Split([',', ';', '#'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        entry.Tasks = SelectedProjectTasks.Select(static t => t.ToData()).ToList();

        await _workspaceService.UpsertProjectAsync(_settings.RootWorkspacePath, entry).ConfigureAwait(false);

        _dispatcher.Enqueue(() =>
        {
            selected.UpdateFromModel(entry, _settings.RootWorkspacePath);
            UpdateCounters();
            ApplyFilters();
            StatusMessage = $"Сохранено: «{selected.Name}»";
        });
    }

    [RelayCommand]
    public async Task AddTaskToSelectedAsync()
    {
        var selected = SelectedProject;
        if (selected is null || string.IsNullOrWhiteSpace(NewTaskTitle))
        {
            return;
        }

        var item = new ProjectTaskViewModel(new ProjectTaskData
        {
            Id = Guid.NewGuid(),
            Title = NewTaskTitle.Trim(),
            IsDone = false
        });

        SelectedProjectTasks.Add(item);
        NewTaskTitle = string.Empty;
        await SaveSelectedProjectMetadataAsync().ConfigureAwait(false);
    }

    public async Task RemoveTaskFromSelectedAsync(ProjectTaskViewModel task)
    {
        if (SelectedProject is null)
        {
            return;
        }

        SelectedProjectTasks.Remove(task);
        await SaveSelectedProjectMetadataAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    public async Task TogglePinSelectedAsync()
    {
        var selected = SelectedProject;
        if (selected is null)
        {
            return;
        }

        selected.Model.IsPinned = !selected.Model.IsPinned;
        await _workspaceService.UpsertProjectAsync(_settings.RootWorkspacePath, selected.Model).ConfigureAwait(false);

        _dispatcher.Enqueue(() =>
        {
            selected.UpdateFromModel(selected.Model, _settings.RootWorkspacePath);
            ApplyFilters();
        });
    }

    public async Task ApplyBatchUpdateAsync(
        IReadOnlyList<Guid> projectIds,
        ProjectStatus? newStatus = null,
        ProjectPriority? newPriority = null,
        ProjectCategory? newCategory = null,
        bool? isPinned = null,
        bool moveDirectoryOnCategoryChange = true,
        string? newCustomCategoryId = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var root = _settings.RootWorkspacePath;
        if (projectIds.Count == 0 || string.IsNullOrWhiteSpace(root))
        {
            return;
        }

        var updatedEntries = await _workspaceService.UpdateProjectsBatchAsync(
            root,
            projectIds,
            newStatus,
            newPriority,
            newCategory,
            isPinned,
            _settings.UseCategorySubfolders,
            moveDirectoryOnCategoryChange,
            newCustomCategoryId,
            cancellationToken).ConfigureAwait(false);

        var updatedMap = updatedEntries.ToDictionary(static e => e.Id);
        var selectedId = SelectedProject?.Id;

        _dispatcher.Enqueue(() =>
        {
            foreach (var vm in _allProjects)
            {
                if (updatedMap.TryGetValue(vm.Id, out var updated))
                {
                    vm.UpdateFromModel(updated, root);
                }
            }

            if (selectedId.HasValue && updatedMap.ContainsKey(selectedId.Value))
            {
                PopulateEditorFields(SelectedProject);
            }

            UpdateCounters();
            ApplyFilters();

            var label = newStatus.HasValue
                ? $"статус «{ProjectItemViewModel.FormatStatus(newStatus.Value)}»"
                : newPriority.HasValue
                    ? $"приоритет «{ProjectItemViewModel.FormatPriority(newPriority.Value)}»"
                    : newCategory.HasValue || !string.IsNullOrWhiteSpace(newCustomCategoryId)
                        ? $"тип «{_templateService.GetMetadata(newCategory ?? ProjectCategory.Custom, newCustomCategoryId).DisplayName}»"
                        : isPinned.HasValue
                            ? (isPinned.Value ? "закрепление" : "открепление")
                            : "изменения";
            StatusMessage = $"Применено ({label}) для проектов: {updatedEntries.Count}";
        });

        if (selectedId.HasValue && updatedMap.ContainsKey(selectedId.Value))
        {
            await LoadSelectedProjectDetailsAsync(SelectedProject, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task DeleteProjectsBatchAsync(
        IReadOnlyList<Guid> projectIds,
        bool deleteFilesFromDisk,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var root = _settings.RootWorkspacePath;
        if (projectIds.Count == 0 || string.IsNullOrWhiteSpace(root))
        {
            return;
        }

        var selectedId = SelectedProject?.Id;
        await _workspaceService.RemoveProjectsBatchAsync(
            root,
            projectIds,
            deleteFilesFromDisk,
            cancellationToken).ConfigureAwait(false);

        if (selectedId.HasValue && projectIds.Contains(selectedId.Value))
        {
            _dispatcher.Enqueue(() => SelectedProject = null);
        }

        await RefreshWorkspaceAsync(importUnregistered: false, cancellationToken).ConfigureAwait(false);
        _dispatcher.Enqueue(() => StatusMessage = deleteFilesFromDisk
            ? $"Удалено с диска проектов: {projectIds.Count}"
            : $"Убрано из списка проектов: {projectIds.Count} (файлы сохранены)");
    }

    public void OpenProjectInExplorer(ProjectItemViewModel? project)
    {
        if (project is { DirectoryExists: true })
        {
            _launcher.OpenFolderInExplorer(project.FullPath);
        }
    }

    public void OpenProjectInVsCode(ProjectItemViewModel? project)
    {
        if (project is { DirectoryExists: true } && !_launcher.OpenInVsCode(project.FullPath))
        {
            StatusMessage = "Не удалось запустить VS Code (проверь PATH)";
        }
    }

    public void OpenProjectInTerminal(ProjectItemViewModel? project)
    {
        if (project is { DirectoryExists: true })
        {
            _launcher.OpenTerminal(project.FullPath);
        }
    }

    public async Task DeleteSelectedProjectAsync(bool deleteFilesFromDisk, CancellationToken cancellationToken = default)
    {
        var selected = SelectedProject;
        if (selected is null)
        {
            return;
        }

        var deletedName = selected.Name;
        await _workspaceService.RemoveProjectAsync(
            _settings.RootWorkspacePath,
            selected.Id,
            deleteFilesFromDisk,
            cancellationToken).ConfigureAwait(false);

        _dispatcher.Enqueue(() => SelectedProject = null);
        await RefreshWorkspaceAsync(importUnregistered: false, cancellationToken).ConfigureAwait(false);
        _dispatcher.Enqueue(() => StatusMessage = deleteFilesFromDisk
            ? $"Проект «{deletedName}» удалён с диска"
            : $"Проект «{deletedName}» убран из списка (файлы сохранены)");
    }

    public async Task OpenDirectoryEntryAsync(FileEntryInfo entry)
    {
        if (entry.IsDirectory)
        {
            await LoadDirectoryEntriesAsync(entry.FullPath).ConfigureAwait(false);
        }
        else
        {
            _launcher.OpenWithDefaultApp(entry.FullPath);
        }
    }

    [RelayCommand]
    public async Task NavigateUpDirectoryAsync()
    {
        var selected = SelectedProject;
        if (selected is null || string.IsNullOrWhiteSpace(CurrentBrowsePath))
        {
            return;
        }

        var parent = Path.GetDirectoryName(CurrentBrowsePath);
        if (string.IsNullOrEmpty(parent) || !PathSanitizer.IsSubPathOf(selected.FullPath, parent))
        {
            return;
        }

        await LoadDirectoryEntriesAsync(parent).ConfigureAwait(false);
    }

    [RelayCommand]
    private void OpenWorkspaceInExplorer()
    {
        if (!string.IsNullOrWhiteSpace(WorkspaceRootPath))
        {
            Directory.CreateDirectory(WorkspaceRootPath);
            _launcher.OpenFolderInExplorer(WorkspaceRootPath);
        }
    }

    [RelayCommand]
    private void OpenSelectedInExplorer()
    {
        if (SelectedProject is { DirectoryExists: true } proj)
        {
            _launcher.OpenFolderInExplorer(proj.FullPath);
        }
    }

    [RelayCommand]
    private void OpenSelectedInVsCode()
    {
        if (SelectedProject is { DirectoryExists: true } proj)
        {
            if (!_launcher.OpenInVsCode(proj.FullPath))
            {
                StatusMessage = "Не удалось запустить VS Code (проверь PATH)";
            }
        }
    }

    [RelayCommand]
    private void OpenSelectedInTerminal()
    {
        if (SelectedProject is { DirectoryExists: true } proj)
        {
            _launcher.OpenTerminal(proj.FullPath);
        }
    }

    private void PopulateEditorFields(ProjectItemViewModel? project)
    {
        SelectedProjectTasks.Clear();

        if (project is null)
        {
            EditableDescription = string.Empty;
            EditableNotes = string.Empty;
            EditableTagsText = string.Empty;
            CurrentBrowsePath = string.Empty;
            CanNavigateUp = false;
            CurrentDirectoryEntries.Clear();
            return;
        }

        EditableDescription = project.Model.Description;
        EditableNotes = project.Model.Notes;
        EditableTagsText = string.Join(", ", project.Model.Tags);
        EditableStatus = project.Model.Status;
        EditablePriority = project.Model.Priority;

        foreach (var task in project.Model.Tasks)
        {
            SelectedProjectTasks.Add(new ProjectTaskViewModel(task));
        }
    }

    private async Task LoadSelectedProjectDetailsAsync(ProjectItemViewModel? project, CancellationToken externalToken = default)
    {
        if (project is null)
        {
            return;
        }

        var cts = ResetCts(ref _selectionCts, externalToken);
        var token = cts.Token;

        try
        {
            var statsTask = _inspectorService.GetRuntimeStatsAsync(project.FullPath, token);
            var entriesTask = _inspectorService.ListChildrenAsync(project.FullPath, includeHidden: false, token);

            await Task.WhenAll(statsTask, entriesTask).ConfigureAwait(false);

            if (token.IsCancellationRequested)
            {
                return;
            }

            var stats = statsTask.Result;
            var entries = entriesTask.Result;

            _dispatcher.Enqueue(() =>
            {
                if (SelectedProject?.Id != project.Id)
                {
                    return;
                }

                project.ApplyRuntimeStats(stats);
                CurrentBrowsePath = project.FullPath;
                CanNavigateUp = false;
                ReplaceDirectoryEntries(entries);
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by another selection.
        }
    }

    private async Task LoadDirectoryEntriesAsync(string directoryPath, CancellationToken externalToken = default)
    {
        var selected = SelectedProject;
        if (selected is null)
        {
            return;
        }

        var cts = ResetCts(ref _selectionCts, externalToken);
        var token = cts.Token;

        try
        {
            var entries = await _inspectorService.ListChildrenAsync(directoryPath, includeHidden: false, token)
                .ConfigureAwait(false);

            if (token.IsCancellationRequested)
            {
                return;
            }

            _dispatcher.Enqueue(() =>
            {
                if (SelectedProject?.Id != selected.Id)
                {
                    return;
                }

                CurrentBrowsePath = directoryPath;
                CanNavigateUp = !string.Equals(
                    Path.GetFullPath(directoryPath).TrimEnd(Path.DirectorySeparatorChar),
                    Path.GetFullPath(selected.FullPath).TrimEnd(Path.DirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase);
                ReplaceDirectoryEntries(entries);
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded.
        }
    }

    private void ReplaceDirectoryEntries(IReadOnlyList<FileEntryInfo> entries)
    {
        CurrentDirectoryEntries.Clear();
        foreach (var entry in entries)
        {
            CurrentDirectoryEntries.Add(entry);
        }
    }

    private void ApplyFilters()
    {
        var query = SearchQuery.Trim();
        var categoryKeyFilter = SelectedCategoryKeyFilter;
        var statusFilter = SelectedStatusFilter;
        var pinnedOnly = ShowPinnedOnly;

        var filtered = _allProjects
            .Where(p =>
            {
                if (pinnedOnly && !p.IsPinned) return false;
                if (!string.IsNullOrEmpty(categoryKeyFilter) && !string.Equals(p.CategoryKey, categoryKeyFilter, StringComparison.OrdinalIgnoreCase)) return false;
                if (statusFilter.HasValue && p.Status != statusFilter.Value) return false;
                if (string.IsNullOrEmpty(query)) return true;

                return p.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                       || p.Description.Contains(query, StringComparison.OrdinalIgnoreCase)
                       || p.TagsSummary.Contains(query, StringComparison.OrdinalIgnoreCase)
                       || p.CategoryDisplayName.Contains(query, StringComparison.OrdinalIgnoreCase);
            })
            .OrderByDescending(static p => p.IsPinned)
            .ThenByDescending(static p => p.Model.UpdatedAtUtc)
            .ToList();

        SyncFilteredProjects(filtered);
        OnPropertyChanged(nameof(HasNoFilteredProjects));
    }

    private void SyncFilteredProjects(IReadOnlyList<ProjectItemViewModel> targetOrder)
    {
        if (targetOrder.Count == 0)
        {
            if (FilteredProjects.Count > 0)
            {
                FilteredProjects.Clear();
            }
            return;
        }

        var targetSet = new HashSet<ProjectItemViewModel>(targetOrder);
        for (var i = FilteredProjects.Count - 1; i >= 0; i--)
        {
            if (!targetSet.Contains(FilteredProjects[i]))
            {
                FilteredProjects.RemoveAt(i);
            }
        }

        for (var targetIndex = 0; targetIndex < targetOrder.Count; targetIndex++)
        {
            var desired = targetOrder[targetIndex];
            if (targetIndex < FilteredProjects.Count && ReferenceEquals(FilteredProjects[targetIndex], desired))
            {
                continue;
            }

            var currentIndex = FilteredProjects.IndexOf(desired);
            if (currentIndex >= 0)
            {
                FilteredProjects.Move(currentIndex, targetIndex);
            }
            else
            {
                FilteredProjects.Insert(targetIndex, desired);
            }
        }
    }

    private void UpdateCounters()
    {
        var total = _allProjects.Count;
        var planned = 0;
        var inProgress = 0;

        foreach (var project in _allProjects)
        {
            if (project.Status == ProjectStatus.Planned) planned++;
            else if (project.Status == ProjectStatus.InProgress) inProgress++;
        }

        TotalProjectsCount = total;
        PlannedProjectsCount = planned;
        InProgressProjectsCount = inProgress;
    }

    private IProgress<TransferProgress> CreateTransferProgressReporter()
    {
        return new Progress<TransferProgress>(p =>
        {
            var percent = p.TotalBytes > 0
                ? Math.Clamp((double)p.ProcessedBytes / p.TotalBytes * 100.0, 0, 100)
                : p.TotalFiles > 0
                    ? Math.Clamp((double)p.ProcessedFiles / p.TotalFiles * 100.0, 0, 100)
                    : 0;

            _dispatcher.Enqueue(() =>
            {
                TransferProgressPercent = percent;
                TransferStatusText = $"{p.CurrentItemName} ({p.ProcessedFiles}/{p.TotalFiles})";
            });
        });
    }

    private void OnWorkspaceChangedExternally(object? sender, EventArgs e)
    {
        if (_disposed || IsTransferring)
        {
            return;
        }

        _ = RefreshWorkspaceAsync(importUnregistered: true);
    }

    private static CancellationTokenSource ResetCts(ref CancellationTokenSource? field, CancellationToken externalToken)
    {
        field?.Cancel();
        field?.Dispose();
        field = externalToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(externalToken)
            : new CancellationTokenSource();
        return field;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _watcherService.WorkspaceChanged -= OnWorkspaceChangedExternally;
        AppearanceChanged = null;
        CategoriesChanged = null;
        UpdateInstallLaunched = null;

        _refreshCts?.Cancel();
        _refreshCts?.Dispose();
        _refreshCts = null;

        _selectionCts?.Cancel();
        _selectionCts?.Dispose();
        _selectionCts = null;

        _transferCts?.Cancel();
        _transferCts?.Dispose();
        _transferCts = null;

        _updateCts?.Cancel();
        _updateCts?.Dispose();
        _updateCts = null;

        _searchDebounceCts?.Cancel();
        _searchDebounceCts?.Dispose();
        _searchDebounceCts = null;

        _allProjects.Clear();
        FilteredProjects.Clear();
        CurrentDirectoryEntries.Clear();
        SelectedProjectTasks.Clear();
    }
}
