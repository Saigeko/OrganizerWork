using OrganizerWork.Core.Models;

namespace OrganizerWork.Core.Services;

/// <summary>
/// Detects project category and tech tags from dropped files or folders using bounded traversal.
/// </summary>
public sealed class ProjectDetectorService
{
    private const int MaxEntriesToInspect = 120;

    public ProjectDetectionResult DetectFromPaths(IReadOnlyList<string> droppedPaths)
    {
        if (droppedPaths.Count == 0)
        {
            return new ProjectDetectionResult(
                ProjectCategory.IdeaOrPrototype,
                "NewProject",
                [],
                "Пустой выбор");
        }

        var firstPath = droppedPaths[0];
        var suggestedName = Directory.Exists(firstPath)
            ? Path.GetFileName(firstPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            : Path.GetFileNameWithoutExtension(firstPath);

        if (string.IsNullOrWhiteSpace(suggestedName))
        {
            suggestedName = "ImportedProject";
        }

        var fileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dirNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var inspected = 0;
        foreach (var path in droppedPaths)
        {
            if (inspected >= MaxEntriesToInspect)
            {
                break;
            }

            if (File.Exists(path))
            {
                var name = Path.GetFileName(path);
                fileNames.Add(name);
                extensions.Add(Path.GetExtension(name));
                inspected++;
            }
            else if (Directory.Exists(path))
            {
                InspectDirectoryBounded(path, depth: 0, maxDepth: 2, fileNames, dirNames, extensions, ref inspected);
            }
        }

        return EvaluateSignals(suggestedName, fileNames, dirNames, extensions);
    }

    private static void InspectDirectoryBounded(
        string directory,
        int depth,
        int maxDepth,
        HashSet<string> fileNames,
        HashSet<string> dirNames,
        HashSet<string> extensions,
        ref int inspected)
    {
        if (depth > maxDepth || inspected >= MaxEntriesToInspect)
        {
            return;
        }

        IEnumerable<string> entries;
        try
        {
            entries = Directory.EnumerateFileSystemEntries(directory);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return;
        }

        foreach (var entry in entries)
        {
            if (inspected >= MaxEntriesToInspect)
            {
                break;
            }

            var name = Path.GetFileName(entry);
            inspected++;

            if (Directory.Exists(entry))
            {
                dirNames.Add(name);
                if (!IsHeavyIgnoredDirectory(name) && depth < maxDepth)
                {
                    InspectDirectoryBounded(entry, depth + 1, maxDepth, fileNames, dirNames, extensions, ref inspected);
                }
            }
            else
            {
                fileNames.Add(name);
                extensions.Add(Path.GetExtension(name));
            }
        }
    }

    private static bool IsHeavyIgnoredDirectory(string name) =>
        name.Equals(".git", StringComparison.OrdinalIgnoreCase)
        || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Library", StringComparison.OrdinalIgnoreCase)
        || name.Equals(".godot", StringComparison.OrdinalIgnoreCase)
        || name.Equals("bin", StringComparison.OrdinalIgnoreCase)
        || name.Equals("obj", StringComparison.OrdinalIgnoreCase);

    private static ProjectDetectionResult EvaluateSignals(
        string suggestedName,
        HashSet<string> fileNames,
        HashSet<string> dirNames,
        HashSet<string> extensions)
    {
        var tags = new List<string>();

        // 1. Godot Engine
        if (fileNames.Contains("project.godot") || extensions.Contains(".tscn") || extensions.Contains(".gd"))
        {
            tags.Add("Godot");
            if (extensions.Contains(".cs")) tags.Add("C#");
            if (extensions.Contains(".gd")) tags.Add("GDScript");
            return new ProjectDetectionResult(ProjectCategory.GodotGame, suggestedName, tags, "Обнаружены файлы Godot (project.godot / .tscn / .gd)");
        }

        // 2. Unity
        if ((dirNames.Contains("Assets") && dirNames.Contains("ProjectSettings"))
            || extensions.Contains(".unity")
            || extensions.Contains(".unitypackage"))
        {
            tags.Add("Unity");
            tags.Add("C#");
            return new ProjectDetectionResult(ProjectCategory.UnityGame, suggestedName, tags, "Обнаружена структура Unity (Assets / ProjectSettings)");
        }

        // 3. Minecraft Server
        if (fileNames.Contains("eula.txt")
            || fileNames.Contains("server.properties")
            || fileNames.Contains("spigot.yml")
            || fileNames.Contains("bukkit.yml")
            || fileNames.Contains("paper.yml")
            || fileNames.Any(static f => f.Contains("paper", StringComparison.OrdinalIgnoreCase) && f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            || fileNames.Any(static f => f.Contains("purpur", StringComparison.OrdinalIgnoreCase) && f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            || fileNames.Any(static f => f.Contains("fabric-server", StringComparison.OrdinalIgnoreCase) && f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            || (dirNames.Contains("plugins") && dirNames.Contains("world")))
        {
            tags.Add("Minecraft");
            if (fileNames.Any(static f => f.Contains("paper", StringComparison.OrdinalIgnoreCase))) tags.Add("Paper");
            if (dirNames.Contains("mods")) tags.Add("Mods");
            if (dirNames.Contains("plugins")) tags.Add("Plugins");
            return new ProjectDetectionResult(ProjectCategory.MinecraftServer, suggestedName, tags, "Обнаружены серверные файлы Minecraft");
        }

        // 4. Web / Backend
        if (fileNames.Contains("package.json")
            || fileNames.Contains("next.config.js")
            || fileNames.Contains("next.config.mjs")
            || fileNames.Contains("vite.config.ts")
            || fileNames.Contains("docker-compose.yml")
            || fileNames.Contains("Dockerfile")
            || extensions.Contains(".html")
            || extensions.Contains(".tsx"))
        {
            if (fileNames.Contains("package.json")) tags.Add("Node.js");
            if (extensions.Contains(".ts") || extensions.Contains(".tsx")) tags.Add("TypeScript");
            if (fileNames.Contains("Dockerfile") || fileNames.Contains("docker-compose.yml")) tags.Add("Docker");
            return new ProjectDetectionResult(ProjectCategory.WebOrBackend, suggestedName, tags, "Обнаружены веб/бэкенд конфиги (package.json / Docker)");
        }

        // 5. Desktop / Console App
        if (extensions.Contains(".sln")
            || extensions.Contains(".slnx")
            || extensions.Contains(".csproj")
            || fileNames.Contains("Cargo.toml")
            || fileNames.Contains("pyproject.toml")
            || fileNames.Contains("requirements.txt")
            || fileNames.Contains("CMakeLists.txt")
            || fileNames.Contains("go.mod")
            || extensions.Contains(".py")
            || extensions.Contains(".cs"))
        {
            if (extensions.Contains(".csproj") || extensions.Contains(".cs")) tags.Add("C#/.NET");
            if (fileNames.Contains("Cargo.toml")) tags.Add("Rust");
            if (fileNames.Contains("pyproject.toml") || extensions.Contains(".py")) tags.Add("Python");
            if (fileNames.Contains("go.mod")) tags.Add("Go");
            return new ProjectDetectionResult(ProjectCategory.DesktopOrConsoleApp, suggestedName, tags, "Обнаружен код или конфиг сборки приложения");
        }

        return new ProjectDetectionResult(ProjectCategory.IdeaOrPrototype, suggestedName, tags, "Тип не определён автоматически — выбрана категория по умолчанию");
    }
}
