using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using DoubleHop.Core2.Deployment.Format;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace DoubleHop.Core2.Ssh;

/// <summary>
/// SSH-сессия на чистом управляемом коде: ничего доустанавливать на Windows не нужно
/// (никаких ssh.exe, plink и pscp).
/// </summary>
/// <remarks>
/// <para>
/// Транспорт — библиотека SSH.NET (Renci.SshNet), она целиком управляемая и лежит
/// внутри приложения. Команды идут через exec-канал SSH, файлы — через подсистему SFTP,
/// которая есть в любом sshd по умолчанию.
/// </para>
/// <para>
/// Вход — по паролю (как и договаривались на первом шаге); ключи добавляются отдельной
/// веткой, когда понадобятся. Ошибки подключения, таймауты и отказ по ключу хоста
/// приходят как <see cref="SshSessionException"/> с текстом для журнала, а неуспешный код
/// возврата команды исключением не считается — это результат.
/// </para>
/// <para>
/// SFTP-соединение открывается лениво, при первой файловой операции: узлу, где нужно
/// только выполнить команды, второй канал не нужен.
/// </para>
/// <para>
/// Права выясняются при подключении: root — команды идут как есть, не-root — целиком через
/// <c>sudo -n sh -c</c> (см. <see cref="SshPrivileges"/>). Если же sudo требует пароль,
/// подключение не состоится: неинтерактивно ввести его негде, а без root шаги всё равно
/// не смогут ни установить docker, ни писать в <c>/opt</c>.
/// </para>
/// </remarks>
public sealed class SshPasswordSession : IRemoteSession
{
    private static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DefaultCommandTimeout = TimeSpan.FromMinutes(2);

    /// <summary>Одна команда за раз: канал SSH один, параллельные вызовы встанут в очередь.</summary>
    private readonly object _gate = new();

    private readonly ConnectionInfo _connection;
    private readonly SshHostKeyPolicy _hostKeyPolicy;
    private readonly TimeSpan _commandTimeout;
    private readonly SshClient _client;

    private SftpClient? _sftp;

    /// <summary>
    /// Пароль для sudo: отдельный пароль root, если он задан, иначе пароль SSH-пользователя.
    /// </summary>
    private readonly string _sudoPassword;


    /// <summary>Почему ключ хоста не принят; null — отказ был не по этой причине.</summary>
    private string? _hostKeyRefusal;

    private bool _disposed;

    private SshPasswordSession(
        ConnectionInfo connection,
        SshHostKeyPolicy hostKeyPolicy,
        TimeSpan commandTimeout,
        string sudoPassword)
    {
        _connection = connection;
        _hostKeyPolicy = hostKeyPolicy;
        _commandTimeout = commandTimeout;
        _sudoPassword = sudoPassword;
        _client = new SshClient(connection);
        _client.HostKeyReceived += OnHostKeyReceived;
    }

    public SshEndpoint Endpoint { get; private init; } = new("", SshEndpoint.DefaultPort, SshEndpoint.DefaultUser);

    /// <summary>Отпечаток ключа сервера, полученный при подключении.</summary>
    public string? HostKeyFingerprint { get; private set; }

    /// <summary>Права на узле: root напрямую или через sudo (см. <see cref="SshPrivileges"/>).</summary>
    public SshPrivileges Privileges { get; private set; } = SshPrivileges.Root(SshEndpoint.DefaultUser);

