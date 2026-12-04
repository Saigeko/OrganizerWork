using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;

namespace OrganizerWork.Setup.Services;

public sealed record InstallProgress(string CurrentFile, int ProcessedFiles, int TotalFiles, double Percent);

public sealed record InstallOptions(
    string InstallDirectory,
    bool CreateDesktopShortcut,
    bool CreateStartMenuShortcuts,
    bool RegisterInWindowsApps);

public static class InstallEngine
{
    private const int BufferSize = 81920;
    private const string PayloadResourceSuffix = "payload.zip";

    public static string GetDefaultInstallDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Programs", "OrganizerWork");
    }

    public static async Task<string> InstallAsync(
        InstallOptions options,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        var targetRoot = Path.GetFullPath(options.InstallDirectory);
        var normalizedRoot = targetRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                             + Path.DirectorySeparatorChar;

        Directory.CreateDirectory(targetRoot);
        await EnsureTargetProcessesClosedAsync(normalizedRoot, cancellationToken).ConfigureAwait(false);

        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(static n => n.EndsWith(PayloadResourceSuffix, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Встроенный архив приложения (payload.zip) не найден.");

        long totalBytesExtracted = 0;

        await using (var resourceStream = assembly.GetManifestResourceStream(resourceName)
                                          ?? throw new InvalidOperationException("Не удалось открыть архив установки."))
        using (var archive = new ZipArchive(resourceStream, ZipArchiveMode.Read, leaveOpen: false))
        {
            var fileEntries = archive.Entries.Where(static e => !string.IsNullOrEmpty(e.Name)).ToList();
            var totalFiles = fileEntries.Count;
            var processedFiles = 0;

            var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
            try
            {
                foreach (var entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var destinationPath = Path.GetFullPath(Path.Combine(normalizedRoot, entry.FullName));
                    if (!destinationPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException($"Небезопасный путь в архиве: {entry.FullName}");
                    }

                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(destinationPath);
                        continue;
                    }

                    var parent = Path.GetDirectoryName(destinationPath);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        Directory.CreateDirectory(parent);
                    }

                    await using (var entryStream = entry.Open())
                    await using (var fileStream = await OpenDestinationWithRetryAsync(destinationPath, cancellationToken).ConfigureAwait(false))
                    {
                        int read;
                        while ((read = await entryStream.ReadAsync(buffer.AsMemory(0, BufferSize), cancellationToken).ConfigureAwait(false)) > 0)
                        {
                            await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                            totalBytesExtracted += read;
                        }
                    }

                    processedFiles++;
                    var percent = totalFiles > 0 ? (double)processedFiles / totalFiles * 100.0 : 100.0;
                    progress?.Report(new InstallProgress(entry.Name, processedFiles, totalFiles, percent));
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        var exePath = Path.Combine(targetRoot, "OrganizerWork.exe");
        var uninstallerPath = Path.Combine(targetRoot, "Uninstall.exe");

        var currentSetupExe = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(currentSetupExe)
            && File.Exists(currentSetupExe)
            && !string.Equals(Path.GetFullPath(currentSetupExe), Path.GetFullPath(uninstallerPath), StringComparison.OrdinalIgnoreCase))
        {
            await using var sourceStream = File.OpenRead(currentSetupExe);
            await using var destStream = await OpenDestinationWithRetryAsync(uninstallerPath, cancellationToken).ConfigureAwait(false);
            await sourceStream.CopyToAsync(destStream, BufferSize, cancellationToken).ConfigureAwait(false);
        }

        if (options.CreateDesktopShortcut)
        {
            ShellShortcutHelper.CreateShortcut(
                ShellShortcutHelper.GetDesktopShortcutPath(),
                exePath,
                targetRoot,
                "OrganizerWork — Dev Project Hub by Terminal11",
                iconLocation: exePath);
        }

        if (options.CreateStartMenuShortcuts)
        {
            var startFolder = ShellShortcutHelper.GetStartMenuFolderPath();
            ShellShortcutHelper.CreateShortcut(
                Path.Combine(startFolder, "OrganizerWork.lnk"),
                exePath,
                targetRoot,
                "OrganizerWork — Dev Project Hub by Terminal11",
                iconLocation: exePath);

            if (File.Exists(uninstallerPath))
            {
                ShellShortcutHelper.CreateShortcut(
                    Path.Combine(startFolder, "Удалить OrganizerWork.lnk"),
                    uninstallerPath,
                    targetRoot,
                    "Удалить OrganizerWork",
                    arguments: $"--uninstall \"{targetRoot}\"",
                    iconLocation: uninstallerPath);
            }
        }

        if (options.RegisterInWindowsApps)
        {
            ShellShortcutHelper.RegisterUninstallEntry(
                targetRoot,
                exePath,
                uninstallerPath,
                totalBytesExtracted / 1024);
        }

        ShellShortcutHelper.NotifyShellIconsChanged();

        return exePath;
    }

    private static async Task<FileStream> OpenDestinationWithRetryAsync(string destinationPath, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 15; attempt++)
        {
            try
            {
                return new FileStream(
                    destinationPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    BufferSize,
                    useAsync: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 14)
            {
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }
        }

        return new FileStream(
            destinationPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            BufferSize,
            useAsync: true);
    }

    private static async Task EnsureTargetProcessesClosedAsync(string normalizedRoot, CancellationToken cancellationToken)
    {
        var currentPid = Environment.ProcessId;
        var closedAny = false;

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.Id == currentPid)
                {
                    continue;
                }

                string? mainModulePath = null;
                try
                {
                    mainModulePath = process.MainModule?.FileName;
                }
                catch
                {
                    // Protected/exited processes cannot expose MainModule; fall back to process name check.
                }

                var isTargetPath = !string.IsNullOrWhiteSpace(mainModulePath)
                    && Path.GetFullPath(mainModulePath).StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
                var isAppName = string.Equals(process.ProcessName, "OrganizerWork", StringComparison.OrdinalIgnoreCase);

                if (!isTargetPath && !isAppName)
                {
                    continue;
                }

                closedAny = true;

                if (process.CloseMainWindow())
                {
                    for (var attempt = 0; attempt < 15; attempt++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (process.HasExited)
                        {
                            break;
                        }

                        await Task.Delay(150, cancellationToken).ConfigureAwait(false);
                    }
                }

                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: false);
                    using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    waitCts.CancelAfter(TimeSpan.FromSeconds(5));
                    await process.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Ignore processes that already exited or are inaccessible.
            }
            finally
            {
                process.Dispose();
            }
        }

        if (closedAny)
        {
            // Allow Windows brief time to unmap native DLL handles (such as clrjit.dll) after exit.
            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        }
    }

    public static void Uninstall(string installDirectory)
    {
        ShellShortcutHelper.RemoveShortcutsAndRegistration();

        if (string.IsNullOrWhiteSpace(installDirectory) || !Directory.Exists(installDirectory))
        {
            return;
        }

        var currentExe = Environment.ProcessPath;
        var fullInstallDir = Path.GetFullPath(installDirectory);
        var normalizedDir = fullInstallDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                            + Path.DirectorySeparatorChar;

        Task.Run(() => EnsureTargetProcessesClosedAsync(normalizedDir, CancellationToken.None)).GetAwaiter().GetResult();

        foreach (var dir in Directory.EnumerateDirectories(fullInstallDir))
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch
            {
                // Best-effort cleanup; remaining files handled below.
            }
        }

        foreach (var file in Directory.EnumerateFiles(fullInstallDir))
        {
            if (!string.IsNullOrEmpty(currentExe)
                && string.Equals(Path.GetFullPath(file), Path.GetFullPath(currentExe), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                File.Delete(file);
            }
            catch
            {
                // Skip locked files.
            }
        }

        if (!string.IsNullOrEmpty(currentExe)
            && Path.GetFullPath(currentExe).StartsWith(fullInstallDir, StringComparison.OrdinalIgnoreCase))
        {
            using var cleanupProcess = Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c ping 127.0.0.1 -n 3 > nul & del /f /q \"{currentExe}\" & rmdir /s /q \"{fullInstallDir}\"",
                WorkingDirectory = Path.GetTempPath(),
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
        else
        {
            try
            {
                Directory.Delete(fullInstallDir, recursive: true);
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }
}
