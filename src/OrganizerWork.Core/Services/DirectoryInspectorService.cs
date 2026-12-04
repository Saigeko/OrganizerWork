using System.IO.Enumeration;
using OrganizerWork.Core.Models;

namespace OrganizerWork.Core.Services;

/// <summary>
/// Provides bounded, low-allocation inspection of project directories using native FileSystemEnumerable.
/// </summary>
public sealed class DirectoryInspectorService
{
    private const int MaxStatsEntries = 5_000;

    private static readonly EnumerationOptions SafeTopLevelOptions = new()
    {
        IgnoreInaccessible = true,
        ReturnSpecialDirectories = false,
        AttributesToSkip = FileAttributes.ReparsePoint
    };

    private readonly record struct StatsEntry(bool IsDirectory, long Length, string FullPath, bool IsGitDir);

    public Task<IReadOnlyList<FileEntryInfo>> ListChildrenAsync(
        string directoryPath,
        bool includeHidden = false,
        CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<FileEntryInfo>>(() =>
        {
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            {
                return [];
            }

            var results = new List<FileEntryInfo>();

            try
            {
                var enumerable = new FileSystemEnumerable<FileEntryInfo>(
                    directoryPath,
                    static (ref FileSystemEntry entry) => new FileEntryInfo(
                        entry.FileName.ToString(),
                        entry.ToFullPath(),
                        entry.IsDirectory,
                        entry.IsDirectory ? 0L : entry.Length,
                        entry.LastWriteTimeUtc),
                    SafeTopLevelOptions)
                {
                    ShouldIncludePredicate = includeHidden
                        ? null
                        : static (ref FileSystemEntry entry) => (entry.Attributes & FileAttributes.Hidden) == 0
                };

                foreach (var item in enumerable)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    results.Add(item);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                // Return partial entries collected so far.
            }

            results.Sort(static (a, b) =>
            {
                var dirOrder = b.IsDirectory.CompareTo(a.IsDirectory);
                return dirOrder != 0 ? dirOrder : StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
            });

            return results;
        }, cancellationToken);
    }

    public Task<ProjectRuntimeStats> GetRuntimeStatsAsync(
        string projectDirectory,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(projectDirectory) || !Directory.Exists(projectDirectory))
            {
                return new ProjectRuntimeStats(false, 0, 0, 0, false, null);
            }

            var gitBranch = GitInfoReader.TryReadBranchName(projectDirectory);
            var topLevelCount = 0;
            var sampledFiles = 0;
            long sampledBytes = 0;
            var truncated = false;

            var stack = new Stack<string>();
            stack.Push(projectDirectory);
            var isRootPass = true;

            while (stack.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var current = stack.Pop();

                try
                {
                    var enumerable = new FileSystemEnumerable<StatsEntry>(
                        current,
                        static (ref FileSystemEntry entry) =>
                        {
                            var isDir = entry.IsDirectory;
                            var isGit = isDir && entry.FileName.Equals(".git", StringComparison.OrdinalIgnoreCase);
                            return new StatsEntry(
                                isDir,
                                isDir ? 0L : entry.Length,
                                isDir && !isGit ? entry.ToFullPath() : string.Empty,
                                isGit);
                        },
                        SafeTopLevelOptions);

                    foreach (var entry in enumerable)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        if (isRootPass)
                        {
                            topLevelCount++;
                        }

                        if (sampledFiles >= MaxStatsEntries)
                        {
                            truncated = true;
                            stack.Clear();
                            break;
                        }

                        if (entry.IsDirectory)
                        {
                            if (!entry.IsGitDir)
                            {
                                stack.Push(entry.FullPath);
                            }
                        }
                        else
                        {
                            sampledFiles++;
                            sampledBytes += entry.Length;
                        }
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    // Skip inaccessible directory.
                }

                isRootPass = false;
            }

            return new ProjectRuntimeStats(
                DirectoryExists: true,
                TopLevelItemsCount: topLevelCount,
                SampledFilesCount: sampledFiles,
                SampledSizeBytes: sampledBytes,
                SizeTruncated: truncated,
                GitBranch: gitBranch);
        }, cancellationToken);
    }
}
