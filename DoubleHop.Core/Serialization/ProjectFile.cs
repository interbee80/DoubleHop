using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using DoubleHop.Core.Models;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Serialization;

/// <summary>Файл проекта: чтение и запись JSON текущей схемы.</summary>
/// <remarks>
/// <see cref="ProjectViewModel.AllNodes"/> помечен <c>[JsonIgnore]</c>, поэтому после чтения его
/// нужно наполнить заново из <see cref="ProjectViewModel.Vps"/> / <see cref="ProjectViewModel.Tunnels"/> /
/// <see cref="ProjectViewModel.Services"/>; иначе список в UI окажется пустым.
/// </remarks>
public static class ProjectFile
{
    /// <summary>Текущая версия схемы файла (та же, что <see cref="ProjectViewModel.SchemaVersion"/>).</summary>
    public const int SchemaVersion = 3;

    /// <summary>Расширение файлов проекта.</summary>
    public const string Extension = ".json";

    /// <summary>Опции (де)сериализации: полиморфные сервисы, перечисления строками и позиция узла.</summary>
    public static JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new ServiceJsonConverter(), new JsonStringEnumConverter(), new PointFJsonConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Записывает проект в файл (каталог создаётся при необходимости).</summary>
    public static void Save(ProjectViewModel projectViewModel, string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllText(path, ToJson(projectViewModel));
    }

    /// <summary>Проект в виде JSON текущей схемы.</summary>
    public static string ToJson(ProjectViewModel projectViewModel) =>
        JsonSerializer.Serialize(projectViewModel, Options);

    /// <summary>Читает проект из файла и восстанавливает список узлов.</summary>
    public static ProjectViewModel Load(string path) => FromJson(File.ReadAllText(path));

    /// <summary>Разбирает проект из JSON и восстанавливает список узлов и ссылки между ними.</summary>
    public static ProjectViewModel FromJson(string json)
    {
        var project = JsonSerializer.Deserialize<ProjectViewModel>(json, Options)
                      ?? throw new JsonException(Localizer.T("Error.Json.ProjectEmpty"));

        RestoreNodes(project);

        // Ссылки (туннель → VPS, сервис → туннель) в файле хранятся идентификаторами:
        // узлы для них уже собраны в Vps/Tunnels/Services, осталось подставить сами объекты.
        project.ResolveLinks();

        return project;
    }

    /// <summary>Наполняет <see cref="ProjectViewModel.AllNodes"/> из типизированных списков.</summary>
    /// <remarks>
    /// Списки копируются заранее: каждое добавление в <see cref="ProjectViewModel.AllNodes"/> вызывает
    /// <see cref="ProjectViewModel.RebuildCollections"/>, который перезаписывает <c>Vps</c>/<c>Tunnels</c>/
    /// <c>Services</c> содержимым <c>AllNodes</c> — то есть обнулил бы ещё не перенесённые массивы.
    /// </remarks>
    private static void RestoreNodes(ProjectViewModel projectViewModel)
    {
        var vps = projectViewModel.Vps.ToArray();
        var tunnels = projectViewModel.Tunnels.ToArray();
        var services = projectViewModel.Services.ToArray();

        projectViewModel.AllNodes.Clear();

        foreach (var item in vps)
            projectViewModel.AllNodes.Add(item);

        foreach (var item in tunnels)
            projectViewModel.AllNodes.Add(item);

        foreach (var item in services)
            if (item is AbstractProtocolViewModels node)
                projectViewModel.AllNodes.Add(node);

        projectViewModel.RebuildCollections();
    }
}
