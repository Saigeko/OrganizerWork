using OrganizerWork.Core.Models;

namespace OrganizerWork.Core.Services;

/// <summary>
/// Coordinates workspace catalog state, folder scaffolding, disk scanning, and file imports.
/// </summary>
public sealed class WorkspaceService : IDisposable
{
    private readonly JsonDataStore _dataStore;
    private readonly ProjectTemplateService _templateService;
    private readonly ProjectDetectorService _detectorService;
    private readonly FileTransferService _transferService;
    private readonly SemaphoreSlim _catalogGate = new(1, 1);
    private string? _cachedWorkspaceRoot;
    private WorkspaceCatalog? _cachedCatalog;
    private DateTime _cachedCatalogWriteUtc;
    private bool _disposed;

    public WorkspaceService(
        JsonDataStore dataStore,
        ProjectTemplateService templateService,
        ProjectDetectorService detectorService,
        FileTransferService transferService)
    {
        _dataStore = dataStore;
        _templateService = templateService;
        _detectorService = detectorService;
        _transferService = transferService;
    }

    public async Task<WorkspaceCatalog> LoadAndSyncWorkspaceAsync(
        string workspaceRoot,
        bool importUnregisteredFolders = true,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Directory.CreateDirectory(workspaceRoot);

        await _catalogGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var catalog = await GetCatalogCachedLockedAsync(workspaceRoot, cancellationToken).ConfigureAwait(false);

            if (importUnregisteredFolders)
            {
                var changed = ScanWorkspaceFoldersIntoCatalog(workspaceRoot, catalog);
                if (changed)
                {
                    await SaveCatalogCachedLockedAsync(workspaceRoot, catalog, cancellationToken).ConfigureAwait(false);
                }
            }

            return catalog;
        }
        finally
        {
            _catalogGate.Release();
        }
    }

    public async Task<ProjectEntry> CreateProjectAsync(
        string workspaceRoot,
        string name,
        ProjectCategory category,
        ProjectStatus status,
        ProjectPriority priority,
        string description,
        IReadOnlyList<string> tags,
        IReadOnlyList<string>? customSubfolders,
        bool useCategorySubfolders,
        bool createReadme,
        bool createGitIgnore,
        string? customCategoryId = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var trimmedName = string.IsNullOrWhiteSpace(name) ? "NewProject" : name.Trim();
        var relativePath = await _templateService.ScaffoldProjectDirectoryAsync(
            workspaceRoot,
            trimmedName,
            category,
            useCategorySubfolders,
            description,
            customSubfolders,
            createReadme,
            createGitIgnore,
            createDefaultSubfolders: true,
            customCategoryId: customCategoryId,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        var entry = new ProjectEntry
        {
            Id = Guid.NewGuid(),
            Name = trimmedName,
            RelativePath = relativePath,
            Category = string.IsNullOrWhiteSpace(customCategoryId) ? category : ProjectCategory.Custom,
            CustomCategoryId = string.IsNullOrWhiteSpace(customCategoryId) ? null : customCategoryId,
            Status = status,
            Priority = priority,
            Description = description.Trim(),
            Tags = tags.Where(static t => !string.IsNullOrWhiteSpace(t)).Select(static t => t.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        await UpsertProjectAsync(workspaceRoot, entry, cancellationToken).ConfigureAwait(false);
        return entry;
    }

    public async Task<ProjectEntry> ImportDroppedItemsAsProjectAsync(
        string workspaceRoot,
        IReadOnlyList<string> droppedPaths,
        string projectName,
        ProjectCategory category,
        ProjectStatus status,
        ProjectPriority priority,
        string description,
        IReadOnlyList<string> tags,
        DropTransferMode mode,
        bool useCategorySubfolders,
        bool createTemplateSubfolders,
        bool createReadme,
        bool createGitIgnore,
        bool extractSingleZipArchive,
        IProgress<TransferProgress>? progress = null,
        string? customCategoryId = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var trimmedName = string.IsNullOrWhiteSpace(projectName) ? "ImportedProject" : projectName.Trim();
        var relativePath = await _templateService.ScaffoldProjectDirectoryAsync(
            workspaceRoot,
            trimmedName,
            category,
            useCategorySubfolders,
            description,
            customSubfolders: null,
            createReadme: false,
            createGitIgnore: false,
            createDefaultSubfolders: createTemplateSubfolders,
            customCategoryId: customCategoryId,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var projectFullPath = PathSanitizer.CombineUnderRoot(workspaceRoot, relativePath);

        await _transferService.ImportDroppedItemsToProjectRootAsync(
            droppedPaths,
            projectFullPath,
            mode,
            extractSingleZipArchive,
            progress,
            cancellationToken).ConfigureAwait(false);

        // Create README / .gitignore only if the imported project doesn't already have them.
        if (createReadme || createGitIgnore)
        {
            await EnsureOptionalDocsAsync(projectFullPath, trimmedName, category, customCategoryId, description, createReadme, createGitIgnore, cancellationToken)
                .ConfigureAwait(false);
        }

        var now = DateTimeOffset.UtcNow;
        var entry = new ProjectEntry
        {
            Id = Guid.NewGuid(),
            Name = trimmedName,
            RelativePath = relativePath,
            Category = string.IsNullOrWhiteSpace(customCategoryId) ? category : ProjectCategory.Custom,
            CustomCategoryId = string.IsNullOrWhiteSpace(customCategoryId) ? null : customCategoryId,
            Status = status,
            Priority = priority,
            Description = description.Trim(),
            Tags = tags.Where(static t => !string.IsNullOrWhiteSpace(t)).Select(static t => t.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        await UpsertProjectAsync(workspaceRoot, entry, cancellationToken).ConfigureAwait(false);
        return entry;
    }

    public async Task AddFilesToProjectAsync(
        string workspaceRoot,
        ProjectEntry project,
        IReadOnlyList<string> sourcePaths,
        string? targetSubfolder,
        DropTransferMode mode,
        bool extractSingleZipArchive,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var projectRoot = PathSanitizer.CombineUnderRoot(workspaceRoot, project.NormalizedRelativePath);
        var destinationDir = string.IsNullOrWhiteSpace(targetSubfolder)
            ? projectRoot
            : PathSanitizer.CombineUnderRoot(projectRoot, targetSubfolder.Trim());

        await _transferService.TransferItemsIntoDirectoryAsync(
            sourcePaths,
            destinationDir,
            mode,
            extractSingleZipArchive,
            progress,
            cancellationToken).ConfigureAwait(false);

        project.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await UpsertProjectAsync(workspaceRoot, project, cancellationToken).ConfigureAwait(false);
    }

    public async Task CreateSubfolderInProjectAsync(
        string workspaceRoot,
        ProjectEntry project,
        string subfolderRelativePath,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var projectRoot = PathSanitizer.CombineUnderRoot(workspaceRoot, project.NormalizedRelativePath);
        await ProjectTemplateService.EnsureSubfoldersExistAsync(projectRoot, [subfolderRelativePath], cancellationToken)
            .ConfigureAwait(false);

        project.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await UpsertProjectAsync(workspaceRoot, project, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ProjectEntry> UpdateProjectFullAsync(
        string workspaceRoot,
        ProjectEntry entry,
        string newName,
        ProjectCategory newCategory,
        ProjectStatus newStatus,
        ProjectPriority newPriority,
        string newDescription,
        string newNotes,
        IReadOnlyList<string> newTags,
        bool useCategorySubfolders,
        bool moveDirectoryOnDisk,
        bool addMissingCategorySubfolders,
        string? newCustomCategoryId = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var trimmedName = string.IsNullOrWhiteSpace(newName) ? entry.Name : newName.Trim();
        var normalizedCustomId = string.IsNullOrWhiteSpace(newCustomCategoryId) ? null : newCustomCategoryId;
        var effectiveCategory = normalizedCustomId is null ? newCategory : ProjectCategory.Custom;

        await _catalogGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var catalog = await GetCatalogCachedLockedAsync(workspaceRoot, cancellationToken).ConfigureAwait(false);
            var target = catalog.Projects.FirstOrDefault(p => p.Id == entry.Id);
            if (target is null)
            {
                target = entry;
                catalog.Projects.Add(target);
            }

            if (moveDirectoryOnDisk)
            {
                var oldFullPath = string.IsNullOrWhiteSpace(target.RelativePath)
                    ? null
                    : PathSanitizer.CombineUnderRoot(workspaceRoot, target.NormalizedRelativePath);

                var desiredRelativePath = _templateService.BuildRelativeProjectPath(
                    trimmedName,
                    effectiveCategory,
                    useCategorySubfolders,
                    normalizedCustomId);
                var desiredFullPath = PathSanitizer.CombineUnderRoot(workspaceRoot, desiredRelativePath);

                if (oldFullPath is not null && Directory.Exists(oldFullPath))
                {
                    var finalFullPath = MoveDirectorySafely(oldFullPath, desiredFullPath);
                    target.RelativePath = Path.GetRelativePath(workspaceRoot, finalFullPath);
                }
                else
                {
                    target.RelativePath = desiredRelativePath;
                }
            }

            if (addMissingCategorySubfolders && !string.IsNullOrWhiteSpace(target.RelativePath))
            {
                var currentFullPath = PathSanitizer.CombineUnderRoot(workspaceRoot, target.NormalizedRelativePath);
                var subfolders = _templateService.GetMetadata(effectiveCategory, normalizedCustomId).DefaultSubfolders;
                await ProjectTemplateService.EnsureSubfoldersExistAsync(currentFullPath, subfolders, cancellationToken)
                    .ConfigureAwait(false);
            }

            target.Name = trimmedName;
            target.Category = effectiveCategory;
            target.CustomCategoryId = normalizedCustomId;
            target.Status = newStatus;
            target.Priority = newPriority;
            target.Description = newDescription.Trim();
            target.Notes = newNotes;
            target.Tags = newTags
                .Where(static t => !string.IsNullOrWhiteSpace(t))
                .Select(static t => t.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            target.Tasks = entry.Tasks;
            target.IsPinned = entry.IsPinned;
            target.UpdatedAtUtc = DateTimeOffset.UtcNow;

            await SaveCatalogCachedLockedAsync(workspaceRoot, catalog, cancellationToken).ConfigureAwait(false);
            return target;
        }
        finally
        {
            _catalogGate.Release();
        }
    }

    private static string MoveDirectorySafely(string sourceFullPath, string desiredFullPath)
    {
        var normalizedSource = Path.GetFullPath(sourceFullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedDesired = Path.GetFullPath(desiredFullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (string.Equals(normalizedSource, normalizedDesired, StringComparison.Ordinal))
        {
            return normalizedSource;
        }

        var parentDir = Path.GetDirectoryName(normalizedDesired);
        if (!string.IsNullOrEmpty(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        // Case-only rename on Windows requires a two-step hop via a temporary sibling directory.
        if (string.Equals(normalizedSource, normalizedDesired, StringComparison.OrdinalIgnoreCase))
        {
            var tempHop = Path.Combine(
                Path.GetDirectoryName(normalizedSource) ?? string.Empty,
                $".rename_{Guid.NewGuid():N}");
            Directory.Move(normalizedSource, tempHop);
            Directory.Move(tempHop, normalizedDesired);
            return normalizedDesired;
        }

        var uniqueTarget = PathSanitizer.EnsureUniqueDirectoryPath(normalizedDesired);
        Directory.Move(normalizedSource, uniqueTarget);
        return uniqueTarget;
    }

    public async Task<IReadOnlyList<ProjectEntry>> UpdateProjectsBatchAsync(
        string workspaceRoot,
        IReadOnlyList<Guid> projectIds,
        ProjectStatus? newStatus = null,
        ProjectPriority? newPriority = null,
        ProjectCategory? newCategory = null,
        bool? isPinned = null,
        bool useCategorySubfolders = true,
        bool moveDirectoryOnCategoryChange = true,
        string? newCustomCategoryId = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (projectIds.Count == 0)
        {
            return [];
        }

        var idSet = new HashSet<Guid>(projectIds);
        var updated = new List<ProjectEntry>();
        var normalizedCustomId = string.IsNullOrWhiteSpace(newCustomCategoryId) ? null : newCustomCategoryId;
        var hasCategoryChange = newCategory.HasValue || normalizedCustomId is not null;
        var effectiveCategory = normalizedCustomId is not null
            ? ProjectCategory.Custom
            : newCategory ?? ProjectCategory.Custom;

        await _catalogGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var catalog = await GetCatalogCachedLockedAsync(workspaceRoot, cancellationToken).ConfigureAwait(false);
            var now = DateTimeOffset.UtcNow;

            foreach (var entry in catalog.Projects)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!idSet.Contains(entry.Id))
                {
                    continue;
                }

                if (newStatus.HasValue)
                {
                    entry.Status = newStatus.Value;
                }

                if (newPriority.HasValue)
                {
                    entry.Priority = newPriority.Value;
                }

                if (isPinned.HasValue)
                {
                    entry.IsPinned = isPinned.Value;
                }

                if (hasCategoryChange && (entry.Category != effectiveCategory || !string.Equals(entry.CustomCategoryId, normalizedCustomId, StringComparison.OrdinalIgnoreCase)))
                {
                    entry.Category = effectiveCategory;
                    entry.CustomCategoryId = normalizedCustomId;

                    if (moveDirectoryOnCategoryChange)
                    {
                        var oldFullPath = string.IsNullOrWhiteSpace(entry.RelativePath)
                            ? null
                            : PathSanitizer.CombineUnderRoot(workspaceRoot, entry.NormalizedRelativePath);

                        var desiredRelativePath = _templateService.BuildRelativeProjectPath(
                            entry.Name,
                            effectiveCategory,
                            useCategorySubfolders,
                            normalizedCustomId);
                        var desiredFullPath = PathSanitizer.CombineUnderRoot(workspaceRoot, desiredRelativePath);

                        if (oldFullPath is not null && Directory.Exists(oldFullPath))
                        {
                            var finalFullPath = MoveDirectorySafely(oldFullPath, desiredFullPath);
                            entry.RelativePath = Path.GetRelativePath(workspaceRoot, finalFullPath);
                        }
                        else
                        {
                            entry.RelativePath = desiredRelativePath;
                        }
                    }
                }

                entry.UpdatedAtUtc = now;
                updated.Add(entry);
            }

            if (updated.Count > 0)
            {
                await SaveCatalogCachedLockedAsync(workspaceRoot, catalog, cancellationToken).ConfigureAwait(false);
            }

            return updated;
        }
        finally
        {
            _catalogGate.Release();
        }
    }

    public async Task UpsertProjectAsync(
        string workspaceRoot,
        ProjectEntry entry,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _catalogGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var catalog = await GetCatalogCachedLockedAsync(workspaceRoot, cancellationToken).ConfigureAwait(false);
            var index = catalog.Projects.FindIndex(p => p.Id == entry.Id);
            entry.UpdatedAtUtc = DateTimeOffset.UtcNow;

            if (index >= 0)
            {
                catalog.Projects[index] = entry;
            }
            else
            {
                catalog.Projects.Add(entry);
            }

            await SaveCatalogCachedLockedAsync(workspaceRoot, catalog, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _catalogGate.Release();
        }
    }

    public Task RemoveProjectAsync(
        string workspaceRoot,
        Guid projectId,
        bool deleteDirectoryFromDisk,
        CancellationToken cancellationToken = default) =>
        RemoveProjectsBatchAsync(workspaceRoot, [projectId], deleteDirectoryFromDisk, cancellationToken);

    public async Task RemoveProjectsBatchAsync(
        string workspaceRoot,
        IReadOnlyList<Guid> projectIds,
        bool deleteDirectoriesFromDisk,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (projectIds.Count == 0)
        {
            return;
        }

        var idSet = new HashSet<Guid>(projectIds);
        var directoriesToDelete = new List<string>();

        await _catalogGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var catalog = await GetCatalogCachedLockedAsync(workspaceRoot, cancellationToken).ConfigureAwait(false);
            var matching = catalog.Projects.Where(p => idSet.Contains(p.Id)).ToList();
            if (matching.Count == 0)
            {
                return;
            }

            if (deleteDirectoriesFromDisk)
            {
                foreach (var entry in matching)
                {
                    if (!string.IsNullOrWhiteSpace(entry.RelativePath))
                    {
                        directoriesToDelete.Add(PathSanitizer.CombineUnderRoot(workspaceRoot, entry.NormalizedRelativePath));
                    }
                }
            }

            catalog.Projects.RemoveAll(p => idSet.Contains(p.Id));
            await SaveCatalogCachedLockedAsync(workspaceRoot, catalog, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _catalogGate.Release();
        }

        foreach (var directoryToDelete in directoriesToDelete)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Directory.Exists(directoryToDelete))
            {
                await Task.Run(() => Directory.Delete(directoryToDelete, recursive: true), cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private async Task EnsureOptionalDocsAsync(
        string projectFullPath,
        string name,
        ProjectCategory category,
        string? customCategoryId,
        string description,
        bool createReadme,
        bool createGitIgnore,
        CancellationToken cancellationToken)
    {
        if (createReadme && !File.Exists(Path.Combine(projectFullPath, "README.md")))
        {
            var readmeContent = $"# {name}\n\n{description}\n";
            await File.WriteAllTextAsync(Path.Combine(projectFullPath, "README.md"), readmeContent, cancellationToken)
                .ConfigureAwait(false);
        }

        if (createGitIgnore && !File.Exists(Path.Combine(projectFullPath, ".gitignore")))
        {
            var meta = _templateService.GetMetadata(category, customCategoryId);
            var ignoreContent = $"# {meta.DisplayName}\n*.tmp\n.DS_Store\nThumbs.db\n";
            await File.WriteAllTextAsync(Path.Combine(projectFullPath, ".gitignore"), ignoreContent, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private bool ScanWorkspaceFoldersIntoCatalog(string workspaceRoot, WorkspaceCatalog catalog)
    {
        var categoryFolders = new Dictionary<string, CategoryMetadata>(StringComparer.OrdinalIgnoreCase);
        foreach (var cat in _templateService.GetAllCategories())
        {
            categoryFolders.TryAdd(cat.FolderName, cat);
        }

        var knownPaths = new HashSet<string>(
            catalog.Projects.Select(static p => p.NormalizedRelativePath),
            StringComparer.OrdinalIgnoreCase);

        var added = false;

        IEnumerable<string> topLevelDirs;
        try
        {
            topLevelDirs = Directory.EnumerateDirectories(workspaceRoot);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }

        foreach (var dir in topLevelDirs)
        {
            var dirName = Path.GetFileName(dir);
            if (dirName.StartsWith('.'))
            {
                continue;
            }

            if (categoryFolders.TryGetValue(dirName, out var categoryFromFolder))
            {
                IEnumerable<string> projectDirs;
                try
                {
                    projectDirs = Directory.EnumerateDirectories(dir);
                }
                catch
                {
                    continue;
                }

                foreach (var projectDir in projectDirs)
                {
                    var projFolderName = Path.GetFileName(projectDir);
                    if (projFolderName.StartsWith('.'))
                    {
                        continue;
                    }

                    var relPath = Path.GetRelativePath(workspaceRoot, projectDir);
                    if (knownPaths.Add(relPath))
                    {
                        var detected = _detectorService.DetectFromPaths([projectDir]);
                        catalog.Projects.Add(new ProjectEntry
                        {
                            Id = Guid.NewGuid(),
                            Name = projFolderName,
                            RelativePath = relPath,
                            Category = categoryFromFolder.Category,
                            CustomCategoryId = categoryFromFolder.CustomCategoryId,
                            Status = ProjectStatus.Planned,
                            Priority = ProjectPriority.Medium,
                            Tags = detected.DetectedTags.ToList(),
                            CreatedAtUtc = Directory.GetCreationTimeUtc(projectDir),
                            UpdatedAtUtc = Directory.GetLastWriteTimeUtc(projectDir)
                        });
                        added = true;
                    }
                }
            }
            else
            {
                var relPath = Path.GetRelativePath(workspaceRoot, dir);
                if (knownPaths.Add(relPath))
                {
                    var detected = _detectorService.DetectFromPaths([dir]);
                    catalog.Projects.Add(new ProjectEntry
                    {
                        Id = Guid.NewGuid(),
                        Name = dirName,
                        RelativePath = relPath,
                        Category = detected.SuggestedCategory,
                        Status = ProjectStatus.Planned,
                        Priority = ProjectPriority.Medium,
                        Tags = detected.DetectedTags.ToList(),
                        CreatedAtUtc = Directory.GetCreationTimeUtc(dir),
                        UpdatedAtUtc = Directory.GetLastWriteTimeUtc(dir)
                    });
                    added = true;
                }
            }
        }

        return added;
    }

    private async Task<WorkspaceCatalog> GetCatalogCachedLockedAsync(string workspaceRoot, CancellationToken cancellationToken)
    {
        var normalizedRoot = Path.GetFullPath(workspaceRoot);
        var catalogPath = JsonDataStore.GetCatalogFilePath(normalizedRoot);
        var diskWriteUtc = File.Exists(catalogPath) ? File.GetLastWriteTimeUtc(catalogPath) : DateTime.MinValue;

        if (_cachedCatalog is not null
            && string.Equals(_cachedWorkspaceRoot, normalizedRoot, StringComparison.OrdinalIgnoreCase)
            && _cachedCatalogWriteUtc == diskWriteUtc)
        {
            return _cachedCatalog;
        }

        var loaded = await _dataStore.LoadCatalogAsync(normalizedRoot, cancellationToken).ConfigureAwait(false);
        _cachedWorkspaceRoot = normalizedRoot;
        _cachedCatalog = loaded;
        _cachedCatalogWriteUtc = File.Exists(catalogPath) ? File.GetLastWriteTimeUtc(catalogPath) : DateTime.MinValue;
        return loaded;
    }

    private async Task SaveCatalogCachedLockedAsync(string workspaceRoot, WorkspaceCatalog catalog, CancellationToken cancellationToken)
    {
        var normalizedRoot = Path.GetFullPath(workspaceRoot);
        await _dataStore.SaveCatalogAsync(normalizedRoot, catalog, cancellationToken).ConfigureAwait(false);

        var catalogPath = JsonDataStore.GetCatalogFilePath(normalizedRoot);
        _cachedWorkspaceRoot = normalizedRoot;
        _cachedCatalog = catalog;
        _cachedCatalogWriteUtc = File.Exists(catalogPath) ? File.GetLastWriteTimeUtc(catalogPath) : DateTime.MinValue;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cachedCatalog = null;
        _cachedWorkspaceRoot = null;
        _catalogGate.Dispose();
    }
}
