using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Models;
using DoubleHop.Core2.Ssh;

namespace DoubleHop.Core2.Deployment.Ssh;

/// <summary>
/// Сессии на узлах проекта: одна на узел, живёт до конца пайпа.
/// </summary>
/// <remarks>
/// Шаг сам не открывает соединение, а просит его у реестра: следующий шаг по тому же узлу
/// (docker, git, туннель) получает уже готовое соединение, а «стоп» рвёт всё разом
/// через <see cref="AbortAll"/>.
/// </remarks>
public interface ISshSessions
{
    /// <summary>Таймауты команд и подключения.</summary>
    SshSessionsOptions Options { get; }

    /// <summary>Сессия на узле; при первом обращении — подключение.</summary>
    IRemoteSession Session(VpsViewModels node);

    /// <summary>
    /// Отдельное соединение с узлом, мимо реестра: вызывающий сам его закрывает.
    /// </summary>
    /// <remarks>
    /// Нужно там, где сессию нельзя занять дважды: в одной сессии команды идут по очереди,
    /// поэтому «останови то, что сейчас выполняется» через неё не отправить — канал занят
    /// именно этой командой. Дополнительное соединение живёт недолго и в реестр не попадает,
    /// чтобы не подменять основную сессию шага.
    /// </remarks>
    IRemoteSession Connect(VpsViewModels node);

    /// <summary>Уже открытая сессия, если она есть (без подключения).</summary>
    IRemoteSession? Find(VpsViewModels node);

    /// <summary>Разорвать все соединения — на случай остановки пайпа.</summary>
    void AbortAll();
}
