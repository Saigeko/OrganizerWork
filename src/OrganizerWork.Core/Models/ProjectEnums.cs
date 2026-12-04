namespace OrganizerWork.Core.Models;

public enum ProjectCategory
{
    MinecraftServer = 0,
    GodotGame = 1,
    UnityGame = 2,
    DesktopOrConsoleApp = 3,
    WebOrBackend = 4,
    IdeaOrPrototype = 5,
    Custom = 6
}

public enum ProjectStatus
{
    Planned = 0,
    InProgress = 1,
    OnHold = 2,
    Completed = 3,
    Archived = 4
}

public enum ProjectPriority
{
    Low = 0,
    Medium = 1,
    High = 2,
    Critical = 3
}

public enum DropTransferMode
{
    Copy = 0,
    Move = 1
}
