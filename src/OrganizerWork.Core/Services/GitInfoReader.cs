namespace OrganizerWork.Core.Services;

/// <summary>
/// Reads the current Git branch directly from .git/HEAD without spawning external processes.
/// </summary>
public static class GitInfoReader
{
    public static string? TryReadBranchName(string projectDirectory)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory) || !Directory.Exists(projectDirectory))
        {
            return null;
        }

        var headPath = Path.Combine(projectDirectory, ".git", "HEAD");
        if (!File.Exists(headPath))
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(headPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            var line = reader.ReadLine()?.Trim();
            if (string.IsNullOrEmpty(line))
            {
                return null;
            }

            const string refPrefix = "ref: refs/heads/";
            if (line.StartsWith(refPrefix, StringComparison.Ordinal))
            {
                return line[refPrefix.Length..];
            }

            const string genericRefPrefix = "ref: ";
            if (line.StartsWith(genericRefPrefix, StringComparison.Ordinal))
            {
                return line[genericRefPrefix.Length..];
            }

            return line.Length >= 7 ? line[..7] : line;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
