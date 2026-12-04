using System.Diagnostics;
using System.IO;
using System.Windows;
using OrganizerWork.Setup.Services;
using Forms = System.Windows.Forms;

namespace OrganizerWork.Setup;

public partial class MainWindow : Window
{
    private readonly bool _isUninstallMode;
    private readonly string _uninstallDirectory;
    private CancellationTokenSource? _installCts;
    private bool _isBusy;
    private bool _isCompleted;
    private string? _installedExePath;

    public MainWindow(bool isUninstallMode, string? uninstallTarget)
    {
        InitializeComponent();

        _isUninstallMode = isUninstallMode;
        _uninstallDirectory = !string.IsNullOrWhiteSpace(uninstallTarget)
            ? uninstallTarget
            : Path.GetDirectoryName(Environment.ProcessPath) ?? InstallEngine.GetDefaultInstallDirectory();

        InstallPathBox.Text = ShellShortcutHelper.GetRegisteredInstallDirectory()
                              ?? InstallEngine.GetDefaultInstallDirectory();

        if (_isUninstallMode)
        {
            Title = "Удаление OrganizerWork — by Terminal11";
            SubtitleText.Text = "Удаление приложения с компьютера";
            InstallPanel.Visibility = Visibility.Collapsed;
            UninstallPanel.Visibility = Visibility.Visible;
            UninstallPathText.Text = $"Папка программы: {_uninstallDirectory}";
            PrimaryActionButton.Content = "Удалить";
            PrimaryActionButton.Background = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(248, 81, 73));
            PrimaryActionButton.Foreground = System.Windows.Media.Brushes.White;
        }
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "Выберите папку для установки OrganizerWork",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(InstallPathBox.Text) ? InstallPathBox.Text : InstallEngine.GetDefaultInstallDirectory()
        };

        if (dialog.ShowDialog() == Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            var selected = dialog.SelectedPath;
            if (!Path.GetFileName(selected.TrimEnd('\\')).Equals("OrganizerWork", StringComparison.OrdinalIgnoreCase))
            {
                selected = Path.Combine(selected, "OrganizerWork");
            }

            InstallPathBox.Text = selected;
        }
    }

    private async void OnPrimaryActionClick(object sender, RoutedEventArgs e)
    {
        if (_isCompleted)
        {
            Close();
            return;
        }

        if (_isBusy)
        {
            return;
        }

        if (_isUninstallMode)
        {
            RunUninstall();
            return;
        }

        await RunInstallAsync();
    }

    private async Task RunInstallAsync()
    {
        var targetDir = InstallPathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            System.Windows.MessageBox.Show("Укажите папку для установки.", "OrganizerWork", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _isBusy = true;
        SetControlsEnabled(false);

        _installCts?.Dispose();
        _installCts = new CancellationTokenSource();

        var options = new InstallOptions(
            targetDir,
            DesktopShortcutCheck.IsChecked == true,
            StartMenuCheck.IsChecked == true,
            RegisterAppsCheck.IsChecked == true);

        var progress = new Progress<InstallProgress>(p =>
        {
            InstallProgressBar.Value = p.Percent;
            StatusText.Text = $"Распаковка ({p.ProcessedFiles}/{p.TotalFiles}): {p.CurrentFile}";
        });

        try
        {
            _installedExePath = await Task.Run(
                () => InstallEngine.InstallAsync(options, progress, _installCts.Token));

            InstallProgressBar.Value = 100;
            StatusText.Text = "Установка успешно завершена!";
            _isCompleted = true;
            PrimaryActionButton.Content = "Готово";
            PrimaryActionButton.IsEnabled = true;
            CancelButton.Visibility = Visibility.Collapsed;

            if (LaunchAfterCheck.IsChecked == true && File.Exists(_installedExePath))
            {
                using var launched = Process.Start(new ProcessStartInfo
                {
                    FileName = _installedExePath,
                    WorkingDirectory = Path.GetDirectoryName(_installedExePath),
                    UseShellExecute = true
                });
                Close();
            }
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Установка отменена.";
            SetControlsEnabled(true);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Ошибка: {ex.Message}";
            System.Windows.MessageBox.Show($"Ошибка при установке:\n{ex.Message}", "OrganizerWork", MessageBoxButton.OK, MessageBoxImage.Error);
            SetControlsEnabled(true);
        }
        finally
        {
            _isBusy = false;
        }
    }

    private void RunUninstall()
    {
        try
        {
            InstallEngine.Uninstall(_uninstallDirectory);
            System.Windows.MessageBox.Show(
                "OrganizerWork удалён. Папки с вашими проектами сохранены.",
                "OrganizerWork",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Close();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Ошибка при удалении:\n{ex.Message}", "OrganizerWork", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            _installCts?.Cancel();
            return;
        }

        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _installCts?.Cancel();
        _installCts?.Dispose();
        _installCts = null;
        base.OnClosed(e);
    }

    private void SetControlsEnabled(bool enabled)
    {
        InstallPathBox.IsEnabled = enabled;
        BrowseButton.IsEnabled = enabled;
        DesktopShortcutCheck.IsEnabled = enabled;
        StartMenuCheck.IsEnabled = enabled;
        RegisterAppsCheck.IsEnabled = enabled;
        LaunchAfterCheck.IsEnabled = enabled;
        PrimaryActionButton.IsEnabled = enabled;
    }
}
