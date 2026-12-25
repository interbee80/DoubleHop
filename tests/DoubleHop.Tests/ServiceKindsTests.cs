using System;
using System.Collections.Generic;
using System.Linq;
using DoubleHop.Core.Deployment;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Steps;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Models.Sharing;
using DoubleHop.Core.Serialization;
using DoubleHop.Core.Services;

namespace DoubleHop.Tests;

/// <summary>
/// Реестр протоколов: один список на всё решение вместо семи мест со своими перечнями.
/// </summary>
/// <remarks>
/// Тесты держат именно «одно место»: протокол, описанный строкой в реестре, обязан быть
/// виден сериализации, ключу имени контейнера, проверке конфигурации, шарингу и сборщику
/// пайпа. Если кто-то снова заведёт свой список, эти проверки разойдутся.
/// </remarks>
[Collection(LocalizationCollection.Name)]
public class ServiceKindsTests
{
    public ServiceKindsTests()
    {
        // Сообщения сборщиков конфигов приходят из файла языка — берём эталонный английский.
        TestLanguage.EnsureEnglish();
    }

    [Fact]
    [Trait("Purpose", "Каждый зарегистрированный протокол описан полностью и фабрика даёт свой тип")]
    public void EveryKindIsComplete()
    {
        var problems = new List<string>();

        foreach (var kind in ServiceKinds.All)
        {
            if (string.IsNullOrWhiteSpace(kind.Title))
                problems.Add($"{kind.Protocol}: пустое название для меню");

            if (string.IsNullOrWhiteSpace(kind.ContainerKey))
                problems.Add($"{kind.Protocol}: пустой ключ имени контейнера");

            if (!typeof(AbstractServiceViewModels).IsAssignableFrom(kind.ModelType))
                problems.Add($"{kind.Protocol}: тип {kind.ModelType.Name} не является сервисом");

            var created = kind.Create();

            if (!kind.ModelType.IsInstanceOfType(created))
                problems.Add($"{kind.Protocol}: фабрика вернула {created.GetType().Name}");

            if (created.Protocol != kind.Protocol)
                problems.Add($"{kind.Protocol}: модель сообщает протокол {created.Protocol}");

            if (Consts.Markers.ServiceType(kind.Protocol) != kind.ContainerKey)
                problems.Add($"{kind.Protocol}: имя контейнера расходится с Consts.Markers.ServiceType");

            if (kind.CreateStep is null)
                problems.Add($"{kind.Protocol}: не задан сборщик шага");

            if (kind.StepType is null || !typeof(AbstractPipeStep).IsAssignableFrom(kind.StepType))
                problems.Add($"{kind.Protocol}: тип шага не является шагом пайпа");
        }

        Check.NoProblems(problems, "реестр протоколов");
    }

    [Fact]
    [Trait("Purpose", "Реестр сериализации знает те же протоколы, что и реестр сервисов")]
    public void RegistryMatchesSerialization()
    {
        var problems = new List<string>();

        foreach (var kind in ServiceKinds.All)
        {
            if (!ProtocolRegistry.Protocols.TryGetValue(kind.Protocol, out var type))
            {
                problems.Add($"{kind.Protocol}: нет в ProtocolRegistry.Protocols");
                continue;
            }

            if (type != kind.ModelType)
                problems.Add($"{kind.Protocol}: ProtocolRegistry знает {type.Name}, реестр — {kind.ModelType.Name}");

            if (ProtocolRegistry.ProtocolOf(kind.ModelType) != kind.Protocol)
                problems.Add($"{kind.ModelType.Name}: обратный поиск дал другой протокол");
        }

        Check.Equal(ServiceKinds.All.Count, ProtocolRegistry.Protocols.Count,
            "количество протоколов в обоих реестрах");

        Check.NoProblems(problems, "согласованность реестров");
    }

