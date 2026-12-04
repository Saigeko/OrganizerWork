using System.Buffers;
using System.IO.Compression;
using OrganizerWork.Core.Models;

namespace OrganizerWork.Core.Services;

/// <summary>
/// Streams dropped files, directories, and archives with pooled buffers and path-safety checks.
/// </summary>
public sealed class FileTransferService
{
    private const int BufferSize = 81920;

    public async Task TransferItemsIntoDirectoryAsync(
        IReadOnlyList<string> sourcePaths,
        string destinationDirectory,
        DropTransferMode mode,
        bool extractSingleZipArchive = false,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        Directory.CreateDirectory(destinationDirectory);

        var validSources = sourcePaths
            .Where(static p => !string.IsNullOrWhiteSpace(p) && (File.Exists(p) || Directory.Exists(p)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (validSources.Count == 0)
        {
            return;
        }

        if (extractSingleZipArchive
            && validSources.Count == 1
            && File.Exists(validSources[0])
            && Path.GetExtension(validSources[0]).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            await ExtractZipSafelyAsync(validSources[0], destinationDirectory, progress, cancellationToken)
                .ConfigureAwait(false);

            if (mode == DropTransferMode.Move)
            {
                File.Delete(validSources[0]);
            }
            return;
        }

        var (totalFiles, totalBytes) = EstimateTransfer(validSources, cancellationToken);
        var state = new TransferState(totalFiles, totalBytes);

        foreach (var source in validSources)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (Directory.Exists(source))
            {
                if (PathSanitizer.IsSubPathOf(source, destinationDirectory))
                {
                    throw new InvalidOperationException("Нельзя скопировать или переместить папку внутрь самой себя.");
                }

                // If dropping a single folder whose name matches a new empty destination? No, keep subfolder name unless importing root.
                var targetDir = PathSanitizer.EnsureUniqueDirectoryPath(
                    Path.Combine(destinationDirectory, Path.GetFileName(source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))));

                await TransferDirectoryAsync(source, targetDir, mode, state, progress, cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (File.Exists(source))
            {
                var targetFile = PathSanitizer.EnsureUniqueFilePath(
                    Path.Combine(destinationDirectory, Path.GetFileName(source)));

                await TransferFileAsync(source, targetFile, mode, state, progress, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Imports a single source directory's contents directly into <paramref name="projectDirectory"/>
    /// (used when creating a new project from a dropped folder so files aren't double-nested).
    /// </summary>
    public async Task ImportDroppedItemsToProjectRootAsync(
        IReadOnlyList<string> sourcePaths,
        string projectDirectory,
        DropTransferMode mode,
        bool extractSingleZipArchive = false,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        Directory.CreateDirectory(projectDirectory);

        var validSources = sourcePaths
            .Where(static p => !string.IsNullOrWhiteSpace(p) && (File.Exists(p) || Directory.Exists(p)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (validSources.Count == 1 && Directory.Exists(validSources[0]))
        {
            var sourceDir = validSources[0];
            if (PathSanitizer.IsSubPathOf(sourceDir, projectDirectory))
            {
                throw new InvalidOperationException("Нельзя импортировать папку внутрь самой себя.");
            }

            var (totalFiles, totalBytes) = EstimateTransfer([sourceDir], cancellationToken);
            var state = new TransferState(totalFiles, totalBytes);

            await CopyOrMoveDirectoryContentsAsync(sourceDir, projectDirectory, mode, state, progress, cancellationToken)
                .ConfigureAwait(false);

            if (mode == DropTransferMode.Move)
            {
                TryDeleteEmptyDirectory(sourceDir);
            }
            return;
        }

        await TransferItemsIntoDirectoryAsync(
            validSources,
            projectDirectory,
            mode,
            extractSingleZipArchive,
            progress,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task TransferDirectoryAsync(
        string sourceDir,
        string destinationDir,
        DropTransferMode mode,
        TransferState state,
        IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (mode == DropTransferMode.Move && CanMoveAtomically(sourceDir, destinationDir))
        {
            Directory.Move(sourceDir, destinationDir);
            state.ProcessedFiles += 1;
            progress?.Report(new TransferProgress(Path.GetFileName(destinationDir), state.ProcessedFiles, Math.Max(state.TotalFiles, 1), state.TotalBytes, state.TotalBytes));
            return;
        }

        await CopyOrMoveDirectoryContentsAsync(sourceDir, destinationDir, mode, state, progress, cancellationToken)
            .ConfigureAwait(false);

        if (mode == DropTransferMode.Move)
        {
            TryDeleteEmptyDirectory(sourceDir);
        }
    }

    private static async Task CopyOrMoveDirectoryContentsAsync(
        string sourceDir,
        string destinationDir,
        DropTransferMode mode,
        TransferState state,
        IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(destinationDir);

        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var targetFile = PathSanitizer.EnsureUniqueFilePath(Path.Combine(destinationDir, Path.GetFileName(file)));
            await TransferFileAsync(file, targetFile, mode, state, progress, cancellationToken).ConfigureAwait(false);
        }

        foreach (var subDir in Directory.EnumerateDirectories(sourceDir))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var targetSubDir = Path.Combine(destinationDir, Path.GetFileName(subDir));
            await CopyOrMoveDirectoryContentsAsync(subDir, targetSubDir, mode, state, progress, cancellationToken)
                .ConfigureAwait(false);

            if (mode == DropTransferMode.Move)
            {
                TryDeleteEmptyDirectory(subDir);
            }
        }
    }

    private static async Task TransferFileAsync(
        string sourceFile,
        string destinationFile,
        DropTransferMode mode,
        TransferState state,
        IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken)
    {
        var fileInfo = new FileInfo(sourceFile);
        var fileSize = fileInfo.Exists ? fileInfo.Length : 0L;
        var fileName = Path.GetFileName(sourceFile);

        if (mode == DropTransferMode.Move && CanMoveAtomically(sourceFile, destinationFile))
        {
            File.Move(sourceFile, destinationFile);
            state.ProcessedFiles++;
            state.ProcessedBytes += fileSize;
            progress?.Report(new TransferProgress(fileName, state.ProcessedFiles, Math.Max(state.TotalFiles, state.ProcessedFiles), state.ProcessedBytes, Math.Max(state.TotalBytes, state.ProcessedBytes)));
            return;
        }

        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            await using (var sourceStream = new FileStream(
                sourceFile,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                BufferSize,
                useAsync: true))
            await using (var destStream = new FileStream(
                destinationFile,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                BufferSize,
                useAsync: true))
            {
                int bytesRead;
                while ((bytesRead = await sourceStream.ReadAsync(buffer.AsMemory(0, BufferSize), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await destStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                    state.ProcessedBytes += bytesRead;
                    progress?.Report(new TransferProgress(fileName, state.ProcessedFiles, Math.Max(state.TotalFiles, 1), state.ProcessedBytes, Math.Max(state.TotalBytes, state.ProcessedBytes)));
                }
            }

            File.SetLastWriteTimeUtc(destinationFile, fileInfo.LastWriteTimeUtc);
            state.ProcessedFiles++;
            progress?.Report(new TransferProgress(fileName, state.ProcessedFiles, Math.Max(state.TotalFiles, state.ProcessedFiles), state.ProcessedBytes, Math.Max(state.TotalBytes, state.ProcessedBytes)));

            if (mode == DropTransferMode.Move)
            {
                File.Delete(sourceFile);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async Task ExtractZipSafelyAsync(
        string zipPath,
        string destinationDirectory,
        IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken)
    {
        var fullDestRoot = Path.GetFullPath(destinationDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        await using var zipStream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: false);

        var fileEntries = archive.Entries.Where(static e => !string.IsNullOrEmpty(e.Name)).ToList();
        var totalFiles = fileEntries.Count;
        var totalBytes = fileEntries.Sum(static e => e.Length);
        var processedFiles = 0;
        long processedBytes = 0;

        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var destinationPath = Path.GetFullPath(Path.Combine(fullDestRoot, entry.FullName));
                if (!destinationPath.StartsWith(fullDestRoot, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Архив содержит небезопасный путь: {entry.FullName}");
                }

                if (string.IsNullOrEmpty(entry.Name))
                {
                    Directory.CreateDirectory(destinationPath);
                    continue;
                }

                var parentDir = Path.GetDirectoryName(destinationPath);
                if (!string.IsNullOrEmpty(parentDir))
                {
                    Directory.CreateDirectory(parentDir);
                }

                var finalPath = PathSanitizer.EnsureUniqueFilePath(destinationPath);
                await using var entryStream = entry.Open();
                await using var outStream = new FileStream(finalPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);

                int bytesRead;
                while ((bytesRead = await entryStream.ReadAsync(buffer.AsMemory(0, BufferSize), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await outStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                    processedBytes += bytesRead;
                }

                processedFiles++;
                progress?.Report(new TransferProgress(entry.Name, processedFiles, Math.Max(totalFiles, 1), processedBytes, Math.Max(totalBytes, 1)));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static (int TotalFiles, long TotalBytes) EstimateTransfer(
        IEnumerable<string> sources,
        CancellationToken cancellationToken)
    {
        var files = 0;
        long bytes = 0;

        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (File.Exists(source))
            {
                files++;
                bytes += new FileInfo(source).Length;
            }
            else if (Directory.Exists(source))
            {
                foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    files++;
                    bytes += new FileInfo(file).Length;
                }
            }
        }

        return (files, bytes);
    }

    private static bool CanMoveAtomically(string source, string destination)
    {
        var sourceRoot = Path.GetPathRoot(Path.GetFullPath(source));
        var destRoot = Path.GetPathRoot(Path.GetFullPath(destination));
        return string.Equals(sourceRoot, destRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static void TryDeleteEmptyDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory, recursive: false);
            }
        }
        catch
        {
            // Ignore cleanup failure for non-empty or locked folders.
        }
    }

    private sealed class TransferState(int totalFiles, long totalBytes)
    {
        public int TotalFiles { get; } = totalFiles;
        public long TotalBytes { get; } = totalBytes;
        public int ProcessedFiles { get; set; }
        public long ProcessedBytes { get; set; }
    }
}
