using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OrganizerWork.Core.Models;
using OrganizerWork.Core.Services;
using OrganizerWork.Core.ViewModels;

namespace OrganizerWork.App.Dialogs;

public sealed partial class NewProjectDialog : ContentDialog
{
    private readonly ProjectTemplateService _templateService;
    private readonly string _workspaceRoot;
    private readonly bool _useCategorySubfolders;
    private readonly IReadOnlyList<string> _droppedPaths;

    public NewProjectDialog(
        ProjectTemplateService templateService,
        string workspaceRoot,
        bool useCategorySubfolders,
        DropTransferMode defaultDropMode,
        IReadOnlyList<string>? droppedPaths = null,
        ProjectDetectionResult? detection = null)
    {
        InitializeComponent();

        _templateService = templateService;
        _workspaceRoot = workspaceRoot;
        _useCategorySubfolders = useCategorySubfolders;
        _droppedPaths = droppedPaths ?? [];

        CategoryBox.ItemsSource = _templateService.GetAllCategories();
        StatusBox.ItemsSource = DialogChoices.GetStatuses();
        PriorityBox.ItemsSource = DialogChoices.GetPriorities();

        StatusBox.SelectedIndex = 0;
        PriorityBox.SelectedIndex = 1; // Medium

        if (_droppedPaths.Count > 0)
        {
            Title = "Импорт проекта в рабочую папку";
            PrimaryButtonText = "Импортировать";
            ImportOptionsPanel.Visibility = Visibility.Visible;
            TransferModeRadio.SelectedIndex = defaultDropMode == DropTransferMode.Move ? 1 : 0;
            AddTemplateSubfoldersCheck.IsChecked = false;

            var singleZip = _droppedPaths.Count == 1
                            && File.Exists(_droppedPaths[0])
                            && Path.GetExtension(_droppedPaths[0]).Equals(".zip", StringComparison.OrdinalIgnoreCase);
            ExtractZipCheck.Visibility = singleZip ? Visibility.Visible : Visibility.Collapsed;

            if (detection is not null)
            {
                NameBox.Text = detection.SuggestedName;
                TagsBox.Text = string.Join(", ", detection.DetectedTags);
                SelectCategory(detection.SuggestedCategory);
                DetectionBanner.Message = $"{detection.Reason} ({_droppedPaths.Count} элемент.)";
                DetectionBanner.IsOpen = true;
            }
            else
            {
                SelectCategory(ProjectCategory.IdeaOrPrototype);
            }
        }
        else
        {
            SelectCategory(ProjectCategory.MinecraftServer);
        }

        UpdatePreview();
    }

    public bool IsImportMode => _droppedPaths.Count > 0;
    public IReadOnlyList<string> DroppedPaths => _droppedPaths;

    public string ProjectName =>
        string.IsNullOrWhiteSpace(NameBox.Text) ? "NewProject" : NameBox.Text.Trim();

    public ProjectCategory SelectedCategory =>
        CategoryBox.SelectedItem is CategoryMetadata meta ? meta.Category : ProjectCategory.IdeaOrPrototype;

    public string? SelectedCustomCategoryId =>
        CategoryBox.SelectedItem is CategoryMetadata meta ? meta.CustomCategoryId : null;

    public ProjectStatus SelectedStatus =>
        StatusBox.SelectedItem is EnumChoice<ProjectStatus> choice ? choice.Value : ProjectStatus.Planned;

    public ProjectPriority SelectedPriority =>
        PriorityBox.SelectedItem is EnumChoice<ProjectPriority> choice ? choice.Value : ProjectPriority.Medium;

    public string Description => DescriptionBox.Text.Trim();

    public IReadOnlyList<string> Tags => TagsBox.Text
        .Split([',', ';', '#'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    public IReadOnlyList<string> CustomSubfolders => CustomSubfoldersBox.Text
        .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .ToList();

    public DropTransferMode SelectedTransferMode =>
        TransferModeRadio.SelectedIndex == 1 ? DropTransferMode.Move : DropTransferMode.Copy;

    public bool CreateTemplateSubfolders => AddTemplateSubfoldersCheck.IsChecked == true;
    public bool CreateReadme => CreateReadmeCheck.IsChecked == true;
    public bool CreateGitIgnore => CreateGitIgnoreCheck.IsChecked == true;
    public bool ExtractZipArchive => ExtractZipCheck.Visibility == Visibility.Visible && ExtractZipCheck.IsChecked == true;

    private void SelectCategory(ProjectCategory category)
    {
        var items = _templateService.GetAllCategories();
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Category == category)
            {
                CategoryBox.SelectedIndex = i;
                return;
            }
        }

        CategoryBox.SelectedIndex = 0;
    }

    private void OnPreviewInputChanged(object sender, TextChangedEventArgs e) => UpdatePreview();
    private void OnCategoryChanged(object sender, SelectionChangedEventArgs e) => UpdatePreview();

    private void UpdatePreview()
    {
        var category = SelectedCategory;
        var customId = SelectedCustomCategoryId;
        var relative = _templateService.BuildRelativeProjectPath(ProjectName, category, _useCategorySubfolders, customId);
        var fullPreview = Path.Combine(_workspaceRoot, relative);
        PathPreviewText.Text = $"Папка проекта: {fullPreview}";

        var meta = _templateService.GetMetadata(category, customId);
        SubfoldersPreviewText.Text = IsImportMode
            ? $"Описание категории: {meta.ShortDescription}"
            : $"Авто-подпапки: {string.Join(", ", meta.DefaultSubfolders)}";
    }
}
