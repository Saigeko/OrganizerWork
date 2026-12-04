namespace OrganizerWork.Core.Services;

/// <summary>
/// Normalizes project and subfolder names to valid, traversal-safe Windows paths.
/// </summary>
public static class PathSanitizer
{
    private static readonly HashSet<string> ReservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();

    public static string SanitizeFolderName(string? rawName, string fallback = "NewProject")
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return fallback;
        }

        var buffer = new char[rawName.Length];
        var length = 0;

        foreach (var ch in rawName.Trim())
        {
            var isInvalid = ch is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|'
                            || Array.IndexOf(InvalidFileNameChars, ch) >= 0
                            || char.IsControl(ch);
            buffer[length++] = isInvalid ? '-' : ch;
        }

        var cleaned = new string(buffer, 0, length);
        while (cleaned.Contains("--", StringComparison.Ordinal))
        {
            cleaned = cleaned.Replace("--", "-", StringComparison.Ordinal);
        }

        cleaned = cleaned.Trim('-', '.', ' ');

        if (string.IsNullOrWhiteSpace(cleaned) || cleaned is "." or "..")
        {
            return fallback;
        }

        if (ReservedWindowsNames.Contains(cleaned))
        {
            cleaned = $"_{cleaned}";
        }

        return cleaned.Length > 100 ? cleaned[..100].TrimEnd('.', ' ') : cleaned;
    }

    /// <summary>
    /// Resolves a relative path safely under <paramref name="rootDirectory"/>, preventing path traversal.
    /// </summary>
    public static string CombineUnderRoot(string rootDirectory, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        var fullRoot = Path.GetFullPath(rootDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        var combined = Path.GetFullPath(Path.Combine(fullRoot, relativePath));
        if (!combined.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Path '{relativePath}' escapes workspace root.");
        }

        return combined;
    }

    public static bool IsSubPathOf(string rootDirectory, string candidatePath)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory) || string.IsNullOrWhiteSpace(candidatePath))
        {
            return false;
        }

        var fullRoot = Path.GetFullPath(rootDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var fullCandidate = Path.GetFullPath(candidatePath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        return fullCandidate.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
    }

    public static string EnsureUniqueDirectoryPath(string desiredPath)
    {
        if (!Directory.Exists(desiredPath) && !File.Exists(desiredPath))
        {
            return desiredPath;
        }

        var parent = Path.GetDirectoryName(desiredPath) ?? string.Empty;
        var name = Path.GetFileName(desiredPath);

        for (var i = 2; i < 10_000; i++)
        {
            var candidate = Path.Combine(parent, $"{name}-{i}");
            if (!Directory.Exists(candidate) && !File.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(parent, $"{name}-{Guid.NewGuid():N}"[..8]);
    }

    public static string EnsureUniqueFilePath(string desiredFilePath)
    {
        if (!File.Exists(desiredFilePath) && !Directory.Exists(desiredFilePath))
        {
            return desiredFilePath;
        }

        var directory = Path.GetDirectoryName(desiredFilePath) ?? string.Empty;
        var baseName = Path.GetFileNameWithoutExtension(desiredFilePath);
        var extension = Path.GetExtension(desiredFilePath);

        for (var i = 2; i < 10_000; i++)
        {
            var candidate = Path.Combine(directory, $"{baseName} ({i}){extension}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(directory, $"{baseName}_{Guid.NewGuid():N}{extension}");
    }
}
