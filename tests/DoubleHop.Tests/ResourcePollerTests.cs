using System;
using System.Collections.Generic;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Models;
using DoubleHop.Core.Monitoring;
using DoubleHop.Core.Ssh;

namespace DoubleHop.Tests;

/// <summary>
/// Замер загрузки узлов без UI: узел отдаёт ответ команды, поллер считает проценты.
/// </summary>
/// <remarks>
/// Проверяется то, чем пользуются и настольное, и мобильное приложение: разбор ответа,
/// расчёт загрузки CPU по двум замерам и то, что недоступный узел не роняет опрос.
/// </remarks>
public sealed class ResourcePollerTests
{
    private const string First =
        """
        CPU 1000 0 500 8000 500 0 0 0 0 0
        MEMTOTAL 8000000
        MEMAVAIL 6000000
        DISK 100000000 25000000
        """;

    private const string Second =
        """
        CPU 1100 0 500 8900 500 0 0 0 0 0
        MEMTOTAL 8000000
        MEMAVAIL 4000000
        DISK 100000000 75000000
        """;

    private static VpsViewModels Node() => new() { Title = "A", PublicAddress = "198.51.100.10" };

    [Fact]
    [Trait("Purpose", "Первый замер даёт память и диск, но не загрузку процессора")]
    public void FirstMeasureHasNoCpu()
    {
        var poller = new ResourcePoller(new FakeSessions(First));

        var resources = poller.Measure(Node());

        Assert.NotNull(resources);
        Assert.Null(resources!.CpuPercent);
        Check.Equal(25.0, resources.MemoryUsedPercent, "память: 2 из 8 ГБ");
        Check.Equal(25.0, resources.DiskUsedPercent, "диск: четверть");
    }

    [Fact]
    [Trait("Purpose", "Второй замер даёт загрузку процессора по приращению счётчиков")]
    public void SecondMeasureComputesCpu()
    {
        var sessions = new FakeSessions(First, Second);
        var poller = new ResourcePoller(sessions);
        var node = Node();

        _ = poller.Measure(node);
        var second = poller.Measure(node);

        Assert.NotNull(second);
        // Прирост: 100 занятых тиков из 1000 — 10 %.
        Check.Equal(10.0, second!.CpuPercent!.Value, "загрузка процессора");
        Check.Equal(50.0, second.MemoryUsedPercent, "память выросла до половины");
    }

    [Fact]
    [Trait("Purpose", "Каждый узел считается отдельно: чужой прошлый замер не влияет")]
    public void NodesAreCountedSeparately()
    {
        var sessions = new FakeSessions(First, Second);
        var poller = new ResourcePoller(sessions);
        var first = Node();
        var second = new VpsViewModels { Title = "B", PublicAddress = "198.51.100.20" };

        _ = poller.Measure(first);
        var other = poller.Measure(second);

        Assert.NotNull(other);
        Assert.Null(other!.CpuPercent); // у второго узла это первый замер
    }

    [Fact]
    [Trait("Purpose", "Недоступный узел не роняет опрос: null и причина в обработчике")]
    public void UnreachableNodeReturnsNull()
    {
        var poller = new ResourcePoller(new FakeSessions(First) { Fail = true });
        Exception? reported = null;

        var resources = poller.Measure(Node(), (_, exception) => reported = exception);

        Assert.Null(resources);
        Assert.NotNull(reported);
        Check.Equal("узел недоступен", reported!.Message, "причина передана обработчику");
    }

    [Fact]
    [Trait("Purpose", "Неуспешный код команды или мусор в ответе — это отсутствие данных, а не исключение")]
    public void FailedCommandGivesNoData()
    {
        var poller = new ResourcePoller(new FakeSessions("мусор в ответе"));

        Assert.Null(poller.Measure(Node()));
    }

    [Fact]
    [Trait("Purpose", "Forget сбрасывает прошлый замер: после перезагрузки узла CPU снова неизвестен")]
    public void ForgetResetsCpuBaseline()
    {
        var sessions = new FakeSessions(First, Second);
        var poller = new ResourcePoller(sessions);
        var node = Node();

        _ = poller.Measure(node);
        poller.Forget(node);
        var afterForget = poller.Measure(node);

        Assert.NotNull(afterForget);
        Assert.Null(afterForget!.CpuPercent);
    }

    [Fact]
    [Trait("Purpose", "Отмена до подключения не выдаётся за недоступность узла и не открывает SSH")]
    public void CancelledMeasureThrowsInsteadOfReportingFailure()
    {
        var sessions = new FakeSessions(First);
        var poller = new ResourcePoller(sessions);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Отмена — это «уже не нужно», а не «узел не ответил»: иначе экран показал бы
        // ложную причину, а вызывающий не смог бы отличить её от настоящего отказа связи.
        Assert.Throws<OperationCanceledException>(() => poller.Measure(Node(), token: cancellation.Token));

        Check.Equal(0, sessions.Opened, "отменённый замер не должен открывать соединение");
    }

    [Fact]
    [Trait("Purpose", "Таймаут сессии остаётся недоступностью узла, а не отменой")]
    public void SessionTimeoutIsStillUnavailable()
    {
        var poller = new ResourcePoller(new FakeSessions(First) { Timeout = true });

        // Без токена отмены истёкший таймаут — обычная недоступность: экран покажет причину.
        Assert.Null(poller.Measure(Node()));
    }

    /// <summary>Сессии-заглушки: отдают заранее заданные ответы по очереди.</summary>
    private sealed class FakeSessions : ISshSessions
    {
        private readonly Queue<string> _answers;
        private string _last = "";

        public FakeSessions(params string[] answers) => _answers = new Queue<string>(answers);

        /// <summary>Соединение падает, как у недоступного узла.</summary>
        public bool Fail { get; init; }

        /// <summary>Команда не успевает: сессия отвечает истечением таймаута.</summary>
        public bool Timeout { get; init; }

        /// <summary>Сколько раз открывали соединение: отменённый замер не должен открывать его вовсе.</summary>
        public int Opened { get; private set; }

        public SshSessionsOptions Options { get; } = SshSessionsOptions.Default;

        public IRemoteSession Session(VpsViewModels node) => Connect(node);

        public IRemoteSession Connect(VpsViewModels node)
        {
            if (Fail)
                throw new InvalidOperationException("узел недоступен");

            Opened++;

            return new FakeSession(this);
        }

        public IRemoteSession? Find(VpsViewModels node) => null;

        public void AbortAll()
        {
        }

        private string Next()
        {
            if (_answers.Count > 0)
                _last = _answers.Dequeue();

            return _last;
        }

        private sealed class FakeSession : IRemoteSession
        {
            private readonly FakeSessions _owner;

            public FakeSession(FakeSessions owner) => _owner = owner;

            public SshEndpoint Endpoint { get; } = new("198.51.100.10", 22, "root");

            public string? HostKeyFingerprint => null;

            public SshPrivileges Privileges { get; } = SshPrivileges.Root("root");

            public SshCommandResult Run(string command, TimeSpan? timeout = null)
            {
                if (_owner.Timeout)
                    throw new OperationCanceledException("истёк таймаут команды");

                var output = _owner.Next();

                return new SshCommandResult(command, 0, output, "", TimeSpan.Zero);
            }

            public string ReadText(string path) => "";

            public bool Exists(string path) => false;

            public void EnsureDirectory(string path)
            {
            }

            public void WriteFile(string path, byte[] content)
            {
            }

            public void WriteText(string path, string content)
            {
            }

            public void Dispose()
            {
            }
        }
    }
}