    /// <summary>
    /// Подключается к узлу по паролю.
    /// </summary>
    /// <param name="endpoint">Адрес, порт и пользователь.</param>
    /// <param name="password">Пароль SSH.</param>
    /// <param name="sudoPassword">
    /// Пароль, который принимает sudo. Пусто — берётся <paramref name="password"/>: на большинстве
    /// узлов это один и тот же пароль. Отдельный нужен там, где в sudoers стоит
    /// <c>Defaults rootpw</c> и спрашивается пароль root.
    /// </param>
    /// <param name="policy">Проверка ключа хоста; null — доверять первому подключению.</param>
    /// <param name="connectTimeout">Сколько ждать установления соединения.</param>
    /// <param name="commandTimeout">Таймаут команд по умолчанию.</param>
    public static SshPasswordSession Connect(
        SshEndpoint endpoint,
        string password,
        string? sudoPassword = null,
        SshHostKeyPolicy? policy = null,
        TimeSpan? connectTimeout = null,
        TimeSpan? commandTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        if (string.IsNullOrWhiteSpace(endpoint.Host))
            throw new SshSessionException("у узла не задан адрес SSH — подключаться некуда");

        var methods = new AuthenticationMethod[]
        {
            // Пароль без ключей: sshd проверяет его напрямую.
            new PasswordAuthenticationMethod(endpoint.User, password ?? ""),
        };

        var connection = new ConnectionInfo(endpoint.Host, endpoint.Port, endpoint.User, methods)
        {
            Timeout = connectTimeout ?? DefaultConnectTimeout,

            // Повтор внутри библиотеки не нужен: шаг разворачивания сам решает, пробовать ли снова.
            RetryAttempts = 1,
        };

        // Пароль sudo: отдельный для root, если задан, иначе пароль SSH-пользователя.
        var sudo = string.IsNullOrEmpty(sudoPassword) ? password ?? "" : sudoPassword;

        var session = new SshPasswordSession(connection, policy ?? SshHostKeyPolicy.TrustOnFirstUse,
            commandTimeout ?? DefaultCommandTimeout, sudo)
        {
            Endpoint = endpoint,
        };

        try
        {
            session._client.Connect();
        }
        catch (Exception exception)
        {
            session.Dispose();
            throw new SshSessionException(session.DescribeConnectFailure(exception), exception);
        }

        // Права выясняются сразу: без root или sudo без пароля шаги всё равно ничего не смогут
        // сделать, и узнать об этом лучше на подключении, чем на первом mkdir.
        session.Privileges = session.ResolvePrivileges();

        // Отпечаток уже записан обработчиком HostKeyReceived при рукопожатии.
        return session;
    }

    /// <summary>
    /// Определяет права: uid текущего пользователя, sudo без пароля или паролем SSH.
    /// </summary>
    /// <exception cref="SshSessionException">
    /// Права поднять нечем — пользователь не root, и ни один из способов sudo не сработал.
    /// </exception>
    private SshPrivileges ResolvePrivileges()
    {
        var probe = RunRaw(PrivilegeProbe, TimeSpan.FromSeconds(30));
        var lines = probe.TrimmedOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var uid = lines.FirstOrDefault()?.Trim();
        var sudoWithoutPassword = lines.Any(line => line == "SUDO=yes");

        // Пароль sudo у большинства хостингов совпадает с паролем SSH: пробуем его,
        // прежде чем сдаваться. Ввод разовый — дальше работает отметка времени sudo.
        var sudoWithPassword = !sudoWithoutPassword && uid != "0" && TryAuthenticateSudo();

        return SshPrivileges.TryDecide(Endpoint.User, uid, sudoWithoutPassword, sudoWithPassword)
               ?? throw new SshSessionException(
                   $"на {Endpoint} пользователь «{Endpoint.User}» не root, а sudo пароль не принял: " +
                   "разворачивание пишет в /opt, ставит docker и управляет службами, поэтому без root " +
                   "или sudo оно ничего не сможет. Варианты: подключиться по SSH как root, разрешить sudo " +
                   $"без пароля (echo '{Endpoint.User} ALL=(ALL) NOPASSWD:ALL' | " +
                   "sudo tee /etc/sudoers.d/doublehop && sudo chmod 440 /etc/sudoers.d/doublehop) " +
                   "или указать в настройках узла пароль, который sudo принимает");
    }

    /// <summary>Первая строка — uid, вторая — доступен ли sudo без пароля.</summary>
    private const string PrivilegeProbe =
        "id -u; sudo -n true 2>/dev/null && echo SUDO=yes || echo SUDO=no";

    /// <summary>
    /// Пробует авторизоваться в sudo паролем SSH.
    /// </summary>
    /// <remarks>
    /// Пароль уходит в stdin команды (<c>sudo -S</c>), который SSH.NET отдаёт отдельным потоком:
    /// в тексте команды пароля нет, поэтому он не виден в списке процессов узла и не оставляет
    /// файлов на диске.
    /// </remarks>
    private bool TryAuthenticateSudo()
    {
        if (string.IsNullOrEmpty(_sudoPassword))
            return false;

        var result = RunRaw(SudoValidateCommand, TimeSpan.FromSeconds(30), _sudoPassword);

        return result.Success;
    }

