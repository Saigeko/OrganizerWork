namespace OrganizerWork.Core.Services;

public interface IUiDispatcher
{
    void Enqueue(Action action);
}

public interface IDesktopLauncher
{
    bool OpenFolderInExplorer(string folderPath);
    bool OpenInVsCode(string folderPath);
    bool OpenTerminal(string folderPath);
    bool OpenWithDefaultApp(string filePath);
    bool OpenUrl(string url);
}
