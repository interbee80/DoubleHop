using System;
using DoubleHop.Core2.Enums;
using DoubleHop.Core2.Services;
using DoubleHop.Core2.Ssh;

namespace DoubleHop.Core2.Deployment.Firewall;

/// <summary>Команды ufw, которые нужны и туннельным, и прямым сервисам.</summary>
/// <remarks>
/// Правила помечаются комментарием: по нему шаг находит свои прежние правила и снимает их,
/// не трогая чужие. Это единственное место, где такие команды собираются, поэтому
/// туннельный и прямой режимы не разойдутся в формате.
/// </remarks>
internal static class UfwRules
{
    /// <summary>
    /// Снимает прежние правила по пометке в комментарии.
    /// </summary>
    /// <remarks>
    /// Номера строк в <c>ufw status numbered</c> съезжают после каждого удаления, поэтому
    /// удаляем в обратном порядке. <c>true</c> в конце — чтобы отсутствие правил не считалось
    /// ошибкой: на первом прогоне снимать нечего.
    /// </remarks>
    public static string RemoveOldRules(string comment) =>
        "for n in $(ufw status numbered 2>/dev/null | grep -F " + RemotePath.Quote(comment) +
        " | awk -F'[][ ]+' '{print $2}' | sort -rn); do ufw --force delete \"$n\" >/dev/null 2>&1; done; true";

    /// <summary>Правило «порт открыт для всех» — порт, на который приходят клиенты.</summary>
    public static string AllowPort(ushort port, string transport, string comment) =>
        "ufw allow " + port.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" + transport +
        " comment " + RemotePath.Quote(comment);

    /// <summary>Транспорт порта протокола для правила ufw: «udp» или «tcp».</summary>
    public static string TransportOf(ProtocolType protocol) =>
        ServiceKinds.Transport(protocol) == NetProtocol.Udp ? "udp" : "tcp";
}
