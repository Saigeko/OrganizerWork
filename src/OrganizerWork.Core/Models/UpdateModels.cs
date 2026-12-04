namespace OrganizerWork.Core.Models;

public enum UpdateCheckStatus
{
    UpToDate = 0,
    UpdateAvailable = 1,
    NoReleasesPublished = 2,
    Error = 3
}

public sealed record ReleaseUpdateInfo(
    string TagName,
    Version ParsedVersion,
    string Title,
    string ReleaseNotes,
    string HtmlUrl,
    string? DownloadUrl,
    string? AssetFileName,
    long AssetSizeBytes,
    DateTimeOffset? PublishedAtUtc);

public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    Version CurrentVersion,
    ReleaseUpdateInfo? AvailableUpdate,
    string Message);
