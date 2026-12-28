using System;

namespace DoubleHop.Core.Storage;

/// <summary>
/// Не удалось записать состояние приложения: историю проектов и выбранный язык.
/// </summary>
/// <remarks>
/// <para>
/// Отдельный тип, потому что реакция на такую неудачу другая, чем на неудачу самого
/// проекта: файл проекта прочитан и показан, а не записалась только сопутствующая
/// история. Общее исключение здесь приводило к тому, что экран сообщал «не удалось
/// загрузить проект», хотя проект загрузился, и человек искал поломку не там
/// (в файле проекта вместо файла настроек).
/// </para>
/// <para>
/// Путь хранится рядом с текстом, чтобы вызывающий мог назвать именно тот файл,
/// который не пишется, не разбирая сообщение.
/// </para>
/// </remarks>
public sealed class WorkspaceStorageException : Exception
{
    public WorkspaceStorageException(string path, string message, Exception innerException)
        : base(message, innerException) => Path = path;

    /// <summary>Файл настроек, который не удалось записать.</summary>
    public string Path { get; }
}
