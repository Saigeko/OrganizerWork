using OrganizerWork.Core.Models;
using OrganizerWork.Core.Services;

namespace OrganizerWork.Tests;

public sealed class PathAndTemplateTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"OrganizerWork_Test_{Guid.NewGuid():N}");

    public PathAndTemplateTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public void SanitizeFolderName_HandlesInvalidAndReservedNames()
    {
        Assert.Equal("My-Game", PathSanitizer.SanitizeFolderName("My:Game?"));
        Assert.Equal("_CON", PathSanitizer.SanitizeFolderName("CON"));
        Assert.Equal("NewProject", PathSanitizer.SanitizeFolderName("   ...  "));
    }

    [Fact]
    public void CombineUnderRoot_ThrowsOnPathTraversal()
    {
        Assert.Throws<InvalidOperationException>(() =>
            PathSanitizer.CombineUnderRoot(_tempRoot, @"..\outside\folder"));
    }

    [Fact]
    public async Task ScaffoldProjectDirectory_CreatesCategoryAndSubfolders_WithoutOverwritingExistingReadme()
    {
        var templates = new ProjectTemplateService();

        var relPath = await templates.ScaffoldProjectDirectoryAsync(
            _tempRoot,
            "SurvivalServer",
            ProjectCategory.MinecraftServer,
            useCategorySubfolders: true,
            description: "Paper 1.21 survival",
            customSubfolders: ["datapacks"],
            createReadme: true,
            createGitIgnore: true);

        Assert.Equal(Path.Combine("Minecraft-Servers", "SurvivalServer"), relPath);

        var projectDir = Path.Combine(_tempRoot, relPath);
        Assert.True(Directory.Exists(Path.Combine(projectDir, "plugins")));
        Assert.True(Directory.Exists(Path.Combine(projectDir, "mods")));
        Assert.True(Directory.Exists(Path.Combine(projectDir, "world")));
        Assert.True(Directory.Exists(Path.Combine(projectDir, "datapacks")));
        Assert.True(File.Exists(Path.Combine(projectDir, "README.md")));
        Assert.True(File.Exists(Path.Combine(projectDir, ".gitignore")));
    }

    [Fact]
    public void DetectorService_DetectsGodotUnityMinecraftAndDotNet()
    {
        var detector = new ProjectDetectorService();

        var godotDir = Directory.CreateDirectory(Path.Combine(_tempRoot, "SpaceGame")).FullName;
        File.WriteAllText(Path.Combine(godotDir, "project.godot"), "config_version=5");
        var godotResult = detector.DetectFromPaths([godotDir]);
        Assert.Equal(ProjectCategory.GodotGame, godotResult.SuggestedCategory);
        Assert.Contains("Godot", godotResult.DetectedTags);

        var mcDir = Directory.CreateDirectory(Path.Combine(_tempRoot, "VanillaPlus")).FullName;
        File.WriteAllText(Path.Combine(mcDir, "eula.txt"), "eula=true");
        File.WriteAllText(Path.Combine(mcDir, "paper-1.21.jar"), "");
        var mcResult = detector.DetectFromPaths([mcDir]);
        Assert.Equal(ProjectCategory.MinecraftServer, mcResult.SuggestedCategory);

        var unityDir = Directory.CreateDirectory(Path.Combine(_tempRoot, "Rpg3D")).FullName;
        Directory.CreateDirectory(Path.Combine(unityDir, "Assets"));
        Directory.CreateDirectory(Path.Combine(unityDir, "ProjectSettings"));
        var unityResult = detector.DetectFromPaths([unityDir]);
        Assert.Equal(ProjectCategory.UnityGame, unityResult.SuggestedCategory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