    /// <summary>Проверка пароля sudo: <c>-v</c> только обновляет отметку, ничего не запуская.</summary>
    private const string SudoValidateCommand = "sudo -S -p '' -v";

    #region Команды

    public SshCommandResult Run(string command, TimeSpan? timeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ThrowIfDisposed();

        var result = RunElevated(command, timeout);

        // В результат кладём исходную команду: журнал и сообщения об ошибках должны читаться,
        // а обёртка sudo — деталь реализации.
        return result with { Command = command };
    }

    /// <summary>
    /// Выполняет команду с правами: без пароля — <c>sudo -n</c>, с паролем — <c>sudo -S</c>,
    /// которому пароль подаётся в stdin.
    /// </summary>
    private SshCommandResult RunElevated(string command, TimeSpan? timeout = null) =>
        Privileges.NeedsPassword
            ? RunRaw(Privileges.WrapWithPassword(command), timeout, _sudoPassword)
            : RunRaw(Privileges.Wrap(command), timeout);

    /// <summary>
    /// Выполняет команду как есть: без обёртки прав и без stdin. Обёртку и пароль добавляют
    /// <see cref="RunElevated"/> и проверка прав.
    /// </summary>
    /// <param name="command">Текст команды для удалённого shell.</param>
    /// <param name="timeout">Таймаут; null — общий таймаут сессии.</param>
    /// <param name="input">
    /// Что подать в stdin команды. Нужно только для <c>sudo -S</c>: пароль не попадает
    /// ни в текст команды, ни в файлы на узле.
    /// </param>
    private SshCommandResult RunRaw(string command, TimeSpan? timeout = null, string? input = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ThrowIfDisposed();

        var limit = timeout ?? _commandTimeout;
        var stopwatch = Stopwatch.StartNew();

        lock (_gate)
        {
            try
            {
                using var sshCommand = _client.CreateCommand(command);
                sshCommand.CommandTimeout = limit;

                // С stdin команду надо запустить асинхронно: поток ввода открывается после
                // старта и закрывается, когда данные отправлены (это и есть конец ввода).
                if (input is null)
                {
                    var output = sshCommand.Execute();
                    stopwatch.Stop();

                    return Result(sshCommand, command, output, stopwatch.Elapsed);
                }

                var execution = sshCommand.ExecuteAsync(CancellationToken.None);

                using (var stream = sshCommand.CreateInputStream())
                    stream.Write(RemoteText.Utf8NoBom.GetBytes(input + "\n"));

                execution.GetAwaiter().GetResult();
                stopwatch.Stop();

                return Result(sshCommand, command, sshCommand.Result, stopwatch.Elapsed);
            }
            catch (SshOperationTimeoutException exception)
            {
                throw new SshSessionException(
                    $"команда на {Endpoint} не завершилась за {limit.TotalSeconds:F0} с: {command}", exception);
            }
            catch (SshException exception)
            {
                throw new SshSessionException($"команда на {Endpoint} не выполнена: {command}", exception);
            }
        }
    }

    /// <summary>Собирает результат выполнения: код возврата, оба вывода и время.</summary>
    /// <remarks>
    /// В SSH.NET 2026 <c>ExitStatus</c> стал <c>int?</c>: null — сервер не прислал код возврата
    /// (например, канал закрылся). Это не успех, поэтому -1, а не 0.
    /// </remarks>
    private static SshCommandResult Result(
        SshCommand sshCommand,
        string command,
        string? output,
        TimeSpan elapsed) =>
        new(command, sshCommand.ExitStatus ?? -1, output ?? "", sshCommand.Error ?? "", elapsed);

