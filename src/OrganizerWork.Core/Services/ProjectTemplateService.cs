using System.Text;
using OrganizerWork.Core.Models;

namespace OrganizerWork.Core.Services;

/// <summary>
/// Defines category metadata, default subfolder templates, and safe project folder scaffolding.
/// </summary>
public sealed class ProjectTemplateService
{
    private static readonly IReadOnlyList<CategoryMetadata> Categories =
    [
        new(
            ProjectCategory.MinecraftServer,
            "Minecraft сервер",
            "Minecraft-Servers",
            "Серверные сборки: Paper, Fabric, Forge, плагины, моды, конфиги и бэкапы",
            "\uE753",
            "#3FB950",
            ["plugins", "mods", "config", "world", "backups", "scripts"]),
        new(
            ProjectCategory.GodotGame,
            "Игра на Godot",
            "Godot-Games",
            "Игры и прототипы на Godot Engine: сцены, скрипты, ассеты и билды",
            "\uE7FC",
            "#478CBF",
            ["src", "scenes", "scripts", "assets", "assets/textures", "assets/audio", "builds", "docs"]),
        new(
            ProjectCategory.UnityGame,
            "Игра на Unity",
            "Unity-Games",
            "Проекты Unity: концепты, исходные ассеты, дизайн-доки и сборки",
            "\uF158",
            "#A371F7",
            ["Assets", "DesignDocs", "RawAssets", "Builds", "Notes"]),
        new(
            ProjectCategory.DesktopOrConsoleApp,
            "Приложение / Утилита",
            "Apps-Tools",
            "Десктоп, CLI, библиотеки и инструменты (C#, Python, Rust, C++)",
            "\uE756",
            "#2F81F7",
            ["src", "tests", "docs", "assets", "scripts"]),
        new(
            ProjectCategory.WebOrBackend,
            "Веб / Бэкенд / API",
            "Web-Backend",
            "Сайты, микросервисы, боты, Docker и базы данных",
            "\uE774",
            "#39C5CF",
            ["src", "api", "infra", "docs", "scripts"]),
        new(
            ProjectCategory.IdeaOrPrototype,
            "Идея / Прототип",
            "Ideas-Prototypes",
            "Запланированные проекты, скетчи, референсы и быстрые прототипы",
            "\uEA80",
            "#D29922",
            ["notes", "references", "prototype", "assets"]),
        new(
            ProjectCategory.Custom,
            "Другое",
            "Other-Projects",
            "Универсальная структура для любого нестандартного проекта",
            "\uE8B7",
            "#8B949E",
            ["files", "docs", "notes"])
    ];

    private static readonly Dictionary<ProjectCategory, CategoryMetadata> BuiltInLookup =
        Categories.ToDictionary(static c => c.Category);

    private readonly object _customGate = new();
    private List<CategoryMetadata> _customCategories = [];
    private Dictionary<string, CategoryMetadata> _customLookup = new(StringComparer.OrdinalIgnoreCase);

    public void SetCustomCategories(IEnumerable<CustomCategoryDefinition>? definitions)
    {
        var list = new List<CategoryMetadata>();
        var lookup = new Dictionary<string, CategoryMetadata>(StringComparer.OrdinalIgnoreCase);

        if (definitions is not null)
        {
            foreach (var def in definitions)
            {
                if (string.IsNullOrWhiteSpace(def.Id) || string.IsNullOrWhiteSpace(def.DisplayName))
                {
                    continue;
                }

                var folder = string.IsNullOrWhiteSpace(def.FolderName)
                    ? PathSanitizer.SanitizeFolderName(def.DisplayName, "CustomCategory")
                    : PathSanitizer.SanitizeFolderName(def.FolderName, "CustomCategory");

                var meta = new CategoryMetadata(
                    ProjectCategory.Custom,
                    def.DisplayName.Trim(),
                    folder,
                    string.IsNullOrWhiteSpace(def.ShortDescription) ? "Пользовательская категория" : def.ShortDescription.Trim(),
                    string.IsNullOrWhiteSpace(def.Glyph) ? "\uE8B7" : def.Glyph,
                    string.IsNullOrWhiteSpace(def.AccentHex) ? "#38BDF8" : def.AccentHex,
                    def.DefaultSubfolders?.Where(static s => !string.IsNullOrWhiteSpace(s)).ToArray() ?? [],
                    def.Id);

                if (lookup.TryAdd(def.Id, meta))
                {
                    list.Add(meta);
                }
            }
        }

        lock (_customGate)
        {
            _customCategories = list;
            _customLookup = lookup;
        }
    }

