using System.Net;
using System.Text;
using OrganizerWork.Core.Models;
using OrganizerWork.Core.Services;

namespace OrganizerWork.Tests;

public sealed class GitHubUpdateServiceTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"OrganizerWork_Upd_{Guid.NewGuid():N}");

    public GitHubUpdateServiceTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public void TryParseVersion_NormalizesTagsAndPrereleases()
    {
        Assert.Equal(new Version(1, 0, 1, 0), GitHubUpdateService.TryParseVersion("v1.0.1"));
        Assert.Equal(new Version(2, 3, 0, 0), GitHubUpdateService.TryParseVersion("V2.3"));
        Assert.Equal(new Version(1, 2, 0, 0), GitHubUpdateService.TryParseVersion("1.2.0-beta.1"));
        Assert.Null(GitHubUpdateService.TryParseVersion("invalid-tag"));
    }

    [Fact]
    public async Task CheckForUpdate_DetectsNewerReleaseAndPrefersSetupExe()
    {
        const string releaseJson = """
            {
              "tag_name": "v1.2.0",
              "name": "OrganizerWork v1.2.0",
              "body": "- Liquid Glass\n- GitHub Updates",
              "html_url": "https://github.com/Saigeko/OrganizerWork/releases/tag/v1.2.0",
              "published_at": "2026-12-04T04:00:00Z",
              "assets": [
                {
                  "name": "OrganizerWork-Portable.zip",
                  "size": 1000,
                  "browser_download_url": "https://example.invalid/portable.zip"
                },
                {
                  "name": "OrganizerWork-Setup.exe",
                  "size": 2048,
                  "browser_download_url": "https://example.invalid/OrganizerWork-Setup.exe"
                }
              ]
            }
            """;

        using var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(releaseJson, Encoding.UTF8, "application/json")
        });

        using var service = new GitHubUpdateService("Saigeko", "OrganizerWork", handler);
        var result = await service.CheckForUpdateAsync(new Version(1, 0, 0, 0));

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.NotNull(result.AvailableUpdate);
        Assert.Equal("OrganizerWork-Setup.exe", result.AvailableUpdate!.AssetFileName);
        Assert.Equal("https://example.invalid/OrganizerWork-Setup.exe", result.AvailableUpdate.DownloadUrl);
        Assert.Equal(new Version(1, 2, 0, 0), result.AvailableUpdate.ParsedVersion);
    }

    [Fact]
    public async Task CheckForUpdate_Handles404AsNoReleasesPublished()
    {
        using var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var service = new GitHubUpdateService("Saigeko", "OrganizerWork", handler);

        var result = await service.CheckForUpdateAsync(new Version(1, 0, 0, 0));
        Assert.Equal(UpdateCheckStatus.NoReleasesPublished, result.Status);
        Assert.Null(result.AvailableUpdate);
    }

    [Fact]
    public async Task DownloadInstaller_StreamsBytesAtomicallyToTargetPath()
    {
        var payload = Encoding.UTF8.GetBytes("FAKE_SETUP_BINARY_CONTENT");
        using var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload)
        });

        using var service = new GitHubUpdateService("Saigeko", "OrganizerWork", handler);
        var release = new ReleaseUpdateInfo(
            "v1.1.0",
            new Version(1, 1, 0, 0),
            "v1.1.0",
            "Notes",
            "https://github.com/Saigeko/OrganizerWork/releases/tag/v1.1.0",
            "https://example.invalid/OrganizerWork-Setup.exe",
            "OrganizerWork-Setup.exe",
            payload.Length,
            DateTimeOffset.UtcNow);

        var downloadedPath = await service.DownloadInstallerAsync(release, _tempRoot);
        Assert.True(File.Exists(downloadedPath));
        Assert.Equal(payload, await File.ReadAllBytesAsync(downloadedPath));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
