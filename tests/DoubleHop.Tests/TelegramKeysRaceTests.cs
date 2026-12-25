using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Deployment.Steps;
using DoubleHop.Core.Deployment.Telegram;
using DoubleHop.Core.Models;
using DoubleHop.Core.Ssh;

namespace DoubleHop.Tests;

/// <summary>
/// Гонка источников внешних ключей Telegram: все качают сразу, побеждает первый,
/// остальные попытки гасятся.
/// </summary>
/// <remarks>
/// <para>
/// Проверяется именно поведение во времени, а не «вызвался ли метод»: медленный источник
/// не должен задерживать шаг, а проигравшее скачивание на узле обязано быть убито
/// (<c>pkill</c> по маркеру), иначе оно останется работать после шага и займёт сессию узла.
/// </para>
/// <para>
/// Заглушка сессий повторяет две черты настоящих: сессия на узел одна и команды в ней идут
/// по очереди, а <see cref="ISshSessions.Connect"/> открывает отдельное соединение. Поэтому
/// убийство через основную сессию здесь бы зависло — как и на живом узле.
/// </para>
/// </remarks>
[Collection(LocalizationCollection.Name)]
public class TelegramKeysRaceTests
{
    public TelegramKeysRaceTests()
    {
        // Тексты шагов и проверок приходят из файла языка — берём эталонный английский.
        TestLanguage.EnsureEnglish();
    }

    /// <summary>Ключ: 128 байт двоичных данных, как у Telegram.</summary>
    private static readonly byte[] Secret = Enumerable.Range(0, 128).Select(value => (byte)value).ToArray();

    private static readonly byte[] Config = Encoding.UTF8.GetBytes(
        "proxy_for 1 149.154.175.50:443;\nproxy_for 2 149.154.167.51:443;\n");

    [Fact]
    [Trait("Purpose", "Первый ответивший источник даёт ключи, остальные попытки прекращаются")]
    public async Task FirstSourceWinsAndOthersAreStopped()
    {
        var node = new FakeKeysSessions { Download = DownloadBehaviour.Hang };

        // Рабочая машина отвечает сразу, но не раньше, чем узел начнёт качать: иначе
        // попытка узла отменялась бы до команды скачивания, и проверка «убито» зависела бы
        // от планировщика потоков (на медленном раннере это и падало).
        var step = Step(node, localDelay: TimeSpan.Zero, waitBeforeLocalAnswer: node.DownloadStarted);

        var started = DateTime.UtcNow;

        await step.RunBodyAsync(CancellationToken.None);

        var elapsed = DateTime.UtcNow - started;

        Check.NotNull(step.Keys, "ключи получены");
        Assert.True(step.Result!.StartsWith("this workstation", StringComparison.Ordinal),
            "источник в итоге шага — рабочая машина: " + step.Result);
        Assert.True(elapsed < TimeSpan.FromSeconds(10),
            $"шаг не ждёт медленный узел: {elapsed.TotalSeconds:F1} с");

        // Проигравшее скачивание убито: без этого curl на узле продолжал бы работу.
        Assert.True(node.Killed, "скачивание на узле остановлено: " + string.Join(" | ", node.Commands));
        Assert.True(node.SawDownload, "узел действительно начал качать: " + string.Join(" | ", node.Commands));
    }

    [Fact]
    [Trait("Purpose", "Быстрый узел выигрывает у медленной рабочей машины, и её запрос отменяется")]
    public async Task FastNodeWinsAndLocalRequestIsCancelled()
    {
        var node = new FakeKeysSessions { Download = DownloadBehaviour.Succeed };
        var localCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var step = Step(node, localDelay: null, localCancelled: localCancelled);

        await step.RunBodyAsync(CancellationToken.None);

        Assert.True(node.SawDownload, "узел качает сам: " + string.Join(" | ", node.Commands));
        Assert.True(step.Keys is not null, "ключи получены с узла");
        Assert.True(step.Result!.Contains("node «B»", StringComparison.Ordinal), "источник в итоге — узел B: " + step.Result);

        Assert.True(await Completed(localCancelled.Task),
            "запрос рабочей машины отменён: без отмены он продолжал бы занимать сеть");
        Assert.False(node.Killed, "узел победил, убивать нечего: " + string.Join(" | ", node.Commands));
    }

    [Fact]
    [Trait("Purpose", "Скачивание пишется во временный файл с маркером и переименовывается после успеха")]
    public async Task DownloadUsesMarkedPartFile()
    {
        var node = new FakeKeysSessions { Download = DownloadBehaviour.Succeed };

        // Локального источника нет: единственный путь — узел.
        var step = Step(node, localDelay: null, sources: [TelegramKeysSource.FromNode(node.Node)]);

        await step.RunBodyAsync(CancellationToken.None);

        var download = node.DownloadCommand;

        Check.NotNull(download, "узел получил команду скачивания");
        Assert.True(download!.Contains(".doublehop-", StringComparison.Ordinal),
            "скачивание идёт в файл с маркером попытки: " + download);
        Assert.True(download.Contains(".part", StringComparison.Ordinal), "временный файл помечен как .part");
        Assert.True(download.Contains("mv -f", StringComparison.Ordinal),
            "на место файл попадает только после успешного скачивания: " + download);
    }

