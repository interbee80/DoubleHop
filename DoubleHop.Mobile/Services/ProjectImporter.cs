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
    /// Читаем поток, а не путь: у файла из чужого приложения (мессенджер, облако) прямого
    /// пути может не быть вовсе — доступ выдаётся дескриптором на один выбор.
    /// </remarks>
    public async Task<ProjectImportResult> ImportAsync(FileResult chosen)
    {
        ArgumentNullException.ThrowIfNull(chosen);

        string json;

        try
        {
            await using var stream = await chosen.OpenReadAsync();
            using var reader = new StreamReader(stream);

            json = await reader.ReadToEndAsync();
        }
        catch (Exception)
        {
            return ProjectImportResult.Fail(Localizer.T("Mobile.Import.Unreadable"));
        }

        var result = ProjectImport.ImportText(
            json,
            Path.GetFileNameWithoutExtension(chosen.FileName),
            _session.Store);

        // Проект запоминается как последний и сразу читается: при следующем запуске
        // экран откроет именно его.
        if (result is { Success: true, Path: { } path })
            _session.Remember(path, result.Project?.Name);

        return result;
    }
}