    public string ReadText(string path)
    {
        ThrowIfDisposed();

        var target = RemotePath.Normalize(path);

        // Под sudo читаем через cat: SFTP ходит от имени пользователя SSH, а файлы,
        // созданные root-ом (конфиги, ключи), ему обычно недоступны.
        if (Privileges.Elevated)
        {
            var elevated = RunElevated($"cat {RemotePath.Quote(target)}", _commandTimeout);

            if (!elevated.Success)
            {
                throw new SshSessionException(
                    $"не удалось прочитать {target} на {Endpoint} (код {elevated.ExitCode}): " +
                    (string.IsNullOrWhiteSpace(elevated.TrimmedError) ? elevated.TrimmedOutput : elevated.TrimmedError));
            }

            return elevated.Output;
        }

        lock (_gate)
        {
            try
            {
                return Sftp.ReadAllText(target);
            }
            catch (SshException exception)
            {
                throw new SshSessionException($"не удалось прочитать {target} на {Endpoint}", exception);
            }
        }
    }

    public bool Exists(string path)
    {
        ThrowIfDisposed();

        var target = RemotePath.Normalize(path);

        if (Privileges.Elevated)
        {
            var elevated = RunElevated(
                $"test -e {RemotePath.Quote(target)} && echo 1 || echo 0", _commandTimeout);

            return elevated.TrimmedOutput.Trim() == "1";
        }

        lock (_gate)
        {
            try
            {
                return Sftp.Exists(target);
            }
            catch (SshException exception)
            {
                throw new SshSessionException($"не удалось проверить {target} на {Endpoint}", exception);
            }
        }
    }

    #endregion

    #region Файлы

    public void EnsureDirectory(string path)
    {
        ThrowIfDisposed();

        var target = RemotePath.Normalize(path);

        if (Privileges.Elevated)
        {
            var elevated = RunElevated($"mkdir -p {RemotePath.Quote(target)}", _commandTimeout);

            if (!elevated.Success)
            {
                throw new SshSessionException(
                    $"не удалось создать каталог {target} на {Endpoint} (код {elevated.ExitCode}): " +
                    (string.IsNullOrWhiteSpace(elevated.TrimmedError) ? elevated.TrimmedOutput : elevated.TrimmedError));
            }

            return;
        }

        lock (_gate)
        {
            try
            {
                EnsureDirectoryCore(target);
            }
            catch (SshException exception)
            {
                throw new SshSessionException($"не удалось создать каталог {path} на {Endpoint}", exception);
            }
        }
    }

    public void WriteFile(string path, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        ThrowIfDisposed();

        var target = RemotePath.Normalize(path);

        if (Privileges.Elevated)
        {
            WriteFileElevated(target, content);
            return;
        }

        lock (_gate)
        {
            try
            {
                var sftp = Sftp;
                EnsureDirectoryCore(RemotePath.DirectoryOf(target));

                // Пишем рядом и переименовываем: прерванная заливка не оставит половину конфига.
                var temporary = target + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
                sftp.WriteAllBytes(temporary, content);

                try
                {
                    // posix-rename перезаписывает цель атомарно.
                    sftp.RenameFile(temporary, target, isPosix: true);
                }
                catch (SshException)
                {
                    // Сервер без этого расширения: переименование поверх файла запрещено,
                    // поэтому целевую версию убираем. Окно между удалением и переименованием
                    // здесь неизбежно и заведомо короче, чем сама заливка.
                    if (sftp.Exists(target))
                        sftp.DeleteFile(target);

                    sftp.RenameFile(temporary, target, isPosix: false);
                }
            }
            catch (SshException exception)
            {
                throw new SshSessionException($"не удалось записать {target} на {Endpoint}", exception);
            }
        }
    }

    /// <summary>
    /// Запись файла, когда права выдаёт sudo: кладём во временный файл от пользователя SSH,
    /// затем переносим на место через <c>install</c> от root.
    /// </summary>
    /// <remarks>
    /// SFTP не умеет менять владельца, а писать в <c>/opt</c> пользователю нельзя, поэтому
    /// единственный неинтерактивный путь — временный файл во <c>/tmp</c> и установка с правами
    /// root. Права <c>600</c>: конфиги туннеля содержат приватные ключи.
    /// </remarks>
    private void WriteFileElevated(string target, byte[] content)
    {
        var temporary = $"/tmp/doublehop-{Guid.NewGuid():N}.tmp";

        lock (_gate)
        {
            try
            {
                Sftp.WriteAllBytes(temporary, content);
            }
            catch (SshException exception)
            {
                throw new SshSessionException($"не удалось записать временный файл {temporary} на {Endpoint}", exception);
            }
        }

        var command = $"install -D -m 600 {RemotePath.Quote(temporary)} {RemotePath.Quote(target)}; " +
                      $"rm -f {RemotePath.Quote(temporary)}";

        var result = RunElevated(command, _commandTimeout);

        if (!result.Success)
        {
            throw new SshSessionException(
                $"не удалось записать {target} на {Endpoint} (код {result.ExitCode}): " +
                (string.IsNullOrWhiteSpace(result.TrimmedError) ? result.TrimmedOutput : result.TrimmedError));
        }
    }

