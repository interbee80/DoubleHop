using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DoubleHop.Core.Deployment.Format;
using DoubleHop.Core.Deployment.Validation;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Awg;

/// <summary>
/// Собирает конфиг AWG-сервиса для узла A: интерфейс, на который подключаются клиенты.
/// </summary>
/// <remarks>
/// <para>
/// Сервис — это входная точка: клиенты приходят на UDP-порт A, получают адрес из подсети
/// сервиса (<see cref="AmneziaAwgServiceViewModels.ServerAddress"/>), а их трафик шаг
/// маршрутизации заворачивает в туннель, чтобы выйти в интернет уже на узле B.
/// </para>
/// <para>
/// В конфиге нет <c>PostUp</c>/<c>PostDown</c>: маршрутизация и NAT делаются отдельным шагом,
/// где их видно в карточке, можно проверить и повторно применить. Прятать их в файл —
/// значит терять их из виду при разборе «почему не работает».
/// </para>
/// </remarks>
public static class AwgServiceConfigBuilder
{
    /// <summary>Собирает конфиг сервиса. При нехватке данных бросает с перечнем проблем.</summary>
    /// <param name="service">Сервис AmneziaWG из проекта.</param>
    /// <param name="directoryRoot">Корень каталогов интерфейсов на узле.</param>
    public static AwgServiceConfig Build(AmneziaAwgServiceViewModels service, string directoryRoot)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryRoot);

        var problems = Validate(service);

        if (problems.Count > 0)
            throw new InvalidOperationException(Localizer.T("Error.Builder.ServiceNotConfigured") + string.Join("; ", problems));

        var config = service.AmneziaConfig;
        var server = service.Peer;
        var interfaceName = config.Interface.Trim();
        var directory = $"{directoryRoot.TrimEnd('/')}/{interfaceName}";
        var path = $"{directory}/{interfaceName}.conf";
        var subnet = Network.CidrOf(server.Address)!;

        var builder = new StringBuilder();

        builder.AppendLine("[Interface]");

        // Серверная сторона сервиса — это Peer: его адрес в клиентской подсети и его ключи.
        builder.AppendLine($"PrivateKey = {server.PrivateKey.Trim()}");
        builder.AppendLine($"Address = {server.Address.Trim()}");
        builder.AppendLine($"ListenPort = {service.PublicPort.ToString(CultureInfo.InvariantCulture)}");

        // MTU и обфускация — те же поля, что у туннеля: клиент обязан совпасть с сервером.
        AwgConfigWriter.AppendMtu(builder, config);
        AwgConfigWriter.AppendObfuscation(builder, config);

        foreach (var peer in service.Peers)
        {
            builder.AppendLine();

            if (!string.IsNullOrWhiteSpace(peer.Title))
                builder.AppendLine($"# {peer.Title.Trim()}");

            builder.AppendLine("[Peer]");
            builder.AppendLine($"PublicKey = {peer.PublicKey.Trim()}");
            builder.AppendLine($"AllowedIPs = {Network.HostOf(peer.Address)}/32");

            // PSK общий на сервис: он обязан совпасть у клиента и сервера, иначе handshake
            // пройдёт, а пакеты не расшифруются. Клиенту он попадает в конфиг шаринга.
            if (PresharedKey(service) is { } psk)
                builder.AppendLine($"PresharedKey = {psk}");
        }

        // Хеш считается по той же строке, что уезжает на узел: переводы строк приводятся
        // к LF до хеширования, иначе на Linux-узле хеш никогда бы не совпал с моделью.
        var content = LineEndings.Lf(builder.ToString());

        return new AwgServiceConfig(interfaceName, directory, path, content, HashText.Sha256Hex(content), subnet);
    }

    /// <summary>Проверяет, из чего можно собрать конфиг сервиса. Пустой список — всё есть.</summary>
    public static IReadOnlyList<string> Validate(AmneziaAwgServiceViewModels service)
    {
        ArgumentNullException.ThrowIfNull(service);

        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(service.AmneziaConfig.Interface))
            problems.Add(Localizer.T("Error.Awg.InterfaceMissing"));

        if (service.PublicPort == 0)
            problems.Add(Localizer.T("Error.Awg.PublicPortMissing"));

        if (!Network.IsValid(service.Peer.Address))
            problems.Add(Localizer.F("Error.Awg.AddressInvalid", ("address", service.Peer.Address)));

        if (string.IsNullOrWhiteSpace(service.Peer.PrivateKey))
            problems.Add(Localizer.T("Error.Awg.PrivateKeyMissing"));

        if (service.PresharedKey is { Length: > 0 } presharedKey && !IsPresharedKey(presharedKey.Trim()))
            problems.Add(Localizer.T("Error.Awg.PresharedKeyInvalid"));

        foreach (var peer in service.Peers)
        {
            if (string.IsNullOrWhiteSpace(peer.PublicKey))
                problems.Add(Localizer.F("Error.Awg.PeerPublicKeyMissing", ("peer", peer.Title)));

            if (!Network.IsValid(peer.Address))
                problems.Add(Localizer.F("Error.Awg.PeerAddressInvalid", ("peer", peer.Title), ("address", peer.Address)));
        }

        return problems;
    }

    /// <summary>
    /// PSK сервиса в том виде, в каком он идёт в конфиги; null — ключа нет.
    /// </summary>
    /// <remarks>
    /// Один и тот же ключ пишется в серверный конфиг и в клиентский (шаринг): как только
    /// они разойдутся, handshake пройдёт, а трафик перестанет расшифровываться — самая
    /// неочевидная поломка из возможных.
    /// </remarks>
    public static string? PresharedKey(AmneziaAwgServiceViewModels service) =>
        string.IsNullOrWhiteSpace(service.PresharedKey) ? null : service.PresharedKey.Trim();

    /// <summary>PSK — 32 байта в base64 (44 символа с «=»), как у WireGuard.</summary>
    private static bool IsPresharedKey(string value) =>
        value.Length == 44 && Convert.TryFromBase64String(value, new byte[32], out var written) && written == 32;
}
