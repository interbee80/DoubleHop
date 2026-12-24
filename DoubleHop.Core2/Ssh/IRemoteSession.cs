using System;
using System.Text;

namespace DoubleHop.Core2.Ssh;

/// <summary>
/// Сессия на удалённом узле: выполнить команду, создать каталог, положить файл.
/// </summary>
/// <remarks>
/// <para>
/// Ровно то, что нужно шагам разворачивания DoubleHop и диагностике (firewalld, systemd,
/// docker): команды выполняются как есть, файлы пишутся целиком.
/// </para>
/// <para>
/// Все методы блокирующие: их вызывают из фонового шага пайплайна, а не из UI-потока.
/// Сессия не рассчитана на параллельные команды — она ходит по одному каналу SSH.
/// </para>
/// </remarks>
public interface IRemoteSession : IDisposable
{
    /// <summary>Куда подключены — для журнала.</summary>
    SshEndpoint Endpoint { get; }

    /// <summary>
    /// Отпечаток ключа хоста, полученный при подключении: его стоит закрепить в настройках
    /// узла, чтобы следующее подключение уже проверяло сервер.
    /// </summary>
    string? HostKeyFingerprint { get; }

    /// <summary>
    /// Права на узле: root напрямую или через sudo без пароля (проверяются при подключении).
    /// </summary>
    SshPrivileges Privileges { get; }

    /// <summary>
    /// Выполняет команду. Неуспешный код возврата — это не исключение: решение принимает
    /// вызывающий, глядя на <see cref="SshCommandResult.ExitCode"/>.
    /// </summary>
    /// <param name="timeout">Сколько ждать; null — общий таймаут сессии.</param>
    SshCommandResult Run(string command, TimeSpan? timeout = null);

    /// <summary>Читает файл целиком как текст (диагностика конфигов и логов).</summary>
    string ReadText(string path);

    /// <summary>Существует ли путь (файл или каталог).</summary>
    bool Exists(string path);

    /// <summary>Создаёт каталог и недостающие родительские каталоги.</summary>
    void EnsureDirectory(string path);

    /// <summary>
    /// Записывает файл целиком: сначала во временный файл рядом, затем переименовывает.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Так конфиг не остаётся наполовину записанным, если заливка прервалась: сервис
    /// увидит либо старую версию, либо новую. Права выставляются отдельной командой
    /// (<see cref="Run"/>) — их обычно задаёт тот же шаг, что и пишет файл.
    /// </para>
    /// <para>
    /// Когда права выдаёт sudo, файл пишется во временный файл во <c>/tmp</c> от пользователя
    /// SSH и переносится на место через <c>install</c> от root: в каталоги вида <c>/opt</c>
    /// пользователю писать нельзя, а SFTP владельца менять не умеет.
    /// </para>
    /// </remarks>
    void WriteFile(string path, byte[] content);

    /// <summary>Записывает текстовый файл в UTF-8 без BOM (Linux-конфиги, unit-файлы).</summary>
    void WriteText(string path, string content);
}

/// <summary>Текст в UTF-8 без BOM — то, что ждут systemd и конфиги на узле.</summary>
internal static class RemoteText
{
    public static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
}
