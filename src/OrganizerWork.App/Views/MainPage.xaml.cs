using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using OrganizerWork.App.Dialogs;
using OrganizerWork.App.Services;
using OrganizerWork.Core.Models;
using OrganizerWork.Core.Services;
using OrganizerWork.Core.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace OrganizerWork.App.Views;

public sealed partial class MainPage : Page, IDisposable
{
    private readonly ProjectTemplateService _templateService;
    private readonly IntPtr _ownerHwnd;
    private bool _isSyncingCombos;
    private bool _isSyncingListSelection;
    private Guid? _contextTargetProjectId;
    private bool _contextUsesBulkSelection;
    private bool _disposed;

    public MainPage(
        IntPtr ownerHwnd,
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
        _ownerHwnd = ownerHwnd;
        _templateService = templateService;

        ViewModel = new MainViewModel(
            dataStore,
            templateService,
            detectorService,
            workspaceService,
            inspectorService,
            watcherService,
            new WinUiDispatcher(DispatcherQueue),
            launcher,
            settingsPathOverride: null,
            updateService: updateService,
            currentAppVersion: appVersion);

        InitializeComponent();

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.AppearanceChanged += OnViewModelAppearanceChanged;
        ViewModel.CategoriesChanged += OnViewModelCategoriesChanged;
        ViewModel.UpdateInstallLaunched += OnViewModelUpdateInstallLaunched;
        Loaded += OnPageLoaded;

        RebuildCategoryFilters();
        RebuildCategoryMenus();
    }

    public MainViewModel ViewModel { get; }
    public UIElement TitleBarElement => AppTitleBar;
    public Border[] GlassPanels => [LeftSidebarPanel, WorkspaceDropSurface, RightInspectorPanel];

    public event EventHandler<UiAppearanceSettings>? AppearanceRequested;
    public event EventHandler? UpdateInstallRequested;