    public IReadOnlyList<CategoryMetadata> GetAllCategories()
    {
        lock (_customGate)
        {
            if (_customCategories.Count == 0)
            {
                return Categories;
            }

            var combined = new List<CategoryMetadata>(Categories.Count + _customCategories.Count);
            combined.AddRange(Categories);
            combined.AddRange(_customCategories);
            return combined;
        }
    }

    public IReadOnlyList<CategoryMetadata> GetCustomCategories()
    {
        lock (_customGate)
        {
            return _customCategories.ToList();
        }
    }

    public CategoryMetadata GetMetadata(ProjectCategory category, string? customCategoryId = null)
    {
        if (!string.IsNullOrWhiteSpace(customCategoryId))
        {
            lock (_customGate)
            {
                if (_customLookup.TryGetValue(customCategoryId, out var customMeta))
                {
                    return customMeta;
                }
            }
        }

        return BuiltInLookup.TryGetValue(category, out var metadata) ? metadata : BuiltInLookup[ProjectCategory.Custom];
    }

    public CategoryMetadata? GetMetadataByKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        if (key.StartsWith("custom:", StringComparison.OrdinalIgnoreCase))
        {
            var id = key["custom:".Length..];
            lock (_customGate)
            {
                return _customLookup.TryGetValue(id, out var customMeta) ? customMeta : null;
            }
        }

        if (key.StartsWith("builtin:", StringComparison.OrdinalIgnoreCase)
            && Enum.TryParse<ProjectCategory>(key["builtin:".Length..], out var builtIn))
        {
            return GetMetadata(builtIn);
        }

