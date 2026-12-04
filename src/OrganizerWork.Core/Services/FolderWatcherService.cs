namespace OrganizerWork.Core.Services;

/// <summary>
/// Watches a workspace root directory with debounced notifications and deterministic resource cleanup.
/// </summary>
public sealed class FolderWatcherService : IDisposable
{
    private readonly object _gate = new();
    private readonly TimeSpan _debounceDelay;

    private FileSystemWatcher? _watcher;
    private CancellationTokenSource? _debounceCts;
    private bool _disposed;

    public FolderWatcherService(TimeSpan? debounceDelay = null)
    {
        _debounceDelay = debounceDelay ?? TimeSpan.FromMilliseconds(450);
    }

    public event EventHandler? WorkspaceChanged;

    public string? WatchedPath { get; private set; }

    public void Watch(string? rootDirectory)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            StopWatchingInternal();

            if (string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory))
            {
                WatchedPath = null;
                return;
            }

            WatchedPath = rootDirectory;

            var watcher = new FileSystemWatcher(rootDirectory)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName,
                InternalBufferSize = 32768
            };

            watcher.Created += OnFileSystemEvent;
            watcher.Deleted += OnFileSystemEvent;
            watcher.Renamed += OnRenamedEvent;
            watcher.Error += OnWatcherError;
            watcher.EnableRaisingEvents = true;

            _watcher = watcher;
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            StopWatchingInternal();
            WatchedPath = null;
        }
    }

    private void OnFileSystemEvent(object sender, FileSystemEventArgs e)
    {
        if (ShouldIgnorePath(e.FullPath))
        {
            return;
        }

        ScheduleDebouncedNotification();
    }

    private void OnRenamedEvent(object sender, RenamedEventArgs e)
    {
        if (ShouldIgnorePath(e.FullPath) && ShouldIgnorePath(e.OldFullPath))
        {
            return;
        }

        ScheduleDebouncedNotification();
    }

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        // Even if the watcher buffer overflowed on a massive file copy, trigger one debounced resync.
        ScheduleDebouncedNotification();
    }

    private void ScheduleDebouncedNotification()
    {
        CancellationToken token;
        lock (_gate)
        {
            if (_disposed || _watcher is null)
            {
                return;
            }

            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = new CancellationTokenSource();
            token = _debounceCts.Token;
        }

        _ = NotifyAfterDelayAsync(token);
    }

    private async Task NotifyAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(_debounceDelay, token).ConfigureAwait(false);
            if (!token.IsCancellationRequested && !_disposed)
            {
                WorkspaceChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when superseded by newer FS events or disposed.
        }
    }

    private static bool ShouldIgnorePath(string? fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            return true;
        }

        return fullPath.Contains($"{Path.DirectorySeparatorChar}.organizer", StringComparison.OrdinalIgnoreCase)
               || fullPath.Contains($"{Path.DirectorySeparatorChar}.git", StringComparison.OrdinalIgnoreCase)
               || fullPath.Contains($"{Path.DirectorySeparatorChar}node_modules", StringComparison.OrdinalIgnoreCase)
               || fullPath.Contains($"{Path.DirectorySeparatorChar}Library{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
               || fullPath.Contains($"{Path.DirectorySeparatorChar}.godot", StringComparison.OrdinalIgnoreCase)
               || fullPath.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
    }

    private void StopWatchingInternal()
    {
        _debounceCts?.Cancel();
        _debounceCts?.Dispose();
        _debounceCts = null;

        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Created -= OnFileSystemEvent;
            _watcher.Deleted -= OnFileSystemEvent;
            _watcher.Renamed -= OnRenamedEvent;
            _watcher.Error -= OnWatcherError;
            _watcher.Dispose();
            _watcher = null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            StopWatchingInternal();
            WatchedPath = null;
            WorkspaceChanged = null;
        }
    }
}
