using System.Diagnostics;
using OrganizerWork.Core.Services;

namespace OrganizerWork.App.Services;

public sealed class WindowsDesktopLauncher : IDesktopLauncher
{
    public bool OpenFolderInExplorer(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return false;
        }

        return TryStart(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{folderPath}\"",
            UseShellExecute = true
        });
    }

    public bool OpenInVsCode(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return false;
        }

        return TryStart(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c code \"{folderPath}\"",
            CreateNoWindow = true,
            UseShellExecute = false
        });
    }

    public bool OpenTerminal(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return false;
        }

        if (TryStart(new ProcessStartInfo
        {
            FileName = "wt.exe",
            Arguments = $"-d \"{folderPath}\"",
            UseShellExecute = true
        }))
        {
            return true;
        }

        return TryStart(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            WorkingDirectory = folderPath,
            UseShellExecute = true
        });
    }

    public bool OpenWithDefaultApp(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || (!File.Exists(filePath) && !Directory.Exists(filePath)))
        {
            return false;
        }

        return TryStart(new ProcessStartInfo
        {
            FileName = filePath,
            UseShellExecute = true
        });
    }

    public bool OpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return false;
        }

        return TryStart(new ProcessStartInfo
        {
            FileName = uri.AbsoluteUri,
            UseShellExecute = true
        });
    }

    private static bool TryStart(ProcessStartInfo startInfo)
    {
        try
        {
            using var process = Process.Start(startInfo);
            return process is not null;
        }
        catch
        {
            return false;
        }
    }
}
