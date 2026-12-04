using System.IO;
using System.Windows;

namespace OrganizerWork.Setup;

public partial class App : System.Windows.Application
{
    private void OnStartup(object sender, StartupEventArgs e)
    {
        var isUninstall = false;
        string? uninstallTarget = null;

        for (var i = 0; i < e.Args.Length; i++)
        {
            if (string.Equals(e.Args[i], "--uninstall", StringComparison.OrdinalIgnoreCase))
            {
                isUninstall = true;
                if (i + 1 < e.Args.Length)
                {
                    uninstallTarget = e.Args[i + 1];
                }
            }
        }

        // Also detect when the user double-clicks Uninstall.exe directly without CLI args.
        var exeName = Path.GetFileNameWithoutExtension(Environment.ProcessPath);
        if (!isUninstall && !string.IsNullOrEmpty(exeName)
            && exeName.Contains("uninstall", StringComparison.OrdinalIgnoreCase))
        {
            isUninstall = true;
            uninstallTarget ??= Path.GetDirectoryName(Environment.ProcessPath);
        }

        var window = new MainWindow(isUninstall, uninstallTarget);
        window.Show();
    }
}