    [Fact]
    [Trait("Purpose", "Пайп собирает шаг для каждого сервиса одним циклом, без switch по типам")]
    public void PipeBuildsStepForEveryService()
    {
        var project = TestGraph.ProjectWithAllServices();

        var steps = TestGraph.Flatten(new PipeBuilder().BuildDeploymentPipe(project, new TestGraph.NoSessions()));

        var problems = new List<string>();

        foreach (var service in project.Services)
        {
            var kind = ServiceKinds.For(service);

            var created = steps.Count(step => step.GetType() == kind.StepType);

            if (created != 1)
                problems.Add($"{kind.Protocol}: шагов {created}, ожидался один");
        }

        // Проброс портов строится для всех сервисов на стороне выхода.
        var forwards = steps.Count(step => step is PortForwardStep);
        var expected = ServiceKinds.All.Count(kind => kind.ForwardsPorts);

        Check.Equal(expected, forwards, "шагов проброса портов");
        Check.NoProblems(problems, "шаги сервисов в графе");
    }

    [Fact]
    [Trait("Purpose", "Проверка конфигурации спрашивает валидатор из реестра, а не свой switch")]
    public void ValidationComesFromRegistry()
    {
        var broken = new Sock5ServiceViewModels { Title = "Без логина", User = "", Password = "" };

        var problems = ServiceKinds.For(broken).Validate(broken);

        Assert.True(problems.Count > 0, "валидатор SOCKS5 обязан найти незаполненные логин и пароль");
        Assert.True(problems.Any(problem => problem.Contains("login", StringComparison.OrdinalIgnoreCase)),
            "в проблемах должно говориться про логин: " + string.Join(" | ", problems));
    }

    [Fact]
    [Trait("Purpose", "Шаринг берётся из реестра: ссылка и QR для протоколов со ссылкой")]
    public void SharesComeFromRegistry()
    {
        var project = TestGraph.ProjectWithAllServices();

        var socks5 = project.Services.OfType<Sock5ServiceViewModels>().Single();
        var shares = ShareFactory.For(socks5);

        Assert.True(shares.Count > 0, "у SOCKS5 должна быть ссылка для клиента");
        Assert.True(shares.Any(share => share.Kind == ShareKind.Link), "должна быть именно ссылка");
    }

    [Fact]
    [Trait("Purpose", "Незарегистрированный протокол — понятная ошибка, а не молчаливый пропуск")]
    public void UnknownProtocolIsReported()
    {
        var missing = (ProtocolType)999;

        Assert.False(ServiceKinds.TryGet(missing, out _), "неизвестного протокола быть не должно");

        var failed = false;

        try
        {
            _ = ServiceKinds.For(missing);
        }
        catch (ServiceKindMissingException)
        {
            failed = true;
        }

        Assert.True(failed, "ServiceKinds.For обязан бросить ServiceKindMissingException");
    }

    [Fact]
    [Trait("Purpose", "Связи в графе не изменились: ключи Telegram одни на узел, маршрутизация — по стороне")]
    public void GraphWiringIsPreserved()
    {
        var project = TestGraph.ProjectWithAllServices();
        var steps = TestGraph.Flatten(new PipeBuilder().BuildDeploymentPipe(project, new TestGraph.NoSessions()));

        // Ключи Telegram: один шаг на узел, кормит ровно прокси Telegram и никого больше.
        // Ожидаемый набор берётся из флагов реестра: новый протокол с NeedsTelegramKeys
        // попадёт сюда сам, а не выпадет из проверки.
        var keys = steps.OfType<TelegramKeysStep>().Single();
        var fed = keys.GetDependentSteps()
            .Select(step => step.GetType().Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        var expected = ServiceKinds.All
            .Where(kind => kind.NeedsTelegramKeys)
            .Select(kind => kind.StepType.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Check.Equal(string.Join("|", expected), string.Join("|", fed),
            "кого кормят внешние ключи Telegram");

        // Контейнер на узле A живёт вместе с маршрутизацией: без неё его трафик никуда не уходит.
        foreach (var kind in ServiceKinds.All.Where(kind => kind.Location == ServiceLocation.Entry))
        {
            var step = steps.Single(item => item.GetType() == kind.StepType);

            Assert.True(step.DependsOn.Any(dependency => dependency is TunnelRoutingStep),
                $"{step.Title}: шаг на узле A обязан ждать маршрутизацию");
        }

        // Проброс портов на узле A ждёт маршрутизацию со своей стороны.
        var forwards = steps.OfType<PortForwardStep>().SelectMany(step => step.DependsOn).ToArray();

        Assert.True(forwards.OfType<TunnelRoutingStep>().Any(), "проброс ждёт маршрутизацию");
    }
}