    [Fact]
    [Trait("Purpose", "Когда свежие ключи не скачались нигде, берутся файлы прошлого прогона с узла")]
    public async Task CachedKeysAreUsedWhenDownloadsFail()
    {
        var node = new FakeKeysSessions { Download = DownloadBehaviour.Fail, Cached = true };

        var step = Step(node, localDelay: null, localFails: true, sources: [TelegramKeysSource.FromNode(node.Node)]);

        await step.RunBodyAsync(CancellationToken.None);

        Check.NotNull(step.Keys, "ключи взяты из кэша узла");
        Assert.True(step.Result!.Contains("cache", StringComparison.Ordinal),
            "итог шага говорит, что ключи из кэша: " + step.Result);
    }

    [Fact]
    [Trait("Purpose", "Ни один источник не дал ключей — ошибка перечисляет все причины")]
    public async Task FailureListsEverySource()
    {
        var node = new FakeKeysSessions { Download = DownloadBehaviour.Fail };

        var step = Step(node, localDelay: null, localFails: true, sources: [TelegramKeysSource.FromNode(node.Node)]);

        var exception = await Assert.ThrowsAsync<DeploymentException>(() => step.RunBodyAsync(CancellationToken.None));

        Assert.True(exception.Message.Contains("this workstation", StringComparison.Ordinal) == false,
            "локального источника в этом наборе нет: " + exception.Message);
        Assert.True(exception.Message.Contains("node «B»", StringComparison.Ordinal),
            "в ошибке назван узел-источник: " + exception.Message);
    }

    /// <summary>Шаг с подменённым HTTP-скачиванием: сеть в тестах не нужна.</summary>
    /// <param name="localDelay">Задержка рабочей машины; null — отвечает только по отмене.</param>
    private static TelegramKeysStep Step(
        FakeKeysSessions sessions,
        TimeSpan? localDelay,
        bool localFails = false,
        TaskCompletionSource? localCancelled = null,
        IReadOnlyList<TelegramKeysSource>? sources = null,
        Task? waitBeforeLocalAnswer = null)
    {
        var step = new TelegramKeysStep(
            sources ?? [TelegramKeysSource.Local(), TelegramKeysSource.FromNode(sessions.Node)],
            sessions,
            new TelegramKeysStepOptions { CommandTimeout = TimeSpan.FromSeconds(5) });

        step.Downloader = async (url, cancellationToken) =>
        {
            if (localFails)
                throw new InvalidOperationException("нет сети до core.telegram.org");

            if (localDelay is null)
            {
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    localCancelled?.TrySetResult();

                    throw;
                }
            }
            else if (localDelay > TimeSpan.Zero)
            {
                await Task.Delay(localDelay.Value, cancellationToken);
            }

            // Ждём, пока вторая попытка действительно начнёт скачивание. Так тест проверяет
            // поведение («проигравшее скачивание снимается»), а не порядок потоков.
            if (waitBeforeLocalAnswer is not null)
                await waitBeforeLocalAnswer.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

            return url == Consts.Endpoints.TelegramProxySecret ? Secret : Config;
        };

