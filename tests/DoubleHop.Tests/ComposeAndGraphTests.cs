using System;
using System.Collections.Generic;
using System.Linq;
using DoubleHop.Core2.Deployment;
using DoubleHop.Core2.Deployment.Docker;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Deployment.Steps;
using DoubleHop.Core2.Models;
using DoubleHop.Core2.Models.Services;
using DoubleHop.Core2.Services;

namespace DoubleHop.Tests;

/// <summary>
/// Шаблон compose и состав графа пайпа: то, что определяет, какие команды уйдут на узлы.
/// </summary>
public class ComposeAndGraphTests
{
    [Fact]
    [Trait("Purpose", "Пустые секции compose не пишутся: файл не содержит мусорных ключей")]
    public void EmptyComposeSectionsAreOmitted()
    {
        var spec = ComposeFiles.Spec(new ComposeContainer
        {
            ServiceName = "bare",
            Image = "image:1",
            ContainerName = "doublehop-bare",
        });

        foreach (var section in new[]
                 {
                     "ports:", "entrypoint:", "environment:", "volumes:", "devices:", "cap_add:", "command:",
                     "network_mode",
                 })
        {
            Assert.False(spec.Contains(section, StringComparison.Ordinal),
                $"у контейнера без этих полей ключа «{section}» в файле быть не должно:\n{spec}");
        }

        Assert.True(spec.Contains("    image: \"image:1\"", StringComparison.Ordinal), "образ пишется в кавычках");
        Assert.True(spec.Contains("    restart: unless-stopped", StringComparison.Ordinal), "политика перезапуска по умолчанию");
    }

    [Fact]
    [Trait("Purpose", "Все заданные секции compose попадают в файл: порты, точка входа, окружение, том, TUN, команда")]
    public void FullComposeContainsEverySection()
    {
        var spec = ComposeFiles.Spec(new ComposeContainer
        {
            ServiceName = "full",
            Image = "image:2",
            ContainerName = "doublehop-full",
            NetworkMode = "host",
            CapAdd = ["NET_ADMIN"],
            Ports = ["8080:80/tcp"],
            Volumes = ["/opt/doublehop/full:/data:ro"],
            Entrypoint = ["/bin/sh", "/opt/amnezia/start.sh"],
            Environment = [("STATS_PORT", "8888")],
            TunDevice = "/dev/net/tun",
            Command = "awg-quick up /etc/x.conf && exec tail -f /dev/null",
        });

        Assert.True(spec.Contains("    network_mode: host", StringComparison.Ordinal), "сеть узла");
        Assert.True(spec.Contains("      - \"NET_ADMIN\"", StringComparison.Ordinal), "права на сеть");
        Assert.True(spec.Contains("      - \"8080:80/tcp\"", StringComparison.Ordinal), "порт в кавычках");
        Assert.True(spec.Contains("      - \"/dev/net/tun:/dev/net/tun\"", StringComparison.Ordinal), "устройство TUN");
        Assert.True(spec.Contains("      - \"/opt/doublehop/full:/data:ro\"", StringComparison.Ordinal), "том с правами ro");
        Assert.True(spec.Contains("      STATS_PORT: \"8888\"", StringComparison.Ordinal), "переменная окружения");
        Assert.True(spec.Contains("      - \"/bin/sh\"", StringComparison.Ordinal), "точка входа");
        Assert.True(spec.Contains("      - \"-c\"", StringComparison.Ordinal), "команда через sh -c");

        // Число секций проверяем по отступу: каждая пишется один раз.
        Check.Equal(1, TestGraph.CountOf(spec, "    ports:"), "секция ports");
        Check.Equal(1, TestGraph.CountOf(spec, "    volumes:"), "секция volumes");
    }

