using System;
using System.Linq;
using DoubleHop.Core.Models;
using DoubleHop.Core.Serialization;
using DoubleHop.Core.Storage;

namespace DoubleHop.Mobile.Services;

/// <summary>
/// Открытый проект — один на приложение.
/// </summary>
/// <remarks>
/// <para>
/// Экранов теперь два (список узлов и сам узел), и оба работают с одним и тем же проектом:
/// узел открывается по строке списка, а его сервисы берутся из модели. Поэтому проект живёт
/// в одном месте, а экраны спрашивают его отсюда, а не читают файл каждый по-своему.
/// </para>
/// <para>
/// Это не «настройка», а состояние сеанса: при старте проект читается в
/// <c>WorkspaceStore.LastExistingProject</c> и живёт до следующего запуска. Хранить его
/// в DI как синглтон без загрузки было бы ошибкой — экран узла увидел бы пустоту.
/// </para>
/// </remarks>
public sealed class ProjectSession
{
    public ProjectSession(WorkspaceStore store) => Store = store;

    /// <summary>Хранилище состояния приложения: каталог проектов и последний открытый.</summary>
    public WorkspaceStore Store { get; }

    /// <summary>Открытый проект; <c>null</c> — проекта нет или он не прочитался.</summary>
    public ProjectViewModel? Project { get; private set; }

    /// <summary>Путь открытого проекта.</summary>
    public string? Path { get; private set; }

    /// <summary>Почему проект не открылся; пусто — всё хорошо.</summary>
    public string Problem { get; private set; } = "";

    /// <summary>
    /// Перечитывает последний проект с диска.
    /// </summary>
    /// <remarks>
    /// Битый файл не должен ронять экраны: причина уходит в <see cref="Problem"/>,
    /// а <see cref="Project"/> остаётся пустым.
    /// </remarks>
    public void Refresh()
    {
        Project = null;
        Path = null;
        Problem = "";

        if (Store.LastExistingProject is not { } path)
            return;

        try
        {
            Project = ProjectFile.Load(path);
            Path = path;
        }
        catch (Exception exception)
        {
            Problem = exception.Message;
        }
    }

    /// <summary>Узел проекта по идентификатору; <c>null</c> — такого узла нет.</summary>
    public VpsViewModels? Find(Guid id) => Project?.Vps.FirstOrDefault(node => node.Id == id);

    /// <summary>Запоминает путь как открытый и перечитывает проект.</summary>
    public void Remember(string path, string? name)
    {
        Store.Remember(path, name);
        Refresh();
    }

    /// <summary>
    /// Сохраняет открытый проект обратно в его файл.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Нужно после замены пейлоада секрета: иначе введённый на телефоне пароль живёт только
    /// до перезапуска, и приложение просит его снова каждый сеанс. Пишется <b>копия</b>
    /// в рабочем каталоге приложения — исходный файл, который пользователь прислал,
    /// не трогается, и настольный пейлоад в нём цел.
    /// </para>
    /// <para>
    /// Неудача сохранения — это <c>false</c>, а не исключение: вызывающий покажет сообщение,
    /// а введённый пароль при этом остаётся рабочим до конца сеанса.
    /// </para>
    /// </remarks>
    /// <returns><c>false</c> — сохранить не удалось (нет пути, файл недоступен, ошибка записи).</returns>
    public bool Save()
    {
        if (Project is not { } project || Path is not { } path)
            return false;

        try
        {
            ProjectFile.Save(project, path);
            return true;
        }
        catch (Exception exception)
        {
            Problem = exception.Message;
            return false;
        }
    }
}