        return step;
    }

    private static async Task<bool> Completed(Task task) =>
        await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(10))) == task;

    /// <summary>Как ведёт себя скачивание на узле.</summary>
    internal enum DownloadBehaviour
    {
        /// <summary>Заканчивается успешно и сразу.</summary>
        Succeed,

        /// <summary>Висит, пока его не убьют (как медленный curl).</summary>
        Hang,

        /// <summary>Падает: на узле нет связи с core.telegram.org.</summary>
        Fail,
    }

    /// <summary>
    /// Реестр сессий фальшивого узла: одна общая сессия и отдельные соединения для убийства.
    /// </summary>
    internal sealed class FakeKeysSessions : ISshSessions
    {
        private readonly object _sharedGate = new();
        private readonly TaskCompletionSource _killed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _downloadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public FakeKeysSessions() => Node = new VpsViewModels { Title = "B", PublicAddress = "198.51.100.20" };

        public VpsViewModels Node { get; }

        public DownloadBehaviour Download { get; init; } = DownloadBehaviour.Succeed;

        /// <summary>На узле лежат ключи прошлого прогона.</summary>
        public bool Cached { get; init; }

        /// <summary>Скачивание в этом прогоне прошло успешно: файлы появились на узле.</summary>
        public bool Downloaded { get; private set; }

        /// <summary>Файлы ключей есть на узле — скачанные сейчас или оставшиеся с прошлого прогона.</summary>
        public bool FilesReady => Cached || Downloaded;

        public SshSessionsOptions Options { get; } = new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));

        /// <summary>Все команды, которые дошли до узла.</summary>
        public List<string> Commands { get; } = [];

        /// <summary>Команда скачивания: по ней видно маркер и перенос файла на место.</summary>
        public string? DownloadCommand { get; private set; }

        public bool SawDownload => DownloadCommand is not null;

        /// <summary>Скачивание было остановлено через отдельное соединение.</summary>
        public bool Killed => _killed.Task.IsCompleted;

        /// <summary>
        /// Скачивание на узле действительно началось.
        /// </summary>
        /// <remarks>
        /// Нужен тестам как точка синхронизации: второй источник может ответить мгновенно
        /// и отменить эту попытку раньше, чем она дойдёт до команды скачивания. Тогда проверка
        /// «проигравшее скачивание убито» зависела бы от планировщика потоков, а не от логики.
        /// </remarks>
        public Task DownloadStarted => _downloadStarted.Task;

        public IRemoteSession Session(VpsViewModels node) => new KeysSession(this, _sharedGate);

        public IRemoteSession Connect(VpsViewModels node) => new KeysSession(this, new object());

        public IRemoteSession? Find(VpsViewModels node) => null;

        public void AbortAll() { }

        /// <summary>Отмечает, что скачивание убито, и отпускает висящую команду.</summary>
        private void Kill() => _killed.TrySetResult();

        /// <summary>Отмечает, что команда скачивания дошла до узла.</summary>
        private void MarkDownloadStarted() => _downloadStarted.TrySetResult();

        /// <summary>Отмечает, что скачивание прошло успешно: файлы появились на узле.</summary>
        private void MarkDownloaded() => Downloaded = true;

        /// <summary>Одно соединение: как и настоящее, выполняет команды по одной.</summary>
        private sealed class KeysSession : IRemoteSession
        {
            private readonly FakeKeysSessions _owner;
            private readonly object _gate;

            public KeysSession(FakeKeysSessions owner, object gate) => (_owner, _gate) = (owner, gate);

            public SshEndpoint Endpoint { get; } = new("198.51.100.20", 22, "root");

            public string? HostKeyFingerprint => null;

            public SshPrivileges Privileges => SshPrivileges.Root("root");

            public SshCommandResult Run(string command, TimeSpan? timeout = null)
            {
                lock (_gate)
                {
                    lock (_owner.Commands)
                        _owner.Commands.Add(command);

                    return Execute(command);
                }
            }

            public string ReadText(string path) => "";

            public bool Exists(string path) => false;

            public void EnsureDirectory(string path) { }

            public void WriteFile(string path, byte[] content) { }

            public void WriteText(string path, string content) { }

            public void Dispose() { }

            private SshCommandResult Execute(string command)
            {
                // Порядок важен: и проверка инструмента, и скачивание начинаются с `if`,
                // поэтому их различаем по содержимому, а не по первому слову команды.
                if (command.Contains("command -v curl", StringComparison.Ordinal))
                    return Result(command, 0, "curl");

                if (command.Contains("pkill", StringComparison.Ordinal))
                {
                    _owner.Kill();

                    return Ok(command);
                }

                if (command.Contains(".part", StringComparison.Ordinal))
                    return Download(command);

                if (command.Contains("base64", StringComparison.Ordinal))
                    return Base64(command);

                return Ok(command);
            }

            private SshCommandResult Download(string command)
            {
                _owner.DownloadCommand = command;
                _owner.MarkDownloadStarted();

                switch (_owner.Download)
                {
                    case DownloadBehaviour.Fail:
                        return Result(command, 1, "", "curl: (7) Failed to connect");

                    case DownloadBehaviour.Hang:
                        // Висит, пока не придёт pkill по отдельному соединению.
                        _owner.WaitForKill();

                        return Result(command, 1, "", "killed");

                    default:
                        // Успешное скачивание: перенос на место прошёл, файлы теперь есть.
                        _owner.MarkDownloaded();

                        return Ok(command);
                }
            }

            private SshCommandResult Base64(string command)
            {
                if (!_owner.FilesReady)
                    return Ok(command);

                var content = command.Contains(Consts.Files.ProxySecret, StringComparison.Ordinal)
                    ? Secret
                    : Config;

                return Result(command, 0, Convert.ToBase64String(content));
            }

            private static SshCommandResult Ok(string command) => Result(command, 0, "");

            private static SshCommandResult Result(string command, int exitCode, string output, string error = "") =>
                new(command, exitCode, output, error, TimeSpan.Zero);
        }

        /// <summary>Ждёт убийства: висящая команда отпускается только через <see cref="Kill"/>.</summary>
        private void WaitForKill()
        {
            if (!_killed.Task.Wait(TimeSpan.FromSeconds(20)))
                throw new TimeoutException("скачивание на узле не было убито: pkill не пришёл");
        }
    }
}
