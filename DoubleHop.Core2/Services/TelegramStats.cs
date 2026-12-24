using System;
using System.Collections.Generic;
using System.Linq;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Models;
using DoubleHop.Core2.Models.Services;

namespace DoubleHop.Core2.Services;

/// <summary>
/// Порты статистики <c>mtproto-proxy</c> (<c>-p</c>) по сервисам Telegram на узлах проекта.
/// </summary>
/// <remarks>
/// <para>
/// Порт статистики слушается в сети узла, поэтому два прокси Telegram на одном узле с одним
/// значением не уживутся: второй либо не займёт порт, либо упадёт, а сервис снаружи будет
/// выглядеть поднятым. Оригинальные скрипты Amnezia разводят его руками (mtproxy — 2398,
/// tproxy — 8888), но полагаться на разные значения по умолчанию нельзя: два MTProto
/// на одном узле всё равно совпали бы.
/// </para>
/// <para>
/// Раздача живёт отдельно от <see cref="Deployment.PipeBuilder"/>: сборщик пайпа строит граф,
/// а правило «порт на узле не повторяется» проверяется тестом и используется в одном месте.
/// </para>
/// </remarks>
internal static class TelegramStats
{
    /// <summary>
    /// Порт статистики для каждого сервиса, которому он нужен: ключ — идентификатор сервиса.
    /// </summary>
    /// <remarks>
    /// Порядок обхода — по названию, затем по идентификатору: порт не должен зависеть от того,
    /// в каком порядке сервисы попали в файл проекта. Порт отдельного сервиса всё равно может
    /// измениться, если рядом появился сосед с «меньшим» названием, — это перезапуск
    /// контейнера, а не поломка: данные сервиса от порта статистики не зависят.
    /// </remarks>
    public static Dictionary<Guid, ushort> PortsOf(ProjectViewModel? project)
    {
        var ports = new Dictionary<Guid, ushort>();

        if (project is null)
            return ports;

        var groups = (project.Services ?? [])
            .Where(service => service.On)
            .Where(service => ServiceKinds.TryGet(service.Protocol, out var kind) && kind.NeedsTelegramKeys)
            .Select(service => (Service: service, Host: HostOf(service)))
            .Where(pair => pair.Host is not null)
            .GroupBy(pair => pair.Host!.Id);

        foreach (var group in groups)
        {
            var ordered = group
                .OrderBy(pair => pair.Service.Title, StringComparer.Ordinal)
                .ThenBy(pair => pair.Service.Id)
                .ToArray();

            for (var index = 0; index < ordered.Length; index++)
                ports[ordered[index].Service.Id] = (ushort)(Consts.Network.TelegramStatsPortBase + index);
        }

        return ports;
    }

    /// <summary>Узел, на котором будет работать контейнер сервиса; null — размещение не задано.</summary>
    /// <remarks>
    /// У протоколов, чей контейнер стоит на входе (AmneziaWG), это сторона A туннеля;
    /// у остальных — сторона B. В прямом режиме узел один, и он же хозяин контейнера.
    /// </remarks>
    public static VpsViewModels? HostOf(AbstractServiceViewModels service) =>
        service.ServiceRoute switch
        {
            VpsViewModels direct => direct,
            TunnelViewModels { On: true } tunnel =>
                ServiceKinds.TryGet(service.Protocol, out var kind) && kind.Location == ServiceLocation.Entry
                    ? tunnel.VpsA
                    : tunnel.VpsB,
            _ => null,
        };
}