    /// <summary>
    /// Записывает текстовый файл с переводами строк <c>LF</c>, как их ждёт Linux.
    /// </summary>
    /// <remarks>
    /// Нормализация здесь — последняя линия обороны: содержимое приходит из шаблонов,
    /// собранных <c>AppendLine</c> на Windows. Основная нормализация идёт раньше
    /// (<see cref="Deployment.Format.LineEndings"/>), чтобы хеш содержимого совпадал
    /// с тем, что уедет на узел; эта же ловит текст, собранный в обход общих моделей.
    /// </remarks>
    public void WriteText(string path, string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        WriteFile(path, RemoteText.Utf8NoBom.GetBytes(LineEndings.Lf(content)));
    }

    /// <summary>Создаёт каталог и всех его отсутствующих родителей (SFTP не умеет mkdir -p).</summary>
    private void EnsureDirectoryCore(string path)
    {
        var sftp = Sftp;
        var current = "";

        foreach (var segment in RemotePath.Segments(path))
        {
            current += "/" + segment;

            if (!sftp.Exists(current))
                sftp.CreateDirectory(current);
        }
    }

    #endregion

    #region Соединение

    /// <summary>SFTP-канал: открывается при первой файловой операции и живёт до закрытия сессии.</summary>
    private SftpClient Sftp
    {
        get
        {
            if (_sftp is { IsConnected: true } existing)
                return existing;

            _sftp?.Dispose();

            var client = new SftpClient(_connection);
            client.HostKeyReceived += OnHostKeyReceived;

            try
            {
                client.Connect();
            }
            catch (Exception exception)
            {
                client.Dispose();
                throw new SshSessionException(DescribeConnectFailure(exception), exception);
            }

            _sftp = client;
            return client;
        }
    }

    /// <summary>Решение по ключу сервера: принимаем или запоминаем, почему отказали.</summary>
    private void OnHostKeyReceived(object? sender, HostKeyEventArgs e)
    {
        var accepted = _hostKeyPolicy.Accept(e.HostKey, out var fingerprint);

        HostKeyFingerprint ??= fingerprint;

        // Отказ оставляем не в исключении, а в поле: библиотека бросит своё,
        // и в сообщении нам нужно объяснить именно причину ключа.
        _hostKeyRefusal = accepted
            ? null
            : $"сервер отдал ключ {fingerprint}, ожидался {_hostKeyPolicy.PinnedFingerprint}";

        e.CanTrust = accepted;
    }

    /// <summary>Текст ошибки подключения: причина отказа по ключу важнее общей ошибки библиотеки.</summary>
    private string DescribeConnectFailure(Exception exception)
    {
        if (_hostKeyRefusal is { } refusal)
            return $"не удалось подключиться к {Endpoint}: ключ хоста не принят ({refusal}). " +
                   "Закрепите этот отпечаток в настройках узла или разрешите неизвестный ключ.";

        return exception switch
        {
            SshAuthenticationException =>
                $"не удалось войти на {Endpoint}: неверный пароль или вход по паролю запрещён",
            _ => $"не удалось подключиться к {Endpoint}: {exception.Message}",
        };
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        _client.HostKeyReceived -= OnHostKeyReceived;

        if (_sftp is { } sftp)
        {
            sftp.HostKeyReceived -= OnHostKeyReceived;
            TrySilently(sftp.Disconnect);
            sftp.Dispose();
            _sftp = null;
        }

        TrySilently(_client.Disconnect);
        _client.Dispose();
    }

    /// <summary>Отключение при закрытии не должно подменять исходную ошибку своей.</summary>
    private static void TrySilently(Action action)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            // Соединение уже могло разорваться само.
        }
    }

    #endregion
}
