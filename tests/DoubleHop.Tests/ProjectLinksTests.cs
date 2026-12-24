using System;
using System.Reflection;
using DoubleHop.Core2.Models;
using DoubleHop.Core2.Models.Services;

namespace DoubleHop.Tests;

/// <summary>
/// Загрузка проекта: ссылки из JSON должны подставляться безопасно.
/// </summary>
/// <remarks>
/// <para>
/// Идентификаторы узлов и туннелей пишутся в файл отдельно от самих объектов, а свойства
/// с объектами помечены <c>[JsonIgnore]</c>: после загрузки объект пуст, идентификатор задан,
/// и его подставляет <c>ResolveLinks</c>. Файл могли поправить руками или узел удалить —
/// загрузка обязана это пережить, сохранив идентификатор для повторной записи.
/// </para>
/// <para>
/// Идентификаторы ставятся через непубличный сеттер: снаружи модели их задаёт только
/// десериализатор, а тест изображает именно состояние «сразу после загрузки».
/// </para>
/// </remarks>
public class ProjectLinksTests
{
    [Fact]
    [Trait("Purpose", "Ссылка на отсутствующий узел не должна ронять загрузку проекта")]
    public void MissingNodeReferenceIsIgnored()
    {
        var project = new ProjectViewModel();
        var tunnel = new TunnelViewModels { Title = "Туннель" };

        var missingA = Guid.NewGuid();
        var missingB = Guid.NewGuid();

        SetIdentifier(tunnel, nameof(TunnelViewModels.VpsAId), missingA);
        SetIdentifier(tunnel, nameof(TunnelViewModels.VpsBId), missingB);

        project.AllNodes.Add(tunnel);
        project.RebuildCollections();

        project.ResolveLinks();

        Assert.True(tunnel.VpsA is null && tunnel.VpsB is null, "несуществующие узлы подставляться не должны");
        Assert.True(tunnel.VpsAId == missingA && tunnel.VpsBId == missingB,
            "идентификаторы должны остаться: иначе повторная запись проекта потеряет связь");
    }

    [Fact]
    [Trait("Purpose", "Ссылка на отсутствующий туннель не должна ронять загрузку проекта")]
    public void MissingTunnelReferenceIsIgnored()
    {
        var project = new ProjectViewModel();
        var service = new Sock5ServiceViewModels { Title = "Прокси" };

        var missing = Guid.NewGuid();
        // nameof, а не строка: переименование свойства должно ломать тест, а не расходиться
        // с моделью. Подавление — только вокруг этого обращения к устаревшему члену.
#pragma warning disable CS0618
        SetIdentifier(service, nameof(AbstractServiceViewModels.TunnelId), missing);
#pragma warning restore CS0618

        project.AllNodes.Add(service);
        project.RebuildCollections();

        project.ResolveLinks();

        Assert.True(service.ServiceRoute is null, "несуществующий туннель подставляться не должен");
        Assert.True(service.ServiceRouteId is null, "маршрута нет — идентификатора маршрута тоже");
    }

    [Fact]
    [Trait("Purpose", "Существующие связи по идентификаторам подставляются как раньше")]
    public void ExistingReferencesAreResolved()
    {
        var client = new VpsViewModels { Title = "A" };
        var server = new VpsViewModels { Title = "B" };
        var tunnel = new TunnelViewModels { Title = "Туннель" };
        var service = new Sock5ServiceViewModels { Title = "Прокси" };

        SetIdentifier(tunnel, nameof(TunnelViewModels.VpsAId), client.Id);
        SetIdentifier(tunnel, nameof(TunnelViewModels.VpsBId), server.Id);
#pragma warning disable CS0618
        SetIdentifier(service, nameof(AbstractServiceViewModels.TunnelId), tunnel.Id);
#pragma warning restore CS0618

        var project = new ProjectViewModel();
        project.AllNodes.Add(client);
        project.AllNodes.Add(server);
        project.AllNodes.Add(tunnel);
        project.AllNodes.Add(service);
        project.RebuildCollections();

        project.ResolveLinks();

        Assert.True(ReferenceEquals(tunnel.VpsA, client), "узел A должен подставиться по идентификатору");
        Assert.True(ReferenceEquals(tunnel.VpsB, server), "узел B должен подставиться по идентификатору");
        Assert.True(ReferenceEquals(service.ServiceRoute, tunnel), "туннель сервиса должен подставиться");
        Assert.True(service.ServiceRouteId == tunnel.Id, "маршрут получает идентификатор найденного туннеля");
    }

    [Fact]
    [Trait("Purpose", "Дубликаты идентификаторов не ломают подстановку: побеждает первый")]
    public void DuplicateIdentifiersDoNotThrow()
    {
        var first = new VpsViewModels { Title = "Первый" };
        var duplicate = new VpsViewModels { Title = "Дубликат", Id = first.Id };

        var tunnel = new TunnelViewModels { Title = "Туннель" };
        SetIdentifier(tunnel, nameof(TunnelViewModels.VpsAId), first.Id);

        var project = new ProjectViewModel();
        project.AllNodes.Add(first);
        project.AllNodes.Add(duplicate);
        project.AllNodes.Add(tunnel);
        project.RebuildCollections();

        project.ResolveLinks();

        Assert.True(ReferenceEquals(tunnel.VpsA, first), "при дубликате подставляется первый найденный узел");
    }

    /// <summary>Ставит идентификатор через непубличный сеттер — как это делает десериализатор.</summary>
    private static void SetIdentifier(object model, string property, Guid value)
    {
        var setter = model
            .GetType()
            .GetProperty(property, BindingFlags.Public | BindingFlags.Instance)?
            .GetSetMethod(nonPublic: true);

        if (setter is null)
            throw new InvalidOperationException($"у {model.GetType().Name} нет сеттера свойства {property}");

        setter.Invoke(model, [value]);
    }
}