    [Fact]
    [Trait("Purpose", "Состояние контейнера: пересоздавать нужно, только если описание разошлось или он не жив")]
    public void ContainerStateDecidesWhetherToRecreate()
    {
        const string spec = "hash-current";

        Assert.True(new ContainerState(spec, Running: true, Exists: true, ComposeProject: "p").IsReady(spec),
            "жив и описание совпадает — делать нечего");
        Assert.False(new ContainerState(spec, Running: false, Exists: true, ComposeProject: "p").IsReady(spec),
            "остановленный контейнер не готов");
        Assert.False(new ContainerState("hash-old", Running: true, Exists: true, ComposeProject: "p").IsReady(spec),
            "другое описание — пересоздать");
        Assert.False(new ContainerState(null, Running: true, Exists: true, ComposeProject: "p").IsReady(spec),
            "файла compose нет — описание неизвестно");
    }

    [Fact]
    [Trait("Purpose", "Граф начинается с проверки конфигурации, и все шаги достижимы из неё")]
    public void GraphStartsWithConfigCheckAndIsReachableFromIt()
    {
        var project = TestGraph.ProjectWithAllServices();
        var root = new PipeBuilder().BuildDeploymentPipe(project, new TestGraph.NoSessions());

        var entry = root.GetDependentSteps().Single();

        Check.Equal("ConfigCheckStep", entry.GetType().Name, "первый шаг после корня");
        Check.Equal(1, root.GetDependentSteps().Length, "от корня идёт ровно один шаг");

        var steps = TestGraph.Flatten(root);

        // Достижимость, а не «у шага есть зависимость»: шаг, подключённый к корню мимо
        // проверки конфигурации, прошёл бы проверку непустого DependsOn.
        var fromEntry = TestGraph.Flatten(entry);

        Check.Equal(steps.Count - 1, fromEntry.Count, "все шаги, кроме корня, достижимы из ConfigCheckStep");
        Assert.True(fromEntry.All(step => !ReferenceEquals(step, root)),
            "корень не должен достигаться из проверки конфигурации");
    }

    [Fact]
    [Trait("Purpose", "Уборка образов включается настройкой: без неё шага prune в графе нет")]
    public void PruneStepDependsOnOption()
    {
        var project = TestGraph.ProjectWithAllServices();

        var withPrune = TestGraph.Flatten(new PipeBuilder().BuildDeploymentPipe(project, new TestGraph.NoSessions()));
        Assert.True(withPrune.Any(step => step is DockerPruneStep), "по умолчанию уборка в графе есть");

        var withoutPrune = TestGraph.Flatten(new PipeBuilder().BuildDeploymentPipe(project, new TestGraph.NoSessions(),
            new DeploymentOptions { PruneImages = false }));

        Assert.False(withoutPrune.Any(step => step is DockerPruneStep), "с PruneImages = false шага уборки нет");

        // Остальной граф от этого не меняется: те же шаги сервисов.
        Check.Equal(ServiceKinds.All.Count,
            withoutPrune.Count(step => ServiceKinds.All.Any(kind => step.GetType() == kind.StepType)),
            "сервисные шаги без уборки");
    }

    [Fact]
    [Trait("Purpose", "Обязательные зависимости шагов сервисов задаются флагами реестра, а не перечислением типов")]
    public void ServiceStepsWaitForTheirPrerequisites()
    {
        var project = TestGraph.ProjectWithAllServices();
        var steps = TestGraph.Flatten(new PipeBuilder().BuildDeploymentPipe(project, new TestGraph.NoSessions()));

        // Образ ждёт любой шаг сервиса, ключи — только тот протокол, которому они нужны.
        // Перебор идёт по реестру: новый протокол проверяется сам, без правки теста.
        foreach (var kind in ServiceKinds.All)
        {
            var step = steps.Single(item => item.GetType() == kind.StepType);

            Assert.True(step.DependsOn.Any(dependency => dependency is PullImageStep),
                $"{step.Title}: ждёт образ узла");

            if (kind.NeedsTelegramKeys)
            {
                Assert.True(step.DependsOn.Any(dependency => dependency is TelegramKeysStep),
                    $"{step.Title}: ждёт ключи Telegram");
            }
            else
            {
                Assert.True(step.DependsOn.All(dependency => dependency is not TelegramKeysStep),
                    $"{step.Title}: ключи Telegram ему не нужны");
            }
        }
    }
}
