using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;

namespace OrganizerWork.Setup.Services;

/// <summary>
/// Creates Windows .lnk shortcuts via COM IShellLinkW and manages HKCU Uninstall registration.
/// </summary>
public static class ShellShortcutHelper
{
    private const string UninstallRegistrySubKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\OrganizerWork";

    public static string? GetRegisteredInstallDirectory()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallRegistrySubKey);
            var installLocation = key?.GetValue("InstallLocation") as string;
            if (!string.IsNullOrWhiteSpace(installLocation) && Directory.Exists(installLocation))
            {
                return installLocation;
            }
        }
        catch
        {
            // Fall back to default install directory if registry read fails.
        }

        return null;
    }

    public static string GetDesktopShortcutPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "OrganizerWork.lnk");

    public static string GetStartMenuFolderPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "OrganizerWork");

    public static void CreateShortcut(
        string shortcutPath,
        string targetPath,
        string workingDirectory,
        string description,
        string? arguments = null,
        string? iconLocation = null)
    {
        var dir = Path.GetDirectoryName(shortcutPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var linkType = Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"))
                       ?? throw new InvalidOperationException("ShellLink COM type unavailable.");
        var link = (IShellLinkW)(Activator.CreateInstance(linkType)
                                 ?? throw new InvalidOperationException("Cannot instantiate ShellLink."));
        try
        {
            link.SetPath(targetPath);
            link.SetWorkingDirectory(workingDirectory);
            link.SetDescription(description);
            if (!string.IsNullOrEmpty(arguments))
            {
                link.SetArguments(arguments);
            }

            if (!string.IsNullOrEmpty(iconLocation))
            {
                link.SetIconLocation(iconLocation, 0);
            }

            var file = (IPersistFile)link;
            file.Save(shortcutPath, false);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    public static void RegisterUninstallEntry(string installDir, string exePath, string uninstallerPath, long estimatedSizeKb)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallRegistrySubKey);
        key.SetValue("DisplayName", "OrganizerWork");
        key.SetValue("Publisher", "Terminal11");
        key.SetValue("DisplayVersion", "1.0.2");
        key.SetValue("InstallLocation", installDir);
        key.SetValue("DisplayIcon", exePath);
        key.SetValue("UninstallString", $"\"{uninstallerPath}\" --uninstall \"{installDir}\"");
        key.SetValue("QuietUninstallString", $"\"{uninstallerPath}\" --uninstall \"{installDir}\"");
        key.SetValue("EstimatedSize", (int)Math.Clamp(estimatedSizeKb, 1, int.MaxValue), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    public static void RemoveShortcutsAndRegistration()
    {
        var desktopShortcut = GetDesktopShortcutPath();
        if (File.Exists(desktopShortcut))
        {
            File.Delete(desktopShortcut);
        }

        var startMenuFolder = GetStartMenuFolderPath();
        if (Directory.Exists(startMenuFolder))
        {
            Directory.Delete(startMenuFolder, recursive: true);
        }

        Registry.CurrentUser.DeleteSubKeyTree(UninstallRegistrySubKey, throwOnMissingSubKey: false);
        NotifyShellIconsChanged();
    }

    public static void NotifyShellIconsChanged()
    {
        SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}