        return null;
    }

    public string BuildRelativeProjectPath(
        string projectName,
        ProjectCategory category,
        bool useCategorySubfolders,
        string? customCategoryId = null)
    {
        var safeProjectName = PathSanitizer.SanitizeFolderName(projectName);
        if (!useCategorySubfolders)
        {
            return safeProjectName;
        }

        var categoryFolder = GetMetadata(category, customCategoryId).FolderName;
        return Path.Combine(categoryFolder, safeProjectName);
    }

    /// <summary>
    /// Creates the project root folder, starter subfolders, and optional README / .gitignore
    /// without overwriting any existing user files.
    /// </summary>
    public async Task<string> ScaffoldProjectDirectoryAsync(
        string workspaceRoot,
        string projectName,
        ProjectCategory category,
        bool useCategorySubfolders,
        string? description,
        IEnumerable<string>? customSubfolders,
        bool createReadme,
        bool createGitIgnore,
        bool createDefaultSubfolders = true,
        string? customCategoryId = null,
        CancellationToken cancellationToken = default)
    {
        var relativePath = BuildRelativeProjectPath(projectName, category, useCategorySubfolders, customCategoryId);
        var desiredPath = PathSanitizer.CombineUnderRoot(workspaceRoot, relativePath);
        var finalPath = PathSanitizer.EnsureUniqueDirectoryPath(desiredPath);

        Directory.CreateDirectory(finalPath);

        if (createDefaultSubfolders)
        {
            var metadata = GetMetadata(category, customCategoryId);
            foreach (var subfolder in metadata.DefaultSubfolders)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var subPath = PathSanitizer.CombineUnderRoot(finalPath, subfolder);
                Directory.CreateDirectory(subPath);
            }
        }

        if (customSubfolders is not null)
        {
            foreach (var rawSub in customSubfolders)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(rawSub))
                {
                    continue;
                }

                var segments = rawSub.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(static s => PathSanitizer.SanitizeFolderName(s, "subfolder"))
                    .ToArray();

                if (segments.Length == 0)
                {
                    continue;
                }

                var subPath = PathSanitizer.CombineUnderRoot(finalPath, Path.Combine(segments));
                Directory.CreateDirectory(subPath);
            }
        }

        if (createReadme)
        {
            var readmePath = Path.Combine(finalPath, "README.md");
            if (!File.Exists(readmePath))
            {
                var content = BuildReadmeContent(projectName, category, customCategoryId, description);
                await WriteTextIfNotExistsAsync(readmePath, content, cancellationToken).ConfigureAwait(false);
            }
        }

        if (createGitIgnore)
        {
            var gitIgnorePath = Path.Combine(finalPath, ".gitignore");
            if (!File.Exists(gitIgnorePath))
            {
                var content = BuildGitIgnoreContent(category);
                await WriteTextIfNotExistsAsync(gitIgnorePath, content, cancellationToken).ConfigureAwait(false);
            }
        }

        return Path.GetRelativePath(workspaceRoot, finalPath);
    }

    public static async Task EnsureSubfoldersExistAsync(
        string projectFullPath,
        IEnumerable<string> subfolders,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(projectFullPath);

        foreach (var rawSub in subfolders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(rawSub))
            {
                continue;
            }

            var segments = rawSub.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(static s => PathSanitizer.SanitizeFolderName(s, "subfolder"))
                .ToArray();

            if (segments.Length > 0)
            {
                var target = PathSanitizer.CombineUnderRoot(projectFullPath, Path.Combine(segments));
                Directory.CreateDirectory(target);
            }
        }

        await Task.CompletedTask;
    }

    private string BuildReadmeContent(string projectName, ProjectCategory category, string? customCategoryId, string? description)
    {
        var metadata = GetMetadata(category, customCategoryId);
        var sb = new StringBuilder();
        sb.Append("# ").AppendLine(projectName.Trim());
        sb.AppendLine();
        sb.Append("**Категория:** ").AppendLine(metadata.DisplayName);
        sb.Append("**Создан:** ").AppendLine(DateTime.Now.ToString("yyyy-MM-dd"));
        sb.AppendLine();

        if (!string.IsNullOrWhiteSpace(description))
        {
            sb.AppendLine("## Описание");
            sb.AppendLine(description.Trim());
            sb.AppendLine();
        }

        sb.AppendLine("## Заметки и план");
        sb.AppendLine("- [ ] Начальная настройка проекта");
        sb.AppendLine("- [ ] Добавить основные файлы / ресурсы");

        return sb.ToString();
    }

    private static string BuildGitIgnoreContent(ProjectCategory category) => category switch
    {
        ProjectCategory.GodotGame => """
            # Godot 4+ specific ignores
            .godot/
            *.tmp
            builds/
            export_presets.cfg
            """,
        ProjectCategory.UnityGame => """
            /[Ll]ibrary/
            /[Tt]emp/
            /[Oo]bj/
            /[Bb]uild/
            /[Bb]uilds/
            /[Ll]ogs/
            /[Uu]serSettings/
            *.csproj
            *.sln
            """,
        ProjectCategory.MinecraftServer => """
            world*/
            logs/
            crash-reports/
            cache/
            *.jar
            """,
        ProjectCategory.DesktopOrConsoleApp => """
            bin/
            obj/
            .vs/
            .vscode/
            __pycache__/
            target/
            *.user
            """,
        ProjectCategory.WebOrBackend => """
            node_modules/
            dist/
            build/
            .env
            .env.local
            coverage/
            """,
        _ => """
            .DS_Store
            Thumbs.db
            *.tmp
            """
    };

    private static async Task WriteTextIfNotExistsAsync(string path, string content, CancellationToken ct)
    {
        try
        {
            await using var stream = new FileStream(
                path,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                useAsync: true);
            await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await writer.WriteAsync(content.AsMemory(), ct).ConfigureAwait(false);
        }
        catch (IOException) when (File.Exists(path))
        {
            // Existing file wins; do not overwrite user data.
        }
    }
}
