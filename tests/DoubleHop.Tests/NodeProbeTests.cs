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
/// Опрос узла: загрузка и контейнеры одним SSH-подключением.
/// </summary>
/// <remarks>
/// Проверяется главное обещание <see cref="NodeProbe"/> — «одна команда на узел» — и то,
/// что помеченные строки docker не мешают разбору ресурсов, а ответ <c>/proc</c> не
/// принимается за состояние контейнера.
/// </remarks>
public sealed class NodeProbeTests
{
    private const string Resources =
        """
        CPU 1000 0 500 8000 500 0 0 0 0 0
        MEMTOTAL 8000000
        MEMAVAIL 6000000
        DISK 100000000 25000000
        """;

    private static VpsViewModels Node() => new() { Title = "A", PublicAddress = "198.51.100.10" };

    private static NodeWorkload Workload(string container) =>
        new(container, container, ProtocolType.VLess, 443, false, true);

    [Fact]
    [Trait("Purpose", "Одна команда приносит и загрузку, и состояние контейнеров")]
    public void SingleCommandCarriesBoth()
    {
        var output = Resources + "\nDOCKER /doublehop-vless-a|true|running";
        var sessions = new SequenceSessions(output);

        var snapshot = new NodeProbe(sessions).Measure(Node(), [Workload("doublehop-vless-a")]);

        Check.Equal(1, sessions.Commands.Count, "подключение одно");
        Assert.True(snapshot.Reachable, snapshot.Problem);
        Assert.NotNull(snapshot.Resources);
        Check.Equal(25.0, snapshot.Resources!.MemoryUsedPercent, "память прочитана");
        Check.Equal(ContainerHealth.Running, snapshot.Containers["doublehop-vless-a"].Health, "контейнер прочитан");
    }

    [Fact]
    [Trait("Purpose", "Загрузка процессора считается по прошлому замеру, а не показывается нулём")]
    public void SecondMeasureComputesCpu()
    {
        var sessions = new SequenceSessions(
            Resources + "\nDOCKER /c|true|running",
            """
            CPU 1100 0 500 8900 500 0 0 0 0 0
            MEMTOTAL 8000000
            MEMAVAIL 4000000
            DISK 100000000 75000000
            DOCKER /c|true|running
            """);

        var probe = new NodeProbe(sessions);
        var node = Node();

        var first = probe.Measure(node, [Workload("c")]);
        var second = probe.Measure(node, [Workload("c")]);

        Assert.Null(first.Resources!.CpuPercent);
        // 100 занятых тиков из 1000 — 10 %.
        Check.Equal(10.0, second.Resources!.CpuPercent!.Value, "загрузка процессора");
        Check.Equal(ContainerHealth.Running, second.Containers["c"].Health, "контейнер прочитан");
    }

    [Fact]
    [Trait("Purpose", "Строка docker не принимается за замер: метка отделяет её от ответа /proc")]
    public void DockerLinesDoNotBreakResources()
    {
        // Docker печатает статус, который не должен попасть в разбор ресурсов.
        var output = Resources + "\nDOCKER /c|false|exited";

        var snapshot = new NodeProbe(new SequenceSessions(output)).Measure(Node(), [Workload("c")]);

        Assert.NotNull(snapshot.Resources);
        Check.Equal(25.0, snapshot.Resources!.DiskUsedPercent, "диск прочитан");
        Check.Equal(ContainerHealth.Stopped, snapshot.Containers["c"].Health, "контейнер остановлен");
    }

    [Fact]
    [Trait("Purpose", "Без работы узел всё равно замеряется: команда опроса не падает на пустом списке")]
    public void EmptyWorkloadsStillMeasureResources()
    {
        var sessions = new SequenceSessions(Resources);

        var snapshot = new NodeProbe(sessions).Measure(Node(), []);

        Assert.True(snapshot.Reachable, snapshot.Problem);
        Assert.NotNull(snapshot.Resources);
        Check.Equal(0, snapshot.Containers.Count, "контейнеров не спрашивали");
    }

    [Fact]
    [Trait("Purpose", "Недоступный узел — это Unknown по всем контейнерам, а не Missing")]
    public void UnreachableNodeGivesUnknown()
    {
        var sessions = new SequenceSessions("") { Fail = true };

        var snapshot = new NodeProbe(sessions).Measure(Node(), [Workload("c")]);

        Assert.False(snapshot.Reachable, "причина названа");
        Assert.Null(snapshot.Resources);
        Check.Equal(ContainerHealth.Unknown, snapshot.Containers["c"].Health, "состояние неизвестно");
    }

    [Fact]
    [Trait("Purpose", "Причина отказа узла доходит до обработчика: молчаливое «нет данных» бесполезно")]
    public void ErrorIsReported()
    {
        var sessions = new SequenceSessions("") { Throw = new InvalidOperationException("нет доступа") };
        Exception? reported = null;

        var snapshot = new NodeProbe(sessions).Measure(Node(), [Workload("c")], (_, error) => reported = error);

        Assert.NotNull(reported);
        Check.Equal("нет доступа", reported!.Message, "причина передана");
        Assert.False(snapshot.Reachable, "снимок помечен как недоступный");
    }

    [Fact]
    [Trait("Purpose", "Строго: команда опроса действительно одна и содержит и /proc, и docker")]
    public void CommandContainsBothParts()
    {
        var command = NodeProbe.Command([Workload("doublehop-vless-a")]);

        Assert.Contains("/proc/stat", command, StringComparison.Ordinal);
        Assert.Contains("docker inspect", command, StringComparison.Ordinal);
        Assert.Contains(NodeProbe.StatusMarker, command, StringComparison.Ordinal);
    }

    /// <summary>Сессии-заглушки: отдают заранее заданные ответы по очереди и считают подключения.</summary>
    private sealed class SequenceSessions : ISshSessions
    {
        private readonly Queue<string> _answers;
        private string _last = "";

        public SequenceSessions(params string[] answers) =>
            _answers = new Queue<string>(answers);

        public List<string> Commands { get; } = [];

        /// <summary>Все вызовы заканчиваются неуспешным кодом.</summary>
        public bool Fail { get; init; }

        /// <summary>Подключение бросает это исключение.</summary>
        public Exception? Throw { get; init; }

        public SshSessionsOptions Options { get; } = SshSessionsOptions.Default;

        public IRemoteSession Session(VpsViewModels node) => Connect(node);

        public IRemoteSession Connect(VpsViewModels node) => Throw is { } exception
            ? throw exception
            : new FakeSession(this);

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
            private readonly SequenceSessions _owner;

            public FakeSession(SequenceSessions owner) => _owner = owner;

            public SshEndpoint Endpoint { get; } = new("198.51.100.10", 22, "root");

            public string? HostKeyFingerprint => null;

            public SshPrivileges Privileges { get; } = SshPrivileges.Root("root");

            public SshCommandResult Run(string command, TimeSpan? timeout = null)
            {
                _owner.Commands.Add(command);

                return new SshCommandResult(
                    command,
                    _owner.Fail ? 1 : 0,
                    _owner.Next(),
                    "",
                    TimeSpan.Zero);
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