    private async void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnPageLoaded;
        await ViewModel.InitializeAsync();
    }

    private void OnViewModelAppearanceChanged(object? sender, EventArgs e) =>
        AppearanceRequested?.Invoke(this, ViewModel.AppearanceSettings);

    private void OnViewModelCategoriesChanged(object? sender, EventArgs e)
    {
        RebuildCategoryFilters();
        RebuildCategoryMenus();
    }

    private void OnViewModelUpdateInstallLaunched(object? sender, EventArgs e) =>
        UpdateInstallRequested?.Invoke(this, EventArgs.Empty);

    private void OnUpdateBannerClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton)
        {
            ViewModel.DismissUpdateBanner();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.SelectedProject))
        {
            SyncStatusAndPriorityCombos();
            SyncProjectsListSelectionFromViewModel();
        }
        else if (e.PropertyName == nameof(MainViewModel.EditableStatus)
                 || e.PropertyName == nameof(MainViewModel.EditablePriority))
        {
            SyncStatusAndPriorityCombos();
        }
    }

    private void SyncProjectsListSelectionFromViewModel()
    {
        if (_isSyncingListSelection || ProjectsListView.SelectionMode == ListViewSelectionMode.Multiple)
        {
            return;
        }

        _isSyncingListSelection = true;
        try
        {
            if (ProjectsListView.SelectedItems.Count <= 1
                && !ReferenceEquals(ProjectsListView.SelectedItem, ViewModel.SelectedProject))
            {
                ProjectsListView.SelectedItem = ViewModel.SelectedProject;
                ViewModel.MultiSelectedCount = ProjectsListView.SelectedItems.Count;
            }
        }
        finally
        {
            _isSyncingListSelection = false;
        }
    }

    private void SyncStatusAndPriorityCombos()
    {
        _isSyncingCombos = true;
        try
        {
            SelectComboByTag(EditStatusCombo, ViewModel.EditableStatus.ToString());
            SelectComboByTag(EditPriorityCombo, ViewModel.EditablePriority.ToString());
        }
        finally
        {
            _isSyncingCombos = false;
        }
    }

    private static void SelectComboByTag(ComboBox combo, string tag)
    {
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem item && string.Equals(item.Tag as string, tag, StringComparison.Ordinal))
            {
                combo.SelectedIndex = i;
                return;
            }
        }
    }

    private void OnCategoryFilterSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CategoryFilterList.SelectedItem is not ListViewItem item || item.Tag is not string tag)
        {
            return;
        }

        if (tag == "ALL")
        {
            ViewModel.ShowPinnedOnly = false;
            ViewModel.SelectedCategoryKeyFilter = null;
            return;
        }

        if (tag == "PINNED")
        {
            ViewModel.SelectedCategoryKeyFilter = null;
            ViewModel.ShowPinnedOnly = true;
            return;
        }

        ViewModel.ShowPinnedOnly = false;
        ViewModel.SelectedCategoryKeyFilter = tag;
    }

    private void RebuildCategoryFilters()
    {
        var previousTag = (CategoryFilterList.SelectedItem as ListViewItem)?.Tag as string ?? "ALL";

        while (CategoryFilterList.Items.Count > 2)
        {
            CategoryFilterList.Items.RemoveAt(CategoryFilterList.Items.Count - 1);
        }

        foreach (var cat in _templateService.GetAllCategories())
        {
            var icon = new FontIcon
            {
                Glyph = cat.Glyph,
                FontSize = 14,
                Foreground = LiquidGlassThemeService.GetCachedBrush(cat.AccentHex, "#2F81F7")
            };

            var text = new TextBlock
            {
                Text = cat.DisplayName,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10
            };
            row.Children.Add(icon);
            row.Children.Add(text);

            CategoryFilterList.Items.Add(new ListViewItem
            {
                Tag = cat.Key,
                Content = row
            });
        }

        var restored = false;
        foreach (var obj in CategoryFilterList.Items)
        {
            if (obj is ListViewItem lvi && string.Equals(lvi.Tag as string, previousTag, StringComparison.OrdinalIgnoreCase))
            {
                CategoryFilterList.SelectedItem = lvi;
                restored = true;
                break;
            }
        }

        if (!restored && CategoryFilterList.Items.Count > 0)
        {
            CategoryFilterList.SelectedIndex = 0;
        }
    }

    private void RebuildCategoryMenus()
    {
        ClearMenuItems(CtxCategorySubMenu.Items);
        ClearMenuItems(BulkCategoryFlyout.Items);

        foreach (var cat in _templateService.GetAllCategories())
        {
            CtxCategorySubMenu.Items.Add(CreateCategoryFlyoutItem(cat));
            BulkCategoryFlyout.Items.Add(CreateCategoryFlyoutItem(cat));
        }
    }

    private MenuFlyoutItem CreateCategoryFlyoutItem(CategoryMetadata cat)
    {
        var item = new MenuFlyoutItem
        {
            Text = cat.DisplayName,
            Tag = cat.Key,
            Icon = new FontIcon
            {
                Glyph = cat.Glyph,
                Foreground = LiquidGlassThemeService.GetCachedBrush(cat.AccentHex, "#2F81F7")
            }
        };
        item.Click += OnBatchCategoryMenuClick;
        return item;
    }

    private void ClearMenuItems(IList<MenuFlyoutItemBase> items)
    {
        foreach (var item in items)
        {
            if (item is MenuFlyoutItem menuItem)
            {
                menuItem.Click -= OnBatchCategoryMenuClick;
            }
        }

        items.Clear();
    }

    private void OnStatusFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StatusFilterCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string tag)
        {
            return;
        }

        ViewModel.SelectedStatusFilter = tag == "ALL"
            ? null
            : Enum.TryParse<ProjectStatus>(tag, out var status) ? status : null;
    }

    private async void OnNewProjectClick(object sender, RoutedEventArgs e)
    {
        var dialog = new NewProjectDialog(
            _templateService,
            ViewModel.WorkspaceRootPath,
            ViewModel.UseCategorySubfolders,
            ViewModel.DefaultDropMode)
        {
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.CreateProjectAsync(
                dialog.ProjectName,
                dialog.SelectedCategory,
                dialog.SelectedStatus,
                dialog.SelectedPriority,
                dialog.Description,
                dialog.Tags,
                dialog.CustomSubfolders,
                dialog.CreateReadme,
                dialog.CreateGitIgnore,
                dialog.SelectedCustomCategoryId);
        }
    }

    private async void OnImportFolderClick(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, _ownerHwnd);

        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null)
        {
            await PromptAndImportPathsAsync([folder.Path]);
        }
    }

    private async Task PromptAndImportPathsAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return;
        }

        var detection = ViewModel.DetectDroppedItems(paths);
        var dialog = new NewProjectDialog(
            _templateService,
            ViewModel.WorkspaceRootPath,
            ViewModel.UseCategorySubfolders,
            ViewModel.DefaultDropMode,
            paths,
            detection)
        {
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.ImportDroppedItemsAsProjectAsync(
                dialog.DroppedPaths,
                dialog.ProjectName,
                dialog.SelectedCategory,
                dialog.SelectedStatus,
                dialog.SelectedPriority,
                dialog.Description,
                dialog.Tags,
                dialog.SelectedTransferMode,
                dialog.CreateTemplateSubfolders,
                dialog.CreateReadme,
                dialog.CreateGitIgnore,
                dialog.ExtractZipArchive,
                dialog.SelectedCustomCategoryId);
        }
    }

    private async void OnScanWorkspaceClick(object sender, RoutedEventArgs e) =>
        await ViewModel.RefreshWorkspaceAsync(importUnregistered: true);

    private async void OnSettingsClick(object sender, RoutedEventArgs e) =>
        await OpenSettingsDialogAsync(initialTabIndex: 0);

    private async void OnAppearanceSettingsClick(object sender, RoutedEventArgs e) =>
        await OpenSettingsDialogAsync(initialTabIndex: 1);

    private async Task OpenSettingsDialogAsync(int initialTabIndex)
    {
        var dialog = new SettingsDialog(
            _ownerHwnd,
            ViewModel)
        {
            XamlRoot = XamlRoot
        };
        dialog.SelectTab(initialTabIndex);

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        await ViewModel.SaveAllSettingsAsync(
            dialog.WorkspacePath,
            dialog.UseCategorySubfolders,
            dialog.DefaultDropMode,
            dialog.BuildAppearanceSettings(),
            dialog.CustomCategories);
    }

    private void OnWorkspaceDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Импортировать как проект";
            GlobalDropBanner.BorderBrush = (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"];
        }
        else
        {
            e.AcceptedOperation = DataPackageOperation.None;
        }
    }

    private void OnWorkspaceDragLeave(object sender, DragEventArgs e)
    {
        GlobalDropBanner.BorderBrush = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"];
    }

    private async void OnWorkspaceDrop(object sender, DragEventArgs e)
    {
        GlobalDropBanner.BorderBrush = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"];

        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var items = await e.DataView.GetStorageItemsAsync();
        var paths = items.Select(static i => i.Path).Where(static p => !string.IsNullOrWhiteSpace(p)).ToList();
        await PromptAndImportPathsAsync(paths);
    }

    private void OnProjectFilesDragOver(object sender, DragEventArgs e)
    {
        if (ViewModel.SelectedProject is not null && e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Добавить в проект";
            ProjectFilesDropZone.Opacity = 0.85;
        }
        else
        {
            e.AcceptedOperation = DataPackageOperation.None;
        }
    }

    private void OnProjectFilesDragLeave(object sender, DragEventArgs e)
    {
        ProjectFilesDropZone.Opacity = 1.0;
    }

    private async void OnProjectFilesDrop(object sender, DragEventArgs e)
    {
        ProjectFilesDropZone.Opacity = 1.0;
        var selected = ViewModel.SelectedProject;
        if (selected is null || !e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var items = await e.DataView.GetStorageItemsAsync();
        var paths = items.Select(static i => i.Path).Where(static p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (paths.Count == 0)
        {
            return;
        }

        var targetSubfolder = ComputeRelativeBrowseSubfolder(selected);
        await ViewModel.DropFilesIntoSelectedProjectAsync(
            paths,
            targetSubfolder,
            ViewModel.DefaultDropMode,
            extractZipArchive: false);
    }

    private async void OnPickFilesForProjectClick(object sender, RoutedEventArgs e)
    {
        var selected = ViewModel.SelectedProject;
        if (selected is null)
        {
            return;
        }

        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, _ownerHwnd);

        var files = await picker.PickMultipleFilesAsync();
        if (files is null || files.Count == 0)
        {
            return;
        }

        var paths = files.Select(static f => f.Path).ToList();
        var targetSubfolder = ComputeRelativeBrowseSubfolder(selected);

        await ViewModel.DropFilesIntoSelectedProjectAsync(
            paths,
            targetSubfolder,
            ViewModel.DefaultDropMode,
            extractZipArchive: false);
    }

    private string? ComputeRelativeBrowseSubfolder(ProjectItemViewModel project)
    {
        if (string.IsNullOrWhiteSpace(ViewModel.CurrentBrowsePath)
            || !PathSanitizer.IsSubPathOf(project.FullPath, ViewModel.CurrentBrowsePath))
        {
            return null;
        }

        var rel = Path.GetRelativePath(project.FullPath, ViewModel.CurrentBrowsePath);
        return rel == "." ? null : rel;
    }

    private async void OnCreateSubfolderClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedProject is null)
        {
            return;
        }

        var nameBox = new TextBox
        {
            PlaceholderText = "Например: assets/models или plugins"
        };

        var dialog = new ContentDialog
        {
            Title = "Новая подпапка в проекте",
            Content = nameBox,
            PrimaryButtonText = "Создать",
            CloseButtonText = "Отмена",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
        {
            await ViewModel.CreateSubfolderInSelectedAsync(nameBox.Text);
        }
    }

    private async void OnDirectoryEntryClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is FileEntryInfo entry)
        {
            await ViewModel.OpenDirectoryEntryAsync(entry);
        }
    }

    private async void OnRecreateDirectoryClick(object sender, RoutedEventArgs e) =>
        await ViewModel.RecreateSelectedDirectoryAsync();

    private async void OnEditProjectClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedProject is { } selected)
        {
            await EditProjectAsync(selected);
        }
    }

    private async Task EditProjectAsync(ProjectItemViewModel project)
    {
        ViewModel.SelectedProject = project;

        try
        {
            var dialog = new EditProjectDialog(
                _templateService,
                ViewModel.WorkspaceRootPath,
                ViewModel.UseCategorySubfolders,
                project.Model)
            {
                XamlRoot = XamlRoot
            };

            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            await ViewModel.UpdateSelectedProjectFullAsync(
                dialog.ProjectName,
                dialog.SelectedCategory,
                dialog.SelectedStatus,
                dialog.SelectedPriority,
                dialog.Description,
                dialog.Notes,
                dialog.Tags,
                dialog.MoveDirectoryOnDisk,
                dialog.AddMissingCategorySubfolders,
                dialog.SelectedCustomCategoryId);
        }
        catch (Exception ex)
        {
            await ShowErrorDialogAsync("Не удалось отредактировать проект", ex.Message);
        }
    }

    private async void OnDeleteProjectClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedProject is { } selected)
        {
            await ConfirmAndDeleteProjectsAsync([selected.Id], $"Убрать проект «{selected.Name}» из органайзера?");
        }
    }

    private async void OnBatchDeleteClick(object sender, RoutedEventArgs e)
    {
        var ids = GetListSelectedIds();
        if (ids.Count > 0)
        {
            await ConfirmAndDeleteProjectsAsync(ids, $"Убрать выбранные проекты ({ids.Count} шт.) из органайзера?");
        }
    }

    private async Task ConfirmAndDeleteProjectsAsync(IReadOnlyList<Guid> ids, string promptText)
    {
        if (ids.Count == 0)
        {
            return;
        }

        var deleteFilesCheck = new CheckBox
        {
            Content = ids.Count == 1
                ? "Также удалить папку проекта с диска (необратимо)"
                : "Также удалить папки всех выбранных проектов с диска (необратимо)",
            IsChecked = false
        };

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            Text = promptText,
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(deleteFilesCheck);

        var dialog = new ContentDialog
        {
            Title = ids.Count == 1 ? "Удаление проекта" : "Массовое удаление проектов",
            Content = panel,
            PrimaryButtonText = "Удалить",
            CloseButtonText = "Отмена",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.DeleteProjectsBatchAsync(ids, deleteFilesCheck.IsChecked == true);
            ViewModel.IsMultiSelectMode = false;
        }
    }

    private void OnProjectsSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingListSelection)
        {
            return;
        }

        _isSyncingListSelection = true;
        try
        {
            var count = ProjectsListView.SelectedItems.Count;
            ViewModel.MultiSelectedCount = count;

            if (count == 0)
            {
                ViewModel.SelectedProject = null;
            }
            else if (count == 1)
            {
                ViewModel.SelectedProject = ProjectsListView.SelectedItems[0] as ProjectItemViewModel;
            }
            else if (e.AddedItems.OfType<ProjectItemViewModel>().LastOrDefault() is { } latest)
            {
                ViewModel.SelectedProject = latest;
            }
        }
        finally
        {
            _isSyncingListSelection = false;
        }
    }

    private void OnMultiSelectToggleChanged(object sender, RoutedEventArgs e)
    {
        var isMulti = MultiSelectToggle.IsChecked == true;
        ProjectsListView.SelectionMode = isMulti
            ? ListViewSelectionMode.Multiple
            : ListViewSelectionMode.Extended;

        if (!isMulti && ProjectsListView.SelectedItems.Count > 1)
        {
            _isSyncingListSelection = true;
            try
            {
                var active = ViewModel.SelectedProject;
                ProjectsListView.SelectedItems.Clear();
                if (active is not null)
                {
                    ProjectsListView.SelectedItem = active;
                }

                ViewModel.MultiSelectedCount = ProjectsListView.SelectedItems.Count;
            }
            finally
            {
                _isSyncingListSelection = false;
            }
        }
    }

    private void OnSelectAllProjectsClick(object sender, RoutedEventArgs e)
    {
        if (ProjectsListView.SelectionMode != ListViewSelectionMode.Multiple)
        {
            ViewModel.IsMultiSelectMode = true;
        }

        ProjectsListView.SelectAll();
    }

    private void OnClearProjectSelectionClick(object sender, RoutedEventArgs e)
    {
        ProjectsListView.SelectedItems.Clear();
        ViewModel.IsMultiSelectMode = false;
        ViewModel.MultiSelectedCount = 0;
    }

    private void OnProjectCardRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not ProjectItemViewModel project)
        {
            return;
        }

        e.Handled = true;
        var selectedCount = ProjectsListView.SelectedItems.Count;
        var isInMultiSelection = selectedCount > 1 && ProjectsListView.SelectedItems.Contains(project);

        if (isInMultiSelection)
        {
            _contextUsesBulkSelection = true;
            _contextTargetProjectId = null;
            CtxHeaderItem.Text = $"Выбрано проектов: {selectedCount}";
            SetSingleContextItemsVisibility(Visibility.Collapsed);
            CtxMultiSelectItem.Visibility = Visibility.Collapsed;
        }
        else
        {
            _contextUsesBulkSelection = false;
            _contextTargetProjectId = project.Id;
            if (ProjectsListView.SelectionMode != ListViewSelectionMode.Multiple)
            {
                ProjectsListView.SelectedItem = project;
            }

            CtxHeaderItem.Text = project.Name;
            SetSingleContextItemsVisibility(Visibility.Visible);
            CtxMultiSelectItem.Visibility = ProjectsListView.SelectionMode == ListViewSelectionMode.Multiple
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        ProjectContextFlyout.ShowAt(element, e.GetPosition(element));
    }

    private void SetSingleContextItemsVisibility(Visibility visibility)
    {
        CtxEditItem.Visibility = visibility;
        CtxLaunchSeparator.Visibility = visibility;
        CtxExplorerItem.Visibility = visibility;
        CtxVsCodeItem.Visibility = visibility;
        CtxTerminalItem.Visibility = visibility;
    }

    private void OnContextFlyoutClosed(object? sender, object e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            _contextTargetProjectId = null;
            _contextUsesBulkSelection = false;
        });
    }

    private async void OnContextEditClick(object sender, RoutedEventArgs e)
    {
        var target = ResolveSingleContextProject();
        if (target is not null)
        {
            await EditProjectAsync(target);
        }
    }

    private async void OnBatchStatusMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: string tag }
            || !Enum.TryParse<ProjectStatus>(tag, out var status))
        {
            return;
        }

        var ids = ResolveActionTargetIds();
        if (ids.Count > 0)
        {
            await ViewModel.ApplyBatchUpdateAsync(ids, newStatus: status);
        }
    }

    private async void OnBatchPriorityMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: string tag }
            || !Enum.TryParse<ProjectPriority>(tag, out var priority))
        {
            return;
        }

        var ids = ResolveActionTargetIds();
        if (ids.Count > 0)
        {
            await ViewModel.ApplyBatchUpdateAsync(ids, newPriority: priority);
        }
    }

    private async void OnBatchCategoryMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: string tag })
        {
            return;
        }

        var meta = _templateService.GetMetadataByKey(tag);
        if (meta is null)
        {
            return;
        }

        var ids = ResolveActionTargetIds();
        if (ids.Count == 0)
        {
            return;
        }

        try
        {
            await ViewModel.ApplyBatchUpdateAsync(
                ids,
                newCategory: meta.Category,
                moveDirectoryOnCategoryChange: true,
                newCustomCategoryId: meta.CustomCategoryId);
        }
        catch (Exception ex)
        {
            await ShowErrorDialogAsync("Не удалось перенести проекты в новую категорию", ex.Message);
        }
    }

    private async void OnBatchPinMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: string tag })
        {
            return;
        }

        var ids = GetListSelectedIds();
        if (ids.Count > 0)
        {
            await ViewModel.ApplyBatchUpdateAsync(ids, isPinned: tag == "Pin");
        }
    }

    private async void OnContextPinClick(object sender, RoutedEventArgs e)
    {
        var ids = ResolveActionTargetIds();
        if (ids.Count == 0)
        {
            return;
        }

        if (ids.Count == 1)
        {
            var item = ViewModel.FilteredProjects.FirstOrDefault(p => p.Id == ids[0]);
            var targetPin = item is not null ? !item.IsPinned : true;
            await ViewModel.ApplyBatchUpdateAsync(ids, isPinned: targetPin);
        }
        else
        {
            var anyUnpinned = ProjectsListView.SelectedItems
                .OfType<ProjectItemViewModel>()
                .Any(static p => !p.IsPinned);
            await ViewModel.ApplyBatchUpdateAsync(ids, isPinned: anyUnpinned);
        }
    }

    private void OnContextExplorerClick(object sender, RoutedEventArgs e) =>
        ViewModel.OpenProjectInExplorer(ResolveSingleContextProject());

    private void OnContextVsCodeClick(object sender, RoutedEventArgs e) =>
        ViewModel.OpenProjectInVsCode(ResolveSingleContextProject());

    private void OnContextTerminalClick(object sender, RoutedEventArgs e) =>
        ViewModel.OpenProjectInTerminal(ResolveSingleContextProject());

    private void OnContextStartMultiSelectClick(object sender, RoutedEventArgs e)
    {
        var target = ResolveSingleContextProject();
        ViewModel.IsMultiSelectMode = true;
        if (target is not null && !ProjectsListView.SelectedItems.Contains(target))
        {
            ProjectsListView.SelectedItems.Add(target);
        }
    }

    private async void OnContextDeleteClick(object sender, RoutedEventArgs e)
    {
        var ids = ResolveActionTargetIds();
        if (ids.Count == 0)
        {
            return;
        }

        var prompt = ids.Count == 1
            ? $"Убрать проект «{ResolveSingleContextProject()?.Name ?? "проект"}» из органайзера?"
            : $"Убрать выбранные проекты ({ids.Count} шт.) из органайзера?";
        await ConfirmAndDeleteProjectsAsync(ids, prompt);
    }

    private IReadOnlyList<Guid> GetListSelectedIds() =>
        ProjectsListView.SelectedItems
            .OfType<ProjectItemViewModel>()
            .Select(static p => p.Id)
            .ToList();

    private IReadOnlyList<Guid> ResolveActionTargetIds()
    {
        if (_contextUsesBulkSelection)
        {
            return GetListSelectedIds();
        }

        if (_contextTargetProjectId is { } ctxId)
        {
            return [ctxId];
        }

        var selectedIds = GetListSelectedIds();
        if (selectedIds.Count > 0)
        {
            return selectedIds;
        }

        return ViewModel.SelectedProject is { } sel ? [sel.Id] : [];
    }

    private ProjectItemViewModel? ResolveSingleContextProject()
    {
        if (_contextTargetProjectId is { } ctxId)
        {
            return ViewModel.FilteredProjects.FirstOrDefault(p => p.Id == ctxId);
        }

        return ViewModel.SelectedProject;
    }

    private async Task ShowErrorDialogAsync(string title, string message)
    {
        var errorDialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = "ОК",
            XamlRoot = XamlRoot
        };
        await errorDialog.ShowAsync();
    }

    private async void OnNewTaskKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            await ViewModel.AddTaskToSelectedAsync();
        }
    }

    private async void OnTaskCheckClick(object sender, RoutedEventArgs e) =>
        await ViewModel.SaveSelectedProjectMetadataAsync();

    private async void OnRemoveTaskClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ProjectTaskViewModel task })
        {
            await ViewModel.RemoveTaskFromSelectedAsync(task);
        }
    }

    private void OnEditStatusChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingCombos)
        {
            return;
        }

        if (EditStatusCombo.SelectedItem is ComboBoxItem { Tag: string tag }
            && Enum.TryParse<ProjectStatus>(tag, out var status))
        {
            ViewModel.EditableStatus = status;
        }
    }

    private void OnEditPriorityChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingCombos)
        {
            return;
        }

        if (EditPriorityCombo.SelectedItem is ComboBoxItem { Tag: string tag }
            && Enum.TryParse<ProjectPriority>(tag, out var priority))
        {
            ViewModel.EditablePriority = priority;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Loaded -= OnPageLoaded;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.AppearanceChanged -= OnViewModelAppearanceChanged;
        ViewModel.CategoriesChanged -= OnViewModelCategoriesChanged;
        ViewModel.UpdateInstallLaunched -= OnViewModelUpdateInstallLaunched;
        AppearanceRequested = null;
        UpdateInstallRequested = null;
        ClearMenuItems(CtxCategorySubMenu.Items);
        ClearMenuItems(BulkCategoryFlyout.Items);
        _contextTargetProjectId = null;
        ProjectsListView.SelectedItems.Clear();
        ViewModel.Dispose();
        Bindings.StopTracking();
    }
}
