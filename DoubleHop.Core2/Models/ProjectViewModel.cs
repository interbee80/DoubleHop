using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net;
using System.Text.Json.Serialization;
using DoubleHop.Core2.Heplers;
using DoubleHop.Core2.Models.Services;
using DoubleHop.Core2.Mvvm;

namespace DoubleHop.Core2.Models;

public class ProjectViewModel: ObservableObject
{
    public string Name { get; set => SetProperty(ref field, value); } = "DOUBLE_HOP";

    /// <summary>
    /// Версия схемы файла. Маршрут сервиса (<c>ServiceRouteId</c>) добавлен как
    /// необязательное поле: файлы прежнего формата читаются без изменений, поэтому версия
    /// не менялась — иначе старые проекты пришлось бы конвертировать без причины.
    /// </summary>
    public Version SchemaVersion { get; } = new Version(3, 0, 0);
    
    [JsonInclude]
    public AbstractServiceViewModels[] Services { get; protected set; } = []; 
    
    [JsonInclude]
    public TunnelViewModels[] Tunnels { get; protected set; } = [];
    
    [JsonInclude]
    public VpsViewModels[] Vps { get; protected set; } = [];

    [JsonIgnore]
    public ObservableCollection<AbstractProtocolViewModels> AllNodes { get; }

    public T[] Cast<T>() =>
        AllNodes.Where(x => x is T).Cast<T>().ToArray();

    private void Bind(IEnumerable<AbstractProtocolViewModels> nodes)
    {
        foreach (var node in nodes)
            node.Parent = this;
    }
    
    private void UnBind(IEnumerable<AbstractProtocolViewModels> nodes)
    {
        foreach (var node in nodes)
            node.Parent = null;
    }
          
    
    public void ResolveLinks()
    {
        Bind(AllNodes);

        // Поиск безопасный: ссылка на узел или туннель, которого в проекте нет, — обычное
        // дело (запись правили руками или удалили узел). Падать из-за этого нельзя:
        // идентификатор остаётся в модели, и повторная запись не теряет связь.
        var vpsById = Vps.GroupBy(node => node.Id).ToDictionary(group => group.Key, group => group.First());
        var tunnelsById = Tunnels.GroupBy(tunnel => tunnel.Id).ToDictionary(group => group.Key, group => group.First());

        foreach (var tunnel in Tunnels)
        {
            if (tunnel.VpsA is null && tunnel.VpsAId is { } vpsAId && vpsById.TryGetValue(vpsAId, out var client))
                tunnel.VpsA = client;

            if (tunnel.VpsB is null && tunnel.VpsBId is { } vpsBId && vpsById.TryGetValue(vpsBId, out var server))
                tunnel.VpsB = server;
        }

        foreach (var service in Services)
        {
            ResolveRoute(service, tunnelsById, vpsById);

            if (service is AmneziaAwgServiceViewModels amneziaAwgService)
            {
                amneziaAwgService.Peer.Parent = this;
                foreach (var peerViewModel in amneziaAwgService.Peers)
                {
                    peerViewModel.Parent = this;
                }
            }
            
        }
    }

    /// <summary>
    /// Восстанавливает маршрут сервиса по идентификатору из файла.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Основное поле — <see cref="AbstractServiceViewModels.ServiceRouteId"/>: сначала ищем
    /// среди туннелей, потом среди узлов (идентификаторы уникальны). Если его нет, читаем
    /// legacy-поля прежних форматов: <c>TunnelId</c> — только среди туннелей, <c>DirectVpsId</c> —
    /// только среди узлов. После связывания legacy-поля обнуляются: обратно в файл они больше
    /// не пишутся, и при следующем сохранении проект мигрирует на одно поле.
    /// </para>
    /// <para>
    /// Ненайденная ссылка — не ошибка: маршрут остаётся пустым, а проверка конфигурации скажет
    /// об этом словами. Падать на загрузке из-за удалённого узла нельзя.
    /// </para>
    /// </remarks>
    private static void ResolveRoute(
        AbstractServiceViewModels service,
        IReadOnlyDictionary<Guid, TunnelViewModels> tunnelsById,
        IReadOnlyDictionary<Guid, VpsViewModels> vpsById)
    {
        if (service.ServiceRoute is null && service.ServiceRouteId is { } routeId)
        {
            if (tunnelsById.TryGetValue(routeId, out var tunnel))
                service.ServiceRoute = tunnel;
            else if (vpsById.TryGetValue(routeId, out var node))
                service.ServiceRoute = node;
        }

        // Legacy-поля: порядок прежний — прямое размещение важнее туннеля. Записи с двумя
        // legacy-полями могла оставить только промежуточная версия, и открываться они должны
        // так же, как открывались раньше.
#pragma warning disable CS0618 // legacy-чтение старых файлов — единственное место, где оно нужно
        if (service.ServiceRoute is null && service.DirectVpsId is { } legacyDirectId
            && vpsById.TryGetValue(legacyDirectId, out var legacyNode))
            service.ServiceRoute = legacyNode;

        if (service.ServiceRoute is null && service.TunnelId is { } legacyTunnelId
            && tunnelsById.TryGetValue(legacyTunnelId, out var legacyTunnel))
            service.ServiceRoute = legacyTunnel;

        // Больше не пишутся: при сохранении в файле будет только ServiceRouteId.
        service.TunnelId = null;
        service.DirectVpsId = null;
#pragma warning restore CS0618
    }

    public void RebuildCollections()
    {
        Services = Cast<AbstractServiceViewModels>().ToArray();
        Tunnels = Cast<TunnelViewModels>().ToArray();
        Vps = Cast<VpsViewModels>().ToArray();
        
        OnPropertyChanged(nameof(Services));
        OnPropertyChanged(nameof(Tunnels));
        OnPropertyChanged(nameof(Vps));
    }

    public ProjectViewModel()
    {
        AllNodes = new(
            Services.Cast<AbstractProtocolViewModels>().Union(Tunnels).Union(Vps));
        AllNodes.CollectionChanged += (_, e) =>
        {
            Bind(e.NewItems?.Cast<AbstractProtocolViewModels>() ?? []);
            UnBind(e.OldItems?.Cast<AbstractProtocolViewModels>() ?? []);
            RebuildCollections();
        };
    }

}