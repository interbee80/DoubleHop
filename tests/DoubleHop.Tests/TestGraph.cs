using System;
using System.Collections.Generic;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Deployment.Ssh;
using DoubleHop.Core2.Deployment.Steps;
using DoubleHop.Core2.Models;
using DoubleHop.Core2.Models.Services;
using DoubleHop.Core2.Services;
using DoubleHop.Core2.Ssh;

namespace DoubleHop.Tests;

/// <summary>
/// Общая оснастка тестов графа: проект со всеми протоколами, обход графа, фейковые сессии.
/// </summary>
/// <remarks>
/// <para>
/// Помощники нужны сразу нескольким наборам тестов — и граф пайпа, и реестр протоколов,
/// и настройки развёртывания проверяют один и тот же сценарий «туннель и по сервису каждого
/// протокола». Пока это лежало копиями по файлам, правка <c>PipeBuilder</c> или
/// <c>ProjectViewModel</c> расходилась бы по копиям, и один из тестов молча начал бы
/// проверять не тот сценарий.
/// </para>
/// <para>
/// Оснастка внутренняя: снаружи сборки тестов она не нужна и в продукт не попадает.
/// </para>
/// </remarks>
internal static class TestGraph
{
    /// <summary>
    /// Проект с туннелем между двумя узлами и по одному сервису каждого протокола из реестра.
    /// </summary>
    /// <remarks>
    /// Публичные порты у сервисов разные: иначе проверка занятости ругалась бы на сами
    /// тестовые данные, и падение выглядело бы как ошибка графа.
    /// </remarks>
    public static ProjectViewModel ProjectWithAllServices()
    {
        // Туннель берём из общей фикстуры: адреса, ключи и узлы заданы в одном месте.
        var tunnel = Tunnel();

        var project = new ProjectViewModel();
        project.AllNodes.Add(tunnel.VpsA!);
        project.AllNodes.Add(tunnel.VpsB!);
        project.AllNodes.Add(tunnel);

        var index = 0;

        foreach (var kind in ServiceKinds.All)
        {
            var service = kind.Create();
            service.Title = $"{kind.Title}-{++index}";
            service.ServiceRoute = tunnel;
            service.PublicPort = (ushort)(20000 + index * 10);

            if (service is PortForwardServiceViewModels forward)
                forward.TargetPort = (ushort)(30000 + index * 10);

            if (service is AmneziaAwgServiceViewModels awg)
            {
                awg.Peer.Address = "10.20.20.1/24";
                awg.Peer.GenerateKey();
            }

            project.AllNodes.Add(service);
        }

        project.RebuildCollections();

        return project;
    }

    /// <summary>Обход графа от корня: корень и все шаги, достижимые по зависимым связям.</summary>
    public static IReadOnlyList<AbstractPipeStep> Flatten(AbstractPipeStep root)
    {
        var steps = new List<AbstractPipeStep>();
        var queue = new Queue<AbstractPipeStep>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var step = queue.Dequeue();

            if (steps.Contains(step))
                continue;

            steps.Add(step);

            foreach (var child in step.GetDependentSteps())
                queue.Enqueue(child);
        }

        return steps;
    }

    /// <summary>
    /// Туннель между двумя узлами с корректными адресами сторон и ключами.
    /// </summary>
    /// <param name="mtu">MTU в модели; 0 — оставить значение по умолчанию.</param>
    /// <param name="listenPort">Порт туннеля; 0 — оставить значение по умолчанию.</param>
    public static TunnelViewModels Tunnel(ushort mtu = 0, ushort listenPort = 0)
    {
        var client = new VpsViewModels { Title = "A", PublicAddress = "198.51.100.10" };
        var server = new VpsViewModels { Title = "B", PublicAddress = "198.51.100.20" };

        var tunnel = new TunnelViewModels { Title = "Туннель", VpsA = client, VpsB = server };
        tunnel.PeerA.Address = "10.10.10.1/24";
        tunnel.PeerB.Address = "10.10.10.2/24";
        tunnel.PeerA.GenerateKey();
        tunnel.PeerB.GenerateKey();

        if (mtu > 0)
            tunnel.AmneziaConfig.Mtu = mtu;

        if (listenPort > 0)
            tunnel.ListenPort = listenPort;

        return tunnel;
    }

    /// <summary>AWG-сервис на готовом туннеле: свой интерфейс, публичный порт и сторона сервиса.</summary>
    public static AmneziaAwgServiceViewModels AwgService(
        TunnelViewModels tunnel,
        string @interface = "awg1",
        ushort publicPort = 51820)
    {
        var service = new AmneziaAwgServiceViewModels
        {
            Title = "AWG",
            PublicPort = publicPort,
            ServiceRoute = tunnel,
        };

        service.AmneziaConfig.Interface = @interface;
        service.Peer.Address = "10.20.20.1/24";
        service.Peer.GenerateKey();

        return service;
    }

    /// <summary>Сколько раз фрагмент встречается в тексте — для проверок «секция одна».</summary>
    public static int CountOf(string text, string fragment)
    {
        var count = 0;
        var index = 0;

        while ((index = text.IndexOf(fragment, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += fragment.Length;
        }

        return count;
    }

    /// <summary>
    /// Сессии для тестов, где пайп только строится: подключение — ошибка теста.
    /// </summary>
    /// <remarks>
    /// Если проверка графа случайно сходит на узел, лучше явное падение с подсказкой,
    /// чем таймаут сети внутри теста.
    /// </remarks>
    public sealed class NoSessions : ISshSessions
    {
        public SshSessionsOptions Options { get; } = new(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30));

        public IRemoteSession Session(VpsViewModels node) =>
            throw new InvalidOperationException(
                $"тест не должен подключаться к узлу «{node.Title}»: граф только строится");

        public IRemoteSession Connect(VpsViewModels node) =>
            throw new InvalidOperationException(
                $"тест не должен подключаться к узлу «{node.Title}»: граф только строится");

        public IRemoteSession? Find(VpsViewModels node) => null;

        public void AbortAll() { }
    }
}
