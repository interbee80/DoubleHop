using System;
using System.IO;
using System.Text.Json;
using DoubleHop.Core.Localization;
using DoubleHop.Core.Models;
using DoubleHop.Core.Serialization;

namespace DoubleHop.Core.Storage;

/// <summary>
/// Результат импорта файла проекта: чем закончилось и что теперь открыто.
/// </summary>
/// <param name="Project">Прочитанный проект; <c>null</c> — файл не принят.</param>
/// <param name="Path">Куда проект скопирован в рабочем каталоге; <c>null</c> — не копировали.</param>
/// <param name="Problem">Почему файл не принят; пусто при успехе.</param>
public sealed record ProjectImportResult(ProjectViewModel? Project, string? Path, string Problem)
{
    /// <summary>Импорт удался: проект прочитан и лежит в рабочем каталоге.</summary>
    public bool Success => Project is not null;

    /// <summary>Успешный результат.</summary>
    public static ProjectImportResult Ok(ProjectViewModel project, string path) =>
        new(project, path, "");

    /// <summary>Отказ с причиной, которую видит пользователь.</summary>
    public static ProjectImportResult Fail(string problem) => new(null, null, problem);
}

/// <summary>
/// Приём проекта, пришедшего извне файловой системы: диалог выбора файла, «Поделиться», почта.
/// </summary>
/// <remarks>
/// <para>
/// На телефоне нет «папки проектов», которую наполняет настольное приложение: файл приходит
/// откуда угодно и лежит где угодно — в загрузках, в кэше мессенджера, на SD-карте. Поэтому
/// импорт — это чтение чужого файла и копирование его в рабочий каталог приложения, после чего
/// проект живёт по обычным правилам <see cref="WorkspaceStore"/>.
/// </para>
/// <para>
/// Разбор и проверка содержимого живут здесь, а не в слое представления: <see cref="ProjectFile"/>
/// одинаков на всех платформах, и мобильному экрану остаётся только взять содержимое у диалога
/// и показать результат. Благодаря этому импорт проверяется тестами без MAUI и без устройства.
/// </para>
/// <para>
/// Копия, а не ссылка на исходный файл: содержимое «Загрузок» пользователь вправе удалить
/// в любой момент, а проект должен остаться. Имя файла сохраняется, если оно свободно, —
/// иначе проект получает имя с числом, а одноимённый прошлый файл не затирается.
/// </para>
/// </remarks>
public static class ProjectImport
{
    /// <summary>
    /// Проверяет текст проекта, не трогая диск.
    /// </summary>
    /// <remarks>
    /// Отдельно от <see cref="Import"/>: платформа может отдать уже прочитанное содержимое
    /// (общий доступ, буфер обмена), и тогда копировать файл незачем. Ошибка разбора —
    /// это отказ с текстом, а не исключение: чужой файл не должен ронять экран.
    /// </remarks>
    /// <param name="json">Содержимое файла проекта.</param>
    /// <param name="project">Прочитанный проект при успехе; иначе <c>null</c>.</param>
    /// <param name="problem">Причина отказа при неудаче; иначе пусто.</param>
    public static bool TryParse(string? json, out ProjectViewModel? project, out string problem)
    {
        project = null;
        problem = "";

        if (string.IsNullOrWhiteSpace(json))
        {
            problem = Localizer.T("Mobile.Import.Empty");
            return false;
        }

        // Форма проверяется до разбора модели: сериализатор принимает любой объект
        // и молча отдаёт из него пустой проект — «{}» неотличим от настоящего проекта,
        // в котором ещё нет узлов. Пользователь же должен узнать, что выбрал не тот файл.
        if (!LooksLikeProject(json))
        {
            problem = Localizer.T("Mobile.Import.NotAProject");
            return false;
        }

        try
        {
            project = ProjectFile.FromJson(json);
            return true;
        }
        catch (Exception)
        {
            // Битый или чужой файл: не разбираем причину глубже, пользователю важно
            // «это не файл проекта», а не стектрейс парсера.
            problem = Localizer.T("Mobile.Import.NotAProject");
            project = null;
            return false;
        }
    }

