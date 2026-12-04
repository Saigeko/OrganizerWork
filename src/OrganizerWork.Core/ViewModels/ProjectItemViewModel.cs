using CommunityToolkit.Mvvm.ComponentModel;
using OrganizerWork.Core.Models;
using OrganizerWork.Core.Services;

namespace OrganizerWork.Core.ViewModels;

public sealed partial class ProjectTaskViewModel : ObservableObject
{
    public ProjectTaskViewModel(ProjectTaskData data)
    {
        Id = data.Id;
        _title = data.Title;
        _isDone = data.IsDone;
    }

    public Guid Id { get; }

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    private bool _isDone;

    public ProjectTaskData ToData() => new()
    {
        Id = Id,
        Title = Title,
        IsDone = IsDone
    };
}

public sealed partial class ProjectItemViewModel : ObservableObject
{
    private readonly ProjectTemplateService _templateService;

    public ProjectItemViewModel(
        ProjectEntry model,
        string workspaceRoot,
        ProjectTemplateService templateService)
    {
        Model = model;
        _templateService = templateService;
        UpdateFromModel(model, workspaceRoot);
    }

    public ProjectEntry Model { get; private set; }

    public Guid Id => Model.Id;
    public string CategoryKey { get; private set; } = string.Empty;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _relativePath = string.Empty;

    [ObservableProperty]
    private string _fullPath = string.Empty;

    [ObservableProperty]
    private ProjectCategory _category;

    [ObservableProperty]
    private string _categoryDisplayName = string.Empty;

    [ObservableProperty]
    private string _categoryGlyph = "\uE8B7";

    [ObservableProperty]
    private string _categoryAccentHex = "#2F81F7";

    [ObservableProperty]
    private ProjectStatus _status;

    [ObservableProperty]
    private string _statusDisplayName = string.Empty;

    [ObservableProperty]
    private ProjectPriority _priority;

    [ObservableProperty]
    private string _priorityDisplayName = string.Empty;

    [ObservableProperty]
    private string _description = string.Empty;

    [ObservableProperty]
    private string _tagsSummary = string.Empty;

    [ObservableProperty]
    private bool _isPinned;

    [ObservableProperty]
    private bool _directoryExists;

    [ObservableProperty]
    private string _updatedAtDisplay = string.Empty;

    [ObservableProperty]
    private string _tasksSummary = string.Empty;

    [ObservableProperty]
    private string? _gitBranch;

    [ObservableProperty]
    private string _statsSummary = "—";

    public bool HasGitBranch => !string.IsNullOrWhiteSpace(GitBranch);
    public bool HasTags => !string.IsNullOrWhiteSpace(TagsSummary);
    public bool HasTasks => Model.Tasks.Count > 0;
    public bool IsMissingDirectory => !DirectoryExists;

    partial void OnGitBranchChanged(string? value) => OnPropertyChanged(nameof(HasGitBranch));
    partial void OnTagsSummaryChanged(string value) => OnPropertyChanged(nameof(HasTags));
    partial void OnDirectoryExistsChanged(bool value) => OnPropertyChanged(nameof(IsMissingDirectory));

    public void UpdateFromModel(ProjectEntry model, string workspaceRoot)
    {
        Model = model;
        Name = model.Name;
        RelativePath = model.NormalizedRelativePath;
        FullPath = string.IsNullOrWhiteSpace(workspaceRoot) || string.IsNullOrWhiteSpace(model.RelativePath)
            ? string.Empty
            : Path.GetFullPath(Path.Combine(workspaceRoot, model.NormalizedRelativePath));

        Category = model.Category;
        var meta = _templateService.GetMetadata(model.Category, model.CustomCategoryId);
        CategoryKey = meta.Key;
        CategoryDisplayName = meta.DisplayName;
        CategoryGlyph = meta.Glyph;
        CategoryAccentHex = meta.AccentHex;

        Status = model.Status;
        StatusDisplayName = FormatStatus(model.Status);

        Priority = model.Priority;
        PriorityDisplayName = FormatPriority(model.Priority);

        Description = model.Description;
        TagsSummary = model.Tags.Count > 0 ? string.Join(" · ", model.Tags.Select(static t => $"#{t}")) : string.Empty;
        IsPinned = model.IsPinned;
        DirectoryExists = !string.IsNullOrEmpty(FullPath) && Directory.Exists(FullPath);
        UpdatedAtDisplay = model.UpdatedAtUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm");

        var totalTasks = model.Tasks.Count;
        var doneTasks = model.Tasks.Count(static t => t.IsDone);
        TasksSummary = totalTasks > 0 ? $"{doneTasks}/{totalTasks}" : string.Empty;
        OnPropertyChanged(nameof(HasTasks));
    }

    public void ApplyRuntimeStats(ProjectRuntimeStats stats)
    {
        DirectoryExists = stats.DirectoryExists;
        GitBranch = stats.GitBranch;

        if (!stats.DirectoryExists)
        {
            StatsSummary = "Папка не найдена";
            return;
        }

        var sizeText = FormatBytes(stats.SampledSizeBytes);
        var plus = stats.SizeTruncated ? "+" : string.Empty;
        StatsSummary = $"{stats.SampledFilesCount}{plus} файл. · {sizeText}";
    }

    public static string FormatStatus(ProjectStatus status) => status switch
    {
        ProjectStatus.Planned => "Запланирован",
        ProjectStatus.InProgress => "В работе",
        ProjectStatus.OnHold => "На паузе",
        ProjectStatus.Completed => "Готов",
        ProjectStatus.Archived => "Архив",
        _ => status.ToString()
    };

    public static string FormatPriority(ProjectPriority priority) => priority switch
    {
        ProjectPriority.Low => "Низкий",
        ProjectPriority.Medium => "Средний",
        ProjectPriority.High => "Высокий",
        ProjectPriority.Critical => "Срочно",
        _ => priority.ToString()
    };

    public static string FormatBytes(long bytes)
    {
        string[] units = ["Б", "КБ", "МБ", "ГБ", "ТБ"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{value:0} {units[unit]}" : $"{value:0.#} {units[unit]}";
    }
}
