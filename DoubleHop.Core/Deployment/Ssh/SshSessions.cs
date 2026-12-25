using System;
using System.Collections.Concurrent;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Models;
using DoubleHop.Core.Ssh;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Ssh;

/// <summary>Реестр SSH-сессий поверх <see cref="SshPasswordSession"/>.</summary>
public sealed class SshSessions : ISshSessions, IDisposable
{
    private readonly ConcurrentDictionary<Guid, Lazy<IRemoteSession>> _sessions = new();
    private readonly SshHostKeyPolicy? _hostKeyPolicy;

    public SshSessions(SshSessionsOptions? options = null, SshHostKeyPolicy? hostKeyPolicy = null)
    {
        Options = options ?? SshSessionsOptions.Default;
        _hostKeyPolicy = hostKeyPolicy;
    }

    public SshSessionsOptions Options { get; }

    public IRemoteSession Session(VpsViewModels node)
    {
        ArgumentNullException.ThrowIfNull(node);

        var lazy = _sessions.GetOrAdd(node.Id, _ => new Lazy<IRemoteSession>(() => Open(node)));

        try
        {
            return lazy.Value;
        }
        catch
        {
            // Неудачное подключение не кэшируем: следующий шаг должен попробовать снова.
            _sessions.TryRemove(node.Id, out _);
            throw;
        }
    }

    /// <summary>
    /// Новое соединение мимо реестра: нужно, чтобы отправить команду на узел, чья основная
    /// сессия занята (например прервать идущее скачивание).
    /// </summary>
    public IRemoteSession Connect(VpsViewModels node) => Open(node);

    public IRemoteSession? Find(VpsViewModels node) =>
        _sessions.TryGetValue(node.Id, out var lazy) && lazy.IsValueCreated ? lazy.Value : null;

    public void AbortAll()
    {
        foreach (var session in _sessions.Values)
        {
            if (!session.IsValueCreated)
                continue;

            try
            {
                session.Value.Dispose();
            }
            catch (Exception)
            {
                // Разрыв при остановке не должен подменять причину остановки.
            }
        }

        _sessions.Clear();
    }

    public void Dispose() => AbortAll();

    /// <summary>Открывает соединение по настройкам узла; в реестр его кладёт вызывающий.</summary>
    private IRemoteSession Open(VpsViewModels node)
    {
        if (!SshEndpoint.TryFrom(node, out var endpoint))
            throw new SshSessionException(Localizer.F("Error.Ssh.NodeAddressMissing", ("node", node.Title)));

        var access = node.Ssh ?? new SshAccess();
        var policy = _hostKeyPolicy ?? SshHostKeyPolicy.From(access);

        return SshPasswordSession.Connect(
            endpoint,
            password: access.Password ?? "",
            sudoPassword: access.SudoPassword,
            policy: policy,
            connectTimeout: Options.ConnectTimeout,
            commandTimeout: Options.CommandTimeout);
    }
}
