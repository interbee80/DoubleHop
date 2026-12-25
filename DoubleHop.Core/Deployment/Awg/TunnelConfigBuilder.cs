using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DoubleHop.Core.Deployment.Format;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Validation;
using DoubleHop.Core.Models;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Awg;

/// <summary>
/// Собирает конфиги AmneziaWG для обеих сторон туннеля.
/// </summary>
/// <remarks>
/// <para>
/// Роли сторон: <b>B — сервер</b>, он слушает <see cref="TunnelViewModels.ListenPort"/>
/// и адресуется по публичному адресу своего узла; <b>A — клиент</b>, он ходит на этот адрес
/// и держит соединение живым (PersistentKeepalive), потому что входящих не принимает.
/// </para>
/// <para>
/// Ключи и адреса берутся из сторон туннеля (<see cref="TunnelViewModels.PeerA"/>,
/// <see cref="TunnelViewModels.PeerB"/>), параметры обфускации — из
/// <see cref="TunnelViewModels.AmneziaConfig"/>, публичный адрес сервера — из узла
/// <see cref="TunnelViewModels.VpsB"/>.
/// </para>
/// <para>
/// В <c>[Interface]</c> попадает и MTU из модели: без явной строки <c>awg-quick</c> подставил
/// бы свой 1420, и значение из настроек ни на что бы не влияло.
/// </para>
/// <para>
/// В AllowedIPs попадает адрес пира как хост (/32), даже если в модели он записан сетью /24:
/// маршрут нужен до конкретного адреса, а не до всей подсети.
/// </para>
/// </remarks>
public static class TunnelConfigBuilder
{
    /// <summary>Порт по умолчанию, если в модели он не задан.</summary>
    public const ushort DefaultListenPort = Consts.Network.TunnelPort;

    /// <summary>Как часто клиент подтверждает свой адрес в NAT сервера.</summary>
    private const int PersistentKeepalive = Consts.Network.PersistentKeepaliveSeconds;

    /// <summary>Проверяет, из чего вообще можно собрать туннель. Пустой список — всё есть.</summary>
    public static IReadOnlyList<string> Validate(TunnelViewModels tunnel)
    {
        ArgumentNullException.ThrowIfNull(tunnel);

        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(tunnel.AmneziaConfig.Interface))
            problems.Add(Localizer.T("Error.Tunnel.InterfaceMissing"));

        if (tunnel.ListenPort == 0)
            problems.Add(Localizer.T("Error.Tunnel.PortMissing"));

        if (tunnel.VpsA is null)
            problems.Add(Localizer.T("Error.Tunnel.SideAMissing"));

        if (tunnel.VpsB is null)
            problems.Add(Localizer.T("Error.Tunnel.SideBMissing"));

        if (tunnel.VpsA is { } a && tunnel.VpsB is { } b)
        {
            if (ReferenceEquals(a, b))
                problems.Add(Localizer.T("Error.Tunnel.SameNode"));

            if (string.IsNullOrWhiteSpace(b.PublicAddress))
                problems.Add(Localizer.T("Error.Tunnel.SideBAddressMissing"));
        }

        problems.AddRange(ValidatePeer(tunnel.PeerA, "A"));
        problems.AddRange(ValidatePeer(tunnel.PeerB, "B"));

        if (problems.Count == 0 && Network.HostOf(tunnel.PeerA.Address) == Network.HostOf(tunnel.PeerB.Address))
            problems.Add(Localizer.T("Error.Tunnel.SameTunnelAddress"));

