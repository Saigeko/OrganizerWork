using System.Text.Json.Serialization;

namespace OrganizerWork.Core.Models;

public sealed class ProjectTaskData
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public bool IsDone { get; set; }
}

public sealed class ProjectEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Relative path inside the workspace root (for example, "Godot-Games\\SpaceMiner").
    /// </summary>
    public string RelativePath { get; set; } = string.Empty;

    public ProjectCategory Category { get; set; } = ProjectCategory.IdeaOrPrototype;
    public string? CustomCategoryId { get; set; }
    public ProjectStatus Status { get; set; } = ProjectStatus.Planned;
    public ProjectPriority Priority { get; set; } = ProjectPriority.Medium;

    public string Description { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public List<string> Tags { get; set; } = [];
    public List<ProjectTaskData> Tasks { get; set; } = [];

    public bool IsPinned { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastOpenedAtUtc { get; set; }

    [JsonIgnore]
    public string NormalizedRelativePath => RelativePath.Replace('/', Path.DirectorySeparatorChar);
}

public sealed class WorkspaceCatalog
{
    public int SchemaVersion { get; set; } = 1;
    public bool UseCategorySubfolders { get; set; } = true;
    public DateTimeOffset LastUpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<ProjectEntry> Projects { get; set; } = [];
}

public sealed class CustomCategoryDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string DisplayName { get; set; } = string.Empty;
    public string FolderName { get; set; } = string.Empty;
    public string ShortDescription { get; set; } = string.Empty;
    public string Glyph { get; set; } = "\uE8B7";
    public string AccentHex { get; set; } = "#38BDF8";
    public List<string> DefaultSubfolders { get; set; } = ["src", "assets", "docs"];
}

public sealed class UiAppearanceSettings
{
    public string ThemeMode { get; set; } = "System";
    public string BackdropStyle { get; set; } = "LiquidGlass";
    public string AccentColorHex { get; set; } = "#38BDF8";
    public string GlassTintHex { get; set; } = "#111927";
    public double GlassOpacity { get; set; } = 0.62;
    public double SpecularIntensity { get; set; } = 0.34;
    public int CornerRadius { get; set; } = 14;
}

public sealed class AppSettings
{
    public string RootWorkspacePath { get; set; } = string.Empty;
    public List<string> RecentWorkspacePaths { get; set; } = [];
    public bool UseCategorySubfolders { get; set; } = true;
    public DropTransferMode DefaultDropMode { get; set; } = DropTransferMode.Copy;
    public bool CreateReadmeOnNewProject { get; set; } = true;
    public bool CreateGitIgnoreOnNewProject { get; set; } = true;
    public string ThemeMode { get; set; } = "System";
    public UiAppearanceSettings Appearance { get; set; } = new();
    public List<CustomCategoryDefinition> CustomCategories { get; set; } = [];
}
