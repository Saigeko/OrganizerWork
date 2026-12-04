using System.IO.Compression;
using OrganizerWork.Core.Models;
using OrganizerWork.Core.Services;

namespace OrganizerWork.Tests;

public sealed class TransferAndWorkspaceTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"OrganizerWork_WS_{Guid.NewGuid():N}");
    private readonly string _externalSource = Path.Combine(Path.GetTempPath(), $"OrganizerWork_Ext_{Guid.NewGuid():N}");

    public TransferAndWorkspaceTests()
    {
        Directory.CreateDirectory(_tempRoot);
        Directory.CreateDirectory(_externalSource);
    }

    [Fact]
    public async Task ImportDroppedFolder_CopiesFilesIntoCategoryAndPersistsCatalog()
    {
        var sourceFolder = Directory.CreateDirectory(Path.Combine(_externalSource, "CoolGodotGame")).FullName;
        await File.WriteAllTextAsync(Path.Combine(sourceFolder, "project.godot"), "[application]");
        Directory.CreateDirectory(Path.Combine(sourceFolder, "scripts"));
        await File.WriteAllTextAsync(Path.Combine(sourceFolder, "scripts", "player.gd"), "extends CharacterBody2D");

        using var store = new JsonDataStore();
        var templates = new ProjectTemplateService();
        var detector = new ProjectDetectorService();
        var transfer = new FileTransferService();
        using var workspace = new WorkspaceService(store, templates, detector, transfer);

        var entry = await workspace.ImportDroppedItemsAsProjectAsync(
            _tempRoot,
            [sourceFolder],
            "CoolGodotGame",
            ProjectCategory.GodotGame,
            ProjectStatus.InProgress,
            ProjectPriority.High,
            "Platformer prototype",
            ["Godot", "2D"],
            DropTransferMode.Copy,
            useCategorySubfolders: true,
            createTemplateSubfolders: false,
            createReadme: true,
            createGitIgnore: true,
            extractSingleZipArchive: false);

        var importedRoot = Path.Combine(_tempRoot, "Godot-Games", "CoolGodotGame");
        Assert.True(File.Exists(Path.Combine(importedRoot, "project.godot")));
        Assert.True(File.Exists(Path.Combine(importedRoot, "scripts", "player.gd")));
        Assert.True(File.Exists(Path.Combine(importedRoot, "README.md")));
        // Original must still exist on Copy
        Assert.True(File.Exists(Path.Combine(sourceFolder, "project.godot")));

        var loaded = await workspace.LoadAndSyncWorkspaceAsync(_tempRoot, importUnregisteredFolders: false);
        Assert.Single(loaded.Projects);
        Assert.Equal(entry.Id, loaded.Projects[0].Id);
    }

    [Fact]
    public async Task ExtractZipSafely_RejectsZipSlipTraversal()
    {
        var maliciousZip = Path.Combine(_externalSource, "slip.zip");
        using (var archive = ZipFile.Open(maliciousZip, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("../../escaped.txt");
            using var writer = new StreamWriter(entry.Open());
            await writer.WriteAsync("bad");
        }

        var transfer = new FileTransferService();
        var targetDir = Path.Combine(_tempRoot, "SafeDest");

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            transfer.TransferItemsIntoDirectoryAsync(
                [maliciousZip],
                targetDir,
                DropTransferMode.Copy,
                extractSingleZipArchive: true));
    }

    [Fact]
    public async Task ScanWorkspace_ImportsManualExplorerFoldersWithoutDuplicates()
    {
        var manualDir = Directory.CreateDirectory(Path.Combine(_tempRoot, "Apps-Tools", "ManualCli")).FullName;
        await File.WriteAllTextAsync(Path.Combine(manualDir, "ManualCli.csproj"), "<Project />");

        using var store = new JsonDataStore();
        using var workspace = new WorkspaceService(
            store,
            new ProjectTemplateService(),
            new ProjectDetectorService(),
            new FileTransferService());

        var firstSync = await workspace.LoadAndSyncWorkspaceAsync(_tempRoot, importUnregisteredFolders: true);
        var secondSync = await workspace.LoadAndSyncWorkspaceAsync(_tempRoot, importUnregisteredFolders: true);

        Assert.Single(firstSync.Projects);
        Assert.Single(secondSync.Projects);
        Assert.Equal(ProjectCategory.DesktopOrConsoleApp, secondSync.Projects[0].Category);
    }

    [Fact]
    public async Task UpdateProjectFull_RenamesMovesCategoryAndAddsMissingSubfolders()
    {
        using var store = new JsonDataStore();
        using var workspace = new WorkspaceService(
            store,
            new ProjectTemplateService(),
            new ProjectDetectorService(),
            new FileTransferService());

        var created = await workspace.CreateProjectAsync(
            _tempRoot,
            "myprototype",
            ProjectCategory.IdeaOrPrototype,
            ProjectStatus.Planned,
            ProjectPriority.Low,
            "Initial idea",
            ["draft"],
            customSubfolders: null,
            useCategorySubfolders: true,
            createReadme: true,
            createGitIgnore: false);

        var oldMarkerFile = Path.Combine(_tempRoot, created.NormalizedRelativePath, "notes", "design.txt");
        await File.WriteAllTextAsync(oldMarkerFile, "keep me");

        var updated = await workspace.UpdateProjectFullAsync(
            _tempRoot,
            created,
            "MyGodotRPG",
            ProjectCategory.GodotGame,
            ProjectStatus.InProgress,
            ProjectPriority.High,
            "Upgraded to Godot",
            "Main loop notes",
            ["Godot", "RPG"],
            useCategorySubfolders: true,
            moveDirectoryOnDisk: true,
            addMissingCategorySubfolders: true);

        Assert.Equal("MyGodotRPG", updated.Name);
        Assert.Equal(ProjectCategory.GodotGame, updated.Category);
        Assert.Equal(ProjectStatus.InProgress, updated.Status);
        Assert.Equal(Path.Combine("Godot-Games", "MyGodotRPG"), updated.NormalizedRelativePath);

        var newRoot = Path.Combine(_tempRoot, "Godot-Games", "MyGodotRPG");
        Assert.True(Directory.Exists(newRoot));
        Assert.False(Directory.Exists(Path.Combine(_tempRoot, "Ideas-Prototypes", "myprototype")));
        Assert.True(File.Exists(Path.Combine(newRoot, "notes", "design.txt")));
        Assert.True(Directory.Exists(Path.Combine(newRoot, "scenes")));
        Assert.True(Directory.Exists(Path.Combine(newRoot, "scripts")));

        // Case-only rename on Windows should succeed without throwing
        var caseRenamed = await workspace.UpdateProjectFullAsync(
            _tempRoot,
            updated,
            "mygodotrpg",
            ProjectCategory.GodotGame,
            ProjectStatus.InProgress,
            ProjectPriority.High,
            "Case check",
            "Main loop notes",
            ["Godot"],
            useCategorySubfolders: true,
            moveDirectoryOnDisk: true,
            addMissingCategorySubfolders: false);

        Assert.Equal(Path.Combine("Godot-Games", "mygodotrpg"), caseRenamed.NormalizedRelativePath);
    }

    [Fact]
    public async Task BatchUpdateAndRemove_UpdatesMultipleProjectsAtomically()
    {
        using var store = new JsonDataStore();
        using var workspace = new WorkspaceService(
            store,
            new ProjectTemplateService(),
            new ProjectDetectorService(),
            new FileTransferService());

        var p1 = await workspace.CreateProjectAsync(
            _tempRoot, "IdeaOne", ProjectCategory.IdeaOrPrototype, ProjectStatus.Planned, ProjectPriority.Low,
            "", [], null, useCategorySubfolders: true, createReadme: false, createGitIgnore: false);
        var p2 = await workspace.CreateProjectAsync(
            _tempRoot, "IdeaTwo", ProjectCategory.IdeaOrPrototype, ProjectStatus.Planned, ProjectPriority.Low,
            "", [], null, useCategorySubfolders: true, createReadme: false, createGitIgnore: false);
        var p3 = await workspace.CreateProjectAsync(
            _tempRoot, "UntouchedApp", ProjectCategory.DesktopOrConsoleApp, ProjectStatus.InProgress, ProjectPriority.Medium,
            "", [], null, useCategorySubfolders: true, createReadme: false, createGitIgnore: false);

        var updated = await workspace.UpdateProjectsBatchAsync(
            _tempRoot,
            [p1.Id, p2.Id],
            newStatus: ProjectStatus.Completed,
            newPriority: ProjectPriority.High,
            newCategory: ProjectCategory.WebOrBackend,
            isPinned: true,
            useCategorySubfolders: true,
            moveDirectoryOnCategoryChange: true);

        Assert.Equal(2, updated.Count);
        Assert.All(updated, static item =>
        {
            Assert.Equal(ProjectStatus.Completed, item.Status);
            Assert.Equal(ProjectPriority.High, item.Priority);
            Assert.Equal(ProjectCategory.WebOrBackend, item.Category);
            Assert.True(item.IsPinned);
        });
        Assert.True(Directory.Exists(Path.Combine(_tempRoot, "Web-Backend", "IdeaOne")));
        Assert.True(Directory.Exists(Path.Combine(_tempRoot, "Web-Backend", "IdeaTwo")));
        Assert.False(Directory.Exists(Path.Combine(_tempRoot, "Ideas-Prototypes", "IdeaOne")));

        await workspace.RemoveProjectsBatchAsync(_tempRoot, [p1.Id, p2.Id], deleteDirectoriesFromDisk: true);

        Assert.False(Directory.Exists(Path.Combine(_tempRoot, "Web-Backend", "IdeaOne")));
        Assert.False(Directory.Exists(Path.Combine(_tempRoot, "Web-Backend", "IdeaTwo")));

        var remaining = await workspace.LoadAndSyncWorkspaceAsync(_tempRoot, importUnregisteredFolders: false);
        Assert.Single(remaining.Projects);
        Assert.Equal(p3.Id, remaining.Projects[0].Id);
    }

    [Fact]
    public async Task CustomCategories_ScaffoldScanAndMoveCorrectly()
    {
        var templates = new ProjectTemplateService();
        templates.SetCustomCategories([
            new CustomCategoryDefinition
            {
                Id = "unreal-5",
                DisplayName = "Unreal Engine 5",
                FolderName = "Unreal-Games",
                Glyph = "\uE7FC",
                AccentHex = "#E879F9",
                DefaultSubfolders = ["Source", "Content", "Saved"]
            }
        ]);

        using var store = new JsonDataStore();
        using var workspace = new WorkspaceService(
            store,
            templates,
            new ProjectDetectorService(),
            new FileTransferService());

        var created = await workspace.CreateProjectAsync(
            _tempRoot,
            "SciFiShooter",
            ProjectCategory.Custom,
            ProjectStatus.InProgress,
            ProjectPriority.High,
            "UE5 FPS",
            ["ue5", "cpp"],
            customSubfolders: null,
            useCategorySubfolders: true,
            createReadme: true,
            createGitIgnore: false,
            customCategoryId: "unreal-5");

        Assert.Equal("unreal-5", created.CustomCategoryId);
        Assert.Equal(Path.Combine("Unreal-Games", "SciFiShooter"), created.NormalizedRelativePath);
        Assert.True(Directory.Exists(Path.Combine(_tempRoot, "Unreal-Games", "SciFiShooter", "Content")));

        // Manual folder inside custom category folder should be recognized on scan
        var manualFolder = Directory.CreateDirectory(Path.Combine(_tempRoot, "Unreal-Games", "ManualUE")).FullName;
        Assert.True(Directory.Exists(manualFolder));

        var synced = await workspace.LoadAndSyncWorkspaceAsync(_tempRoot, importUnregisteredFolders: true);
        var scannedManual = synced.Projects.FirstOrDefault(p => p.Name == "ManualUE");
        Assert.NotNull(scannedManual);
        Assert.Equal("unreal-5", scannedManual!.CustomCategoryId);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }

        if (Directory.Exists(_externalSource))
        {
            Directory.Delete(_externalSource, recursive: true);
        }
    }
}