        return problems;
    }

    /// <summary>Собирает конфиги обеих сторон. При нехватке данных бросает с перечнем проблем.</summary>
    /// <param name="tunnel">Туннель из проекта.</param>
    /// <param name="directoryRoot">
    /// Корень каталогов интерфейсов: файл интерфейса ложится в свой подкаталог
    /// (<c>{корень}/{iface}/{iface}.conf</c>), чтобы интерфейсы не делили один каталог.
    /// </param>
    /// <param name="extraAllowedFromA">
    /// Клиентские подсети AWG-сервисов, которые приходят со стороны A. Сторона B обязана
    /// разрешить их в <c>AllowedIPs</c> — иначе выбросит пакеты клиентов как чужие.
    /// </param>
    public static TunnelConfigPlan Build(
        TunnelViewModels tunnel,
        string directoryRoot,
        IReadOnlyCollection<string>? extraAllowedFromA = null)
    {
        ArgumentNullException.ThrowIfNull(tunnel);
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryRoot);

        var problems = Validate(tunnel);
        if (problems.Count > 0)
            throw new InvalidOperationException(Localizer.T("Steps.TunnelSetup.NotConfigured") + string.Join("; ", problems));

        var interfaceName = tunnel.AmneziaConfig.Interface.Trim();
        var listenPort = tunnel.ListenPort == 0 ? DefaultListenPort : tunnel.ListenPort;

        var directory = $"{directoryRoot.TrimEnd('/')}/{interfaceName}";
        var path = $"{directory}/{interfaceName}.conf";

        var client = BuildContent(tunnel, TunnelSide.A, listenPort,
            $"{Network.HostOf(tunnel.VpsB!.PublicAddress)}:{listenPort}", extraAllowed: null);

        var server = BuildContent(tunnel, TunnelSide.B, listenPort, endpoint: null,
            extraAllowed: extraAllowedFromA);

        return new TunnelConfigPlan(
            interfaceName,
            directory,
            listenPort,
            new TunnelSideConfig(TunnelSide.A, path, client, HashText.Sha256Hex(client)),
            new TunnelSideConfig(TunnelSide.B, path, server, HashText.Sha256Hex(server)));
    }

    /// <summary>Содержимое конфига одной стороны в формате awg-quick.</summary>
    private static string BuildContent(
        TunnelViewModels tunnel,
        TunnelSide side,
        ushort listenPort,
        string? endpoint,
        IReadOnlyCollection<string>? extraAllowed)
    {
        var self = side == TunnelSide.A ? tunnel.PeerA : tunnel.PeerB;
        var peer = side == TunnelSide.A ? tunnel.PeerB : tunnel.PeerA;
        var config = tunnel.AmneziaConfig;

        var builder = new StringBuilder();
        builder.AppendLine("[Interface]");
        builder.AppendLine($"Address = {self.Address.Trim()}");
        builder.AppendLine($"PrivateKey = {self.PrivateKey.Trim()}");

        // Слушает только сервер — сторона B. Клиент A входящих не принимает.
        if (side == TunnelSide.B)
            builder.AppendLine($"ListenPort = {listenPort.ToString(CultureInfo.InvariantCulture)}");

        AwgConfigWriter.AppendMtu(builder, config);
        AwgConfigWriter.AppendObfuscation(builder, config);

        builder.AppendLine();
        builder.AppendLine("[Peer]");
        builder.AppendLine($"PublicKey = {peer.PublicKey.Trim()}");

        if (endpoint is not null)
            builder.AppendLine($"Endpoint = {endpoint}");

        // Пир A — это адрес самого узла, плюс (на стороне B) клиентские подсети сервисов,
        // которые живут за A и должны доезжать до интернета через B.
        var allowed = Network.HostOf(peer.Address) + "/32";

        if (extraAllowed is { Count: > 0 })
            allowed += ", " + string.Join(", ", extraAllowed.Where(network => !string.IsNullOrWhiteSpace(network)));

        builder.AppendLine($"AllowedIPs = {allowed}");

        if (side == TunnelSide.A)
            builder.AppendLine($"PersistentKeepalive = {PersistentKeepalive.ToString(CultureInfo.InvariantCulture)}");

        // LF, а не Environment.NewLine: конфиг читает awg-quick на Linux-узле, и \r в конце
        // строки значения — это «неверное значение», а не перевод строки.
        return LineEndings.Lf(builder.ToString());
    }

    private static IEnumerable<string> ValidatePeer(PeerViewModels peer, string side)
    {
        if (string.IsNullOrWhiteSpace(peer.Address))
            yield return Localizer.F("Error.Tunnel.SideAddressMissing", ("side", side));

        if (string.IsNullOrWhiteSpace(peer.PrivateKey))
            yield return Localizer.F("Error.Tunnel.SidePrivateKeyMissing", ("side", side));

        if (string.IsNullOrWhiteSpace(peer.PublicKey))
            yield return Localizer.F("Error.Tunnel.SidePublicKeyMissing", ("side", side));
    }
}
