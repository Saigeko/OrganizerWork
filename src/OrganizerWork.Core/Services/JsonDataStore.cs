using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using OrganizerWork.Core.Models;

namespace OrganizerWork.Core.Services;

/// <summary>
/// Thread-safe, atomic streaming JSON persistence using source-generated metadata (zero reflection).
/// </summary>
public sealed class JsonDataStore : IDisposable
{
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private bool _disposed;

    public static string GetCatalogFilePath(string workspaceRoot) =>
        Path.Combine(workspaceRoot, ".organizer", "catalog.json");

    public static string GetDefaultSettingsFilePath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(appData, "OrganizerWork", "settings.json");
    }

    public async Task<WorkspaceCatalog> LoadCatalogAsync(string workspaceRoot, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var path = GetCatalogFilePath(workspaceRoot);
        var catalog = await ReadJsonAsync(path, OrganizerJsonContext.Default.WorkspaceCatalog, cancellationToken).ConfigureAwait(false);
        return catalog ?? new WorkspaceCatalog();
    }

    public async Task SaveCatalogAsync(string workspaceRoot, WorkspaceCatalog catalog, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        catalog.LastUpdatedUtc = DateTimeOffset.UtcNow;
        var path = GetCatalogFilePath(workspaceRoot);
        await WriteJsonAtomicAsync(path, catalog, OrganizerJsonContext.Default.WorkspaceCatalog, cancellationToken).ConfigureAwait(false);
    }

    public async Task<AppSettings> LoadSettingsAsync(string? settingsPath = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var path = settingsPath ?? GetDefaultSettingsFilePath();
        return await ReadJsonAsync(path, OrganizerJsonContext.Default.AppSettings, cancellationToken).ConfigureAwait(false) ?? new AppSettings();
    }

    public async Task SaveSettingsAsync(AppSettings settings, string? settingsPath = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var path = settingsPath ?? GetDefaultSettingsFilePath();
        await WriteJsonAtomicAsync(path, settings, OrganizerJsonContext.Default.AppSettings, cancellationToken).ConfigureAwait(false);
    }

    private async Task<T?> ReadJsonAsync<T>(string path, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken) where T : class
    {
        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 16384,
                useAsync: true);

            return await JsonSerializer.DeserializeAsync(stream, typeInfo, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task WriteJsonAtomicAsync<T>(string path, T payload, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken)
    {
        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                await using (var stream = new FileStream(
                    tempPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 16384,
                    useAsync: true))
                {
                    await JsonSerializer.SerializeAsync(stream, payload, typeInfo, cancellationToken).ConfigureAwait(false);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                File.Move(tempPath, path, overwrite: true);
            }
            catch
            {
                TryDeleteFile(tempPath);
                throw;
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup of temp file.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ioLock.Dispose();
    }
}