    /// <summary>
    /// Похож ли текст на файл проекта, а не на произвольный JSON.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Признаки — обязательные поля схемы: <c>SchemaVersion</c> и хотя бы один из списков
    /// <c>Vps</c> / <c>Tunnels</c> / <c>Services</c>. Всё, что пишет сама программа, их
    /// содержит — включая пустой проект. Настоящий <c>{}</c> или чужой объект их не имеет,
    /// и принимать его за проект значит показать пустой экран вместо понятной ошибки.
    /// </para>
    /// <para>
    /// <b>Разбор снисходительнее, чем кажется.</b> Файл приходит извне — из мессенджера, из
    /// облака, из чужого git, — и его могли поправить руками. <see cref="ProjectFile.Options"/>
    /// намеренно разрешает комментарии и висячие запятые и не смотрит на регистр имён, поэтому
    /// предохранитель обязан разбирать текст теми же правилами. Иначе проект, который основная
    /// загрузка прочитала бы без единой ошибки, отвергался бы с диагнозом «не файл проекта».
    /// </para>
    /// </remarks>
    private static bool LooksLikeProject(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                // Те же послабления, что в ProjectFile.Options: комментарии и «висячие» запятые.
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });

            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return false;

            var root = document.RootElement;

            if (!Has(root, "SchemaVersion"))
                return false;

            return Has(root, "Vps") || Has(root, "Tunnels") || Has(root, "Services");
        }
        catch (JsonException)
        {
            // Не JSON вовсе — разбирать модели тем более нечем.
            return false;
        }
    }

    /// <summary>
    /// Есть ли у объекта свойство с таким именем, без учёта регистра.
    /// </summary>
    /// <remarks>
    /// <see cref="ProjectFile.Options"/> ставит <c>PropertyNameCaseInsensitive</c>, поэтому
    /// <c>"vps"</c> для модели — то же, что <c>"Vps"</c>. Предохранитель не должен быть строже.
    /// </remarks>
    private static bool Has(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Читает файл проекта по пути и копирует его в рабочий каталог.
    /// </summary>
    /// <param name="sourcePath">Путь к выбранному файлу.</param>
    /// <param name="store">Хранилище, в каталог проектов которого кладётся копия.</param>
    public static ProjectImportResult Import(string sourcePath, WorkspaceStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

        string json;

        try
        {
            json = File.ReadAllText(sourcePath);
        }
        catch (Exception)
        {
            // Нет доступа, файл уже удалён, путь указывает в никуда — обычное дело
            // для файла из чужого приложения.
            return ProjectImportResult.Fail(Localizer.T("Mobile.Import.Unreadable"));
        }

        return ImportText(json, Path.GetFileNameWithoutExtension(sourcePath), store);
    }

    /// <summary>
    /// Предел размера файла проекта, который принимается с устройства.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Проект — это десятки килобайт: узлы, туннели и сервисы с параметрами. 4 МБ — запас
    /// в сотню раз, который при этом спасает от выбора «не того» файла: диалог выбора на
    /// Android не ограничивает тип, и пользователь легко может ткнуть в видео из галереи
    /// или гигабайтный экспорт другого приложения. На телефоне с 3–4 ГБ ОЗУ такое чтение
    /// закончится не исключением, а убийством процесса системой — «приложение вылетело».
    /// </para>
    /// <para>
    /// Предел живёт здесь, а не в мобильном классе: только так его можно проверить тестом
    /// без устройства.
    /// </para>
    /// </remarks>
    public const int MaxBytes = 4 * 1024 * 1024;

    /// <summary>
    /// Принимает уже прочитанное содержимое проекта и кладёт его в рабочий каталог.
    /// </summary>
    /// <remarks>
    /// Основная точка входа: платформа сама решает, как получить текст (поток из SAF,
    /// «Поделиться», вставка), а разбор и раскладка по каталогу остаются общими.
    /// Размер проверяется и здесь: платформа могла прочитать файл, не спрашивая нас.
    /// </remarks>
    /// <param name="json">Содержимое файла проекта.</param>
    /// <param name="name">Желаемое имя файла без расширения; пусто — запасное.</param>
    /// <param name="store">Хранилище, в каталог проектов которого кладётся копия.</param>
    public static ProjectImportResult ImportText(string? json, string? name, WorkspaceStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (json is { Length: > MaxBytes })
            return ProjectImportResult.Fail(Localizer.T("Mobile.Import.TooLarge"));

        if (!TryParse(json, out var project, out var problem))
            return ProjectImportResult.Fail(problem);

        try
        {
            var path = CopyToWorkspace(json!, name, store);
            return ProjectImportResult.Ok(project!, path);
        }
        catch (Exception)
        {
            return ProjectImportResult.Fail(Localizer.T("Mobile.Import.NotStored"));
        }
    }

    /// <summary>
    /// Кладёт текст проекта в каталог проектов и возвращает итоговый путь.
    /// </summary>
    /// <remarks>
    /// Имя берётся из исходного файла, а не из названия проекта внутри него: пользователь
    /// узнаёт файл по тому имени, которое он видел в диалоге. Пустое или недопустимое имя
    /// заменяется на запасное — писать файл с именем «» нельзя.
    /// </remarks>
    private static string CopyToWorkspace(string json, string? name, WorkspaceStore store)
    {
        var directory = store.EnsureProjectsDirectory();

        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            name = "doublehop";

        var path = Path.Combine(directory, name + ProjectFile.Extension);

        // Одноимённый прошлый импорт не затирается: проект мог быть правлен на телефоне.
        for (var index = 2; File.Exists(path); ++index)
            path = Path.Combine(directory, $"{name}-{index}{ProjectFile.Extension}");

        File.WriteAllText(path, json);
        return path;
    }
}
