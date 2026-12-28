using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Storage;

/// <summary>Один рабочий элемент (файл проекта) из истории.</summary>
public sealed class WorkspaceEntry
{
    /// <summary>Полный путь к файлу проекта.</summary>
    public string Path { get; set; } = "";

    /// <summary>Имя проекта на момент открытия (не имя файла).</summary>
    public string Name { get; set; } = "";

    public DateTimeOffset OpenedAt { get; set; } = DateTimeOffset.Now;

    /// <summary>Что показывать в меню «Недавние».</summary>
    [JsonIgnore]
    public string DisplayName =>
        string.IsNullOrWhiteSpace(Name) ? System.IO.Path.GetFileNameWithoutExtension(Path) : Name;
}

/// <summary>Состояние рабочего пространства: последний открытый файл и история.</summary>
public sealed class WorkspaceSettings
{
    /// <summary>Файл, который открывается при старте.</summary>
    public string? LastProjectPath { get; set; }

    /// <summary>История рабочих элементов, свежие сверху.</summary>
    public List<WorkspaceEntry> Recent { get; set; } = new();

    /// <summary>
    /// Код выбранного языка интерфейса (<c>en</c>, <c>ru</c>, …).
    /// </summary>
    /// <remarks>
    /// <c>null</c> — пользователь ещё не выбирал язык: тогда при старте берётся язык системы,
    /// если он есть в папке <c>Languages</c>, иначе английский. После первого явного выбора
    /// значение хранится здесь и больше не переопределяется.
    /// </remarks>
    public string? Language { get; set; }
}

/// <summary>
/// Хранилище состояния приложения: <c>%APPDATA%\TunnelConstructor\settings.json</c>
/// и каталог для проектов <c>...\projects</c>.
/// </summary>
public sealed class WorkspaceStore
{
    /// <summary>Сколько последних рабочих элементов держим в истории.</summary>
    public const int MaxRecent = 10;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Каталог с настройками по умолчанию: <c>%APPDATA%\TunnelConstructor</c>.
    /// Переменная окружения <c>DOUBLEHOP_WORKSPACE</c> переопределяет его (портативный запуск, тесты).
    /// </summary>
    public static string DefaultDirectory =>
        Environment.GetEnvironmentVariable("DOUBLEHOP_WORKSPACE") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TunnelConstructor");

    public WorkspaceStore(string? directory = null)
    {
        Directory = string.IsNullOrWhiteSpace(directory) ? DefaultDirectory : directory;
    }

    /// <summary>Каталог состояния приложения.</summary>
    public string Directory { get; }

    /// <summary>Файл с настройками и историей.</summary>
    public string SettingsPath => Path.Combine(Directory, "settings.json");

    /// <summary>Куда предлагать сохранять новые проекты.</summary>
    public string ProjectsDirectory => Path.Combine(Directory, "projects");

    /// <summary>Прочитанное состояние (кэш).</summary>
    public WorkspaceSettings Settings { get; private set; } = new();

    /// <summary>Читает состояние с диска; при ошибке возвращает пустое.</summary>
    public WorkspaceSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                Settings = JsonSerializer.Deserialize<WorkspaceSettings>(json, Options) ?? new WorkspaceSettings();
            }
            else
            {
                Settings = new WorkspaceSettings();
            }
        }
        catch (Exception)
        {
            // Битый файл настроек не должен мешать работать — начинаем с чистого состояния.
            Settings = new WorkspaceSettings();
        }

        Settings.Recent ??= new List<WorkspaceEntry>();
        return Settings;
    }

    /// <summary>
    /// Сохраняет состояние на диск (каталог создаётся при необходимости).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Неудача заворачивается в <see cref="WorkspaceStorageException"/> с путём файла:
    /// «отказано в доступе» само по себе не говорит, какой файл не пишется, а человек
    /// ищет поломку в файле проекта, хотя дело в настройках рядом с ним.
    /// </para>
    /// <para>
    /// Исходное исключение остаётся внутри: по нему видно, это запрет доступа, занятость
    /// файла другим процессом или нет места на диске, — и подсказка человеку разная.
    /// </para>
    /// </remarks>
    /// <exception cref="WorkspaceStorageException">Файл настроек не удалось записать.</exception>
    public void Save()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Settings, Options));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"{exception.GetType().Name}: {exception.Message}");
            Console.WriteLine($"HResult: 0x{exception.HResult:X8}");
            
            
            throw new WorkspaceStorageException(
                SettingsPath,
                Localizer.F("Error.Workspace.SaveFailed",
                    ("path", SettingsPath), ("message", exception.Message)),
                exception);
        }
    }

    /// <summary>
    /// Запоминает проект, но не бросает, если файл настроек не записался.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Нужна там, где запись истории — лишь сопутствующее действие после успешной работы
    /// с самим проектом: проект уже открыт или сохранён, и сообщать «не удалось загрузить
    /// проект» из-за недоступного <c>settings.json</c> — значит отправить человека чинить
    /// не тот файл.
    /// </para>
    /// <para>
    /// Возвращает текст причины с путём файла настроек — вызывающий сам решает, где его
    /// показать; пустая строка означает, что состояние записано.
    /// </para>
    /// </remarks>
    public string TryRemember(string projectPath, string? name = null)
    {
        try
        {
            Remember(projectPath, name);
            return "";
        }
        catch (WorkspaceStorageException exception)
        {
            return exception.Message;
        }
    }

    /// <summary>Запоминает рабочий элемент как последний и добавляет его в начало истории.</summary>
    public void Remember(string projectPath, string? name = null)
    {
        var fullPath = Path.GetFullPath(projectPath);

        Settings.Recent.RemoveAll(entry =>
            string.Equals(Path.GetFullPath(entry.Path), fullPath, StringComparison.OrdinalIgnoreCase));

        Settings.Recent.Insert(0, new WorkspaceEntry
        {
            Path = fullPath,
            Name = name ?? "",
            OpenedAt = DateTimeOffset.Now,
        });

        if (Settings.Recent.Count > MaxRecent)
            Settings.Recent.RemoveRange(MaxRecent, Settings.Recent.Count - MaxRecent);

        Settings.LastProjectPath = fullPath;
        Save();
    }

    /// <summary>Убирает запись из истории (например, файл удалён).</summary>
    public void Forget(string projectPath)
    {
        var fullPath = Path.GetFullPath(projectPath);
        Settings.Recent.RemoveAll(entry =>
            string.Equals(Path.GetFullPath(entry.Path), fullPath, StringComparison.OrdinalIgnoreCase));

        if (Settings.LastProjectPath is { } last &&
            string.Equals(Path.GetFullPath(last), fullPath, StringComparison.OrdinalIgnoreCase))
            Settings.LastProjectPath = null;

        Save();
    }

    /// <summary>Существующие файлы из истории — то, что есть смысл показывать в меню.</summary>
    public IEnumerable<WorkspaceEntry> ExistingRecent() => Settings.Recent.Where(entry => File.Exists(entry.Path));

    /// <summary>Путь последнего рабочего элемента, если файл ещё существует.</summary>
    public string? LastExistingProject =>
        Settings.LastProjectPath is { } last && File.Exists(last) ? last : null;

    /// <summary>Каталог для сохранения, гарантированно существующий.</summary>
    public string EnsureProjectsDirectory()
    {
        System.IO.Directory.CreateDirectory(ProjectsDirectory);
        return ProjectsDirectory;
    }
}
