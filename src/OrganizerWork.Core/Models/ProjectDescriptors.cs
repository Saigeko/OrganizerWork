namespace OrganizerWork.Core.Models;

public sealed record CategoryMetadata(
    ProjectCategory Category,
    string DisplayName,
    string FolderName,
    string ShortDescription,
    string Glyph,
    string AccentHex,
    IReadOnlyList<string> DefaultSubfolders,
    string? CustomCategoryId = null)
{
    public bool IsCustom => !string.IsNullOrWhiteSpace(CustomCategoryId);
    public string Key => IsCustom ? $"custom:{CustomCategoryId}" : $"builtin:{Category}";
}

public sealed record FileEntryInfo(
    string Name,
    string FullPath,
    bool IsDirectory,
    long SizeBytes,
    DateTimeOffset LastModifiedUtc);

public sealed record ProjectRuntimeStats(
    bool DirectoryExists,
    int TopLevelItemsCount,
    int SampledFilesCount,
    long SampledSizeBytes,
    bool SizeTruncated,
    string? GitBranch);

public sealed record ProjectDetectionResult(
    ProjectCategory SuggestedCategory,
    string SuggestedName,
    IReadOnlyList<string> DetectedTags,
    string Reason);

public sealed record TransferProgress(
    string CurrentItemName,
    int ProcessedFiles,
    int TotalFiles,
    long ProcessedBytes,
    long TotalBytes);
