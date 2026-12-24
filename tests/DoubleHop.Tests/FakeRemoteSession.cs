using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core2.Ssh;

namespace DoubleHop.Tests;

/// <summary>
/// Сессия на узле, которая ничего не отправляет: записывает команды и файлы в память.
/// </summary>
/// <remarks>
/// <para>
/// Нужна там, где важно не «что уехало по сети», а «какие команды шаг собрал»: права
/// на файлы секретов и запись файлов по хешу видны только в командах, а поднимать ради
/// этого SSH-сервер в тестах бессмысленно.
/// </para>
/// <para>
/// Файловой системы нет: <c>sha256sum</c> всегда отвечает «нет файла», поэтому первая
/// запись каждого файла считается изменением — ровно то, что нужно проверять.
/// </para>
/// </remarks>
internal sealed class FakeRemoteSession : IRemoteSession
{
    /// <summary>Все команды, которые шаг попросил выполнить, в порядке вызова.</summary>
    public List<string> Commands { get; } = [];

    /// <summary>Записанные файлы: путь → содержимое.</summary>
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

    public SshEndpoint Endpoint { get; } = new("198.51.100.30", 22, "root");

    public string? HostKeyFingerprint => null;

    public SshPrivileges Privileges => SshPrivileges.Root("root");

    public SshCommandResult Run(string command, TimeSpan? timeout = null)
    {
        Commands.Add(command);

        return new SshCommandResult(command, 0, "", "", TimeSpan.Zero);
    }

    public string ReadText(string path) => Files.TryGetValue(path, out var content)
        ? Encoding.UTF8.GetString(content)
        : "";

    public bool Exists(string path) => Files.ContainsKey(path);

    public void EnsureDirectory(string path) { }

    public void WriteFile(string path, byte[] content) => Files[path] = content;

    public void WriteText(string path, string content) => Files[path] = Encoding.UTF8.GetBytes(content);

    public void Dispose() { }
}
