using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using OrganizerWork.Core.Models;

namespace OrganizerWork.Core.Services;

/// <summary>
/// Checks GitHub Releases for newer OrganizerWork versions and streams installer downloads safely.
/// </summary>
public sealed class GitHubUpdateService : IDisposable
{
    public const string DefaultOwner = "Saigeko";
    public const string DefaultRepo = "OrganizerWork";
    public const string RepositoryWebUrl = "https://github.com/Saigeko/OrganizerWork";
    private const int BufferSize = 81920;

    private readonly string _latestReleaseUrl;
    private readonly HttpClient _httpClient;
    private bool _disposed;

    public GitHubUpdateService(
        string owner = DefaultOwner,
        string repo = DefaultRepo,
        HttpMessageHandler? handler = null)
    {
        _latestReleaseUrl = $"https://api.github.com/repos/{owner}/{repo}/releases/latest";

        _httpClient = handler is null
            ? new HttpClient(new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                AutomaticDecompression = DecompressionMethods.All
            }, disposeHandler: true)
            : new HttpClient(handler, disposeHandler: false);

        _httpClient.Timeout = Timeout.InfiniteTimeSpan;
        _httpClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("OrganizerWork", "1.0"));
        _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public async Task<UpdateCheckResult> CheckForUpdateAsync(
        Version currentVersion,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var normalizedCurrent = NormalizeVersion(currentVersion);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));

        try
        {
            using var response = await _httpClient.GetAsync(
                _latestReleaseUrl,
                HttpCompletionOption.ResponseHeadersRead,
                timeoutCts.Token).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.NoReleasesPublished,
                    normalizedCurrent,
                    null,
                    "На GitHub пока не опубликовано ни одного релиза.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.Error,
                    normalizedCurrent,
                    null,
                    $"GitHub вернул код {(int)response.StatusCode}.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return await ParseReleaseStreamAsync(stream, normalizedCurrent, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.Error,
                normalizedCurrent,
                null,
                "Таймаут подключения к GitHub.");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.Error,
                normalizedCurrent,
                null,
                $"Не удалось проверить обновления: {ex.Message}");
        }
    }

    public static async Task<UpdateCheckResult> ParseReleaseStreamAsync(
        Stream jsonStream,
        Version currentVersion,
        CancellationToken cancellationToken = default)
    {
        using var doc = await JsonDocument.ParseAsync(jsonStream, cancellationToken: cancellationToken).ConfigureAwait(false);
        return EvaluateReleaseElement(doc.RootElement, NormalizeVersion(currentVersion));
    }

    public static UpdateCheckResult EvaluateReleaseElement(JsonElement root, Version normalizedCurrent)
    {
        var tagName = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? string.Empty : string.Empty;
        var parsedVersion = TryParseVersion(tagName);
        if (parsedVersion is null)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.Error,
                normalizedCurrent,
                null,
                $"Не удалось распознать версию релиза «{tagName}».");
        }

        if (parsedVersion <= normalizedCurrent)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.UpToDate,
                normalizedCurrent,
                null,
                $"У вас актуальная версия ({FormatVersion(normalizedCurrent)}).");
        }

        var title = root.TryGetProperty("name", out var nameEl) && !string.IsNullOrWhiteSpace(nameEl.GetString())
            ? nameEl.GetString()!.Trim()
            : tagName;

        var notes = root.TryGetProperty("body", out var bodyEl) ? (bodyEl.GetString() ?? string.Empty).Trim() : string.Empty;
        var htmlUrl = root.TryGetProperty("html_url", out var htmlEl) && !string.IsNullOrWhiteSpace(htmlEl.GetString())
            ? htmlEl.GetString()!
            : $"{RepositoryWebUrl}/releases/latest";

        DateTimeOffset? publishedAt = null;
        if (root.TryGetProperty("published_at", out var pubEl) && pubEl.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(pubEl.GetString(), out var parsedDate))
        {
            publishedAt = parsedDate;
        }

        string? downloadUrl = null;
        string? assetName = null;
        long assetSize = 0;

        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            (downloadUrl, assetName, assetSize) = SelectBestInstallerAsset(assetsEl);
        }

        var info = new ReleaseUpdateInfo(
            tagName,
            parsedVersion,
            title,
            notes,
            htmlUrl,
            downloadUrl,
            assetName,
            assetSize,
            publishedAt);

        return new UpdateCheckResult(
            UpdateCheckStatus.UpdateAvailable,
            normalizedCurrent,
            info,
            $"Доступна новая версия {FormatVersion(parsedVersion)}.");
    }

    public async Task<string> DownloadInstallerAsync(
        ReleaseUpdateInfo release,
        string destinationDirectory,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(release.DownloadUrl))
        {
            throw new InvalidOperationException("В релизе нет прикреплённого установщика (.exe).");
        }

        Directory.CreateDirectory(destinationDirectory);

        var safeFileName = PathSanitizer.SanitizeFolderName(
            string.IsNullOrWhiteSpace(release.AssetFileName) ? "OrganizerWork-Setup.exe" : release.AssetFileName,
            "OrganizerWork-Setup.exe");
        var destinationPath = Path.Combine(destinationDirectory, safeFileName);
        var partPath = $"{destinationPath}.{Guid.NewGuid():N}.part";

        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromMinutes(10));

        try
        {
            using var response = await _httpClient.GetAsync(
                release.DownloadUrl,
                HttpCompletionOption.ResponseHeadersRead,
                timeoutCts.Token).ConfigureAwait(false);

            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? release.AssetSizeBytes;
            long downloadedBytes = 0;

            await using (var remoteStream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false))
            await using (var fileStream = new FileStream(
                partPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                BufferSize,
                useAsync: true))
            {
                int bytesRead;
                while ((bytesRead = await remoteStream.ReadAsync(buffer.AsMemory(0, BufferSize), timeoutCts.Token).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), timeoutCts.Token).ConfigureAwait(false);
                    downloadedBytes += bytesRead;
                    progress?.Report(new TransferProgress(safeFileName, 0, 1, downloadedBytes, Math.Max(totalBytes, downloadedBytes)));
                }

                await fileStream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
            }

            File.Move(partPath, destinationPath, overwrite: true);
            progress?.Report(new TransferProgress(safeFileName, 1, 1, downloadedBytes, Math.Max(totalBytes, downloadedBytes)));
            return destinationPath;
        }
        catch
        {
            TryDeleteFile(partPath);
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static Version? TryParseVersion(string? rawTag)
    {
        if (string.IsNullOrWhiteSpace(rawTag))
        {
            return null;
        }

        var cleaned = rawTag.Trim().TrimStart('v', 'V');
        var dashIndex = cleaned.IndexOf('-');
        if (dashIndex > 0)
        {
            cleaned = cleaned[..dashIndex];
        }

        var plusIndex = cleaned.IndexOf('+');
        if (plusIndex > 0)
        {
            cleaned = cleaned[..plusIndex];
        }

        if (!Version.TryParse(cleaned, out var parsed))
        {
            return null;
        }

        return NormalizeVersion(parsed);
    }

    public static Version NormalizeVersion(Version version) => new(
        Math.Max(0, version.Major),
        Math.Max(0, version.Minor),
        Math.Max(0, version.Build),
        Math.Max(0, version.Revision));

    public static string FormatVersion(Version version)
    {
        var norm = NormalizeVersion(version);
        return norm.Revision > 0
            ? $"v{norm.Major}.{norm.Minor}.{norm.Build}.{norm.Revision}"
            : $"v{norm.Major}.{norm.Minor}.{norm.Build}";
    }

    private static (string? Url, string? Name, long Size) SelectBestInstallerAsset(JsonElement assetsArray)
    {
        string? fallbackExeUrl = null;
        string? fallbackExeName = null;
        long fallbackExeSize = 0;

        foreach (var asset in assetsArray.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
            var url = asset.TryGetProperty("browser_download_url", out var uEl) ? uEl.GetString() : null;
            var size = asset.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out var len) ? len : 0;

            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            if (name.Equals("OrganizerWork-Setup.exe", StringComparison.OrdinalIgnoreCase))
            {
                return (url, name, size);
            }

            if (fallbackExeUrl is null && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                fallbackExeUrl = url;
                fallbackExeName = name;
                fallbackExeSize = size;
            }
        }

        return (fallbackExeUrl, fallbackExeName, fallbackExeSize);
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
            // Ignore cleanup failures.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _httpClient.Dispose();
    }
}
