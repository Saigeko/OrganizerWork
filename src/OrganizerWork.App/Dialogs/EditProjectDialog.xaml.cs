using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OrganizerWork.Core.Models;
using OrganizerWork.Core.Services;

namespace OrganizerWork.App.Dialogs;

public sealed partial class EditProjectDialog : ContentDialog
{
    private readonly ProjectTemplateService _templateService;
    private readonly string _workspaceRoot;
    private readonly bool _useCategorySubfolders;
    private readonly string _currentFullPath;
    private readonly bool _isReady;

    public EditProjectDialog(
        ProjectTemplateService templateService,
        string workspaceRoot,
        bool useCategorySubfolders,
        ProjectEntry project)
    {
        _templateService = templateService;
        _workspaceRoot = workspaceRoot;
        _useCategorySubfolders = useCategorySubfolders;
        _currentFullPath = string.IsNullOrWhiteSpace(project.RelativePath)
            ? workspaceRoot
            : Path.GetFullPath(Path.Combine(workspaceRoot, project.NormalizedRelativePath));

        InitializeComponent();

        var categories = _templateService.GetAllCategories();
        var statuses = DialogChoices.GetStatuses();
        var priorities = DialogChoices.GetPriorities();

        CategoryBox.ItemsSource = categories;
        StatusBox.ItemsSource = statuses;
        PriorityBox.ItemsSource = priorities;

        NameBox.Text = project.Name ?? string.Empty;
        DescriptionBox.Text = project.Description ?? string.Empty;
        NotesBox.Text = project.Notes ?? string.Empty;
        TagsBox.Text = project.Tags is { Count: > 0 } ? string.Join(", ", project.Tags) : string.Empty;
        MoveDirectoryCheck.IsChecked = true;

        var currentMetaKey = _templateService.GetMetadata(project.Category, project.CustomCategoryId).Key;
        CategoryBox.SelectedIndex = FindIndex(categories, c => string.Equals(c.Key, currentMetaKey, StringComparison.OrdinalIgnoreCase));
        StatusBox.SelectedIndex = FindIndex(statuses, s => s.Value == project.Status);
        PriorityBox.SelectedIndex = FindIndex(priorities, p => p.Value == project.Priority);

        _isReady = true;
        UpdatePathPreview();
    }

    public string ProjectName => string.IsNullOrWhiteSpace(NameBox.Text) ? "Project" : NameBox.Text.Trim();

    public ProjectCategory SelectedCategory =>
        CategoryBox.SelectedItem is CategoryMetadata meta ? meta.Category : ProjectCategory.IdeaOrPrototype;

    public string? SelectedCustomCategoryId =>
        CategoryBox.SelectedItem is CategoryMetadata meta ? meta.CustomCategoryId : null;

    public ProjectStatus SelectedStatus =>
        StatusBox.SelectedItem is EnumChoice<ProjectStatus> choice ? choice.Value : ProjectStatus.Planned;

    public ProjectPriority SelectedPriority =>
        PriorityBox.SelectedItem is EnumChoice<ProjectPriority> choice ? choice.Value : ProjectPriority.Medium;

    public string Description => DescriptionBox.Text.Trim();
    public string Notes => NotesBox.Text;

    public IReadOnlyList<string> Tags => TagsBox.Text
        .Split([',', ';', '#'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    public bool MoveDirectoryOnDisk => MoveDirectoryCheck.IsChecked == true;
    public bool AddMissingCategorySubfolders => AddMissingSubfoldersCheck.IsChecked == true;

    private static int FindIndex<T>(IReadOnlyList<T> list, Func<T, bool> predicate)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (predicate(list[i]))
            {
                return i;
            }
        }

        return 0;
    }

    private void OnPreviewChanged(object sender, TextChangedEventArgs e) => UpdatePathPreview();
    private void OnCategoryChanged(object sender, SelectionChangedEventArgs e) => UpdatePathPreview();
    private void OnMoveOptionChanged(object sender, RoutedEventArgs e) => UpdatePathPreview();

    private void UpdatePathPreview()
    {
        if (!_isReady)
        {
            return;
        }

        CurrentPathText.Text = $"Сейчас: {_currentFullPath}";

        if (MoveDirectoryCheck.IsChecked == true)
        {
            var rel = _templateService.BuildRelativeProjectPath(ProjectName, SelectedCategory, _useCategorySubfolders, SelectedCustomCategoryId);
            TargetPathText.Text = $"Станет: {Path.Combine(_workspaceRoot, rel)}";
        }
        else
        {
            TargetPathText.Text = "Папка на диске останется на прежнем месте";
        }
    }
}
