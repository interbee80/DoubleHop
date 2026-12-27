using DoubleHop.Core.Localization;
using DoubleHop.Core.Storage;

namespace DoubleHop.Mobile.Services;

/// <summary>
/// Выбор и приём файла проекта на телефоне.
/// </summary>
/// <remarks>
/// <para>
/// Файл берётся системным диалогом (<c>FilePicker</c>): на Android это Storage Access Framework,
/// и приложение получает право читать ровно выбранный файл, без разрешения на всю память.
/// Пользователь присылает проект любым способом — из мессенджера, облака, кабеля — и открывает
/// его здесь; папки, которую наполняло бы настольное приложение, на телефоне нет.
/// </para>
/// <para>
/// Логика приёма, разбора и копирования в рабочий каталог живёт в
/// <see cref="ProjectImport"/> и покрыта тестами; здесь только диалог и запоминание
/// результата в <see cref="WorkspaceStore"/>.
/// </para>
/// </remarks>
public sealed class ProjectImporter
{
    private readonly ProjectSession _session;

    public ProjectImporter(ProjectSession session) => _session = session;

    /// <summary>
    /// Открывает диалог выбора файла и импортирует выбранный проект.
    /// </summary>
    /// <returns><c>null</c> — диалог закрыли без выбора; иначе результат импорта.</returns>
    public async Task<ProjectImportResult?> PickAsync()
    {
        FileResult? chosen;

        try
        {
            // Тип файла не ограничиваем: Android отдаёт .json либо как application/json,
            // либо как application/octet-stream — узкий фильтр просто скрыл бы файл.
            chosen = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = Localizer.T("Mobile.Import.PickTitle"),
            });
        }
        catch (Exception)
        {
            // Диалог недоступен (нет обработчика системы, приложение в фоне) — это отказ,
            // а не падение экрана.
            return ProjectImportResult.Fail(Localizer.T("Mobile.Import.Unreadable"));
        }

        if (chosen is null)
            return null;

        return await ImportAsync(chosen);
    }

    /// <summary>
    /// Импортирует уже выбранный файл: читает его через выданный системой поток.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Читаем поток, а не путь: у файла из чужого приложения (мессенджер, облако) прямого
    /// пути может не быть вовсе — доступ выдаётся дескриптором на один выбор.
    /// </para>
    /// <para>
    /// Чтение ограничено по размеру: диалог выбора не фильтрует тип, и «не тот» файл может
    /// оказаться гигабайтным видео. Прочитать его целиком на телефоне — значит получить
    /// убитый системой процесс вместо сообщения об ошибке.
    /// </para>
    /// </remarks>
    public async Task<ProjectImportResult> ImportAsync(FileResult chosen)
    {
        ArgumentNullException.ThrowIfNull(chosen);

        string json;

        try
        {
            await using var stream = await chosen.OpenReadAsync();
            using var reader = new StreamReader(stream);

            json = await ReadLimitedAsync(reader);
        }
        catch (Exception)
        {
            return ProjectImportResult.Fail(Localizer.T("Mobile.Import.Unreadable"));
        }

        return Apply(json, Path.GetFileNameWithoutExtension(chosen.FileName));
    }

    /// <summary>
    /// Читает текст с пределом; <c>null</c> не возвращает — на превышении отдаёт прочитанное,
    /// а решение принимает <see cref="ProjectImport.ImportText"/>.
    /// </summary>
    /// <remarks>
    /// Читаем кусками и останавливаемся на пределе: <c>ReadToEndAsync</c> прочитал бы файл
    /// целиком, даже если он в сотни раз больше разрешённого.
    /// </remarks>
    private static async Task<string> ReadLimitedAsync(TextReader reader)
    {
        var builder = new System.Text.StringBuilder();
        var buffer = new char[8192];

        while (true)
        {
            var read = await reader.ReadAsync(buffer);

            if (read == 0)
                return builder.ToString();

            builder.Append(buffer, 0, read);

            // Чуть больше предела — чтобы ImportText сам отказал понятным текстом,
            // а не мы здесь выдумывали формулировку.
            if (builder.Length > ProjectImport.MaxBytes)
                return builder.ToString();
        }
    }

    /// <summary>Разбирает текст, кладёт копию в рабочий каталог и запоминает проект.</summary>
    private ProjectImportResult Apply(string json, string name)
    {
        var result = ProjectImport.ImportText(json, name, _session.Store);

        // Проект запоминается как последний и сразу читается: при следующем запуске
        // экран откроет именно его.
        if (result is { Success: true, Path: { } path })
            _session.Remember(path, result.Project?.Name);

        return result;
    }
}
