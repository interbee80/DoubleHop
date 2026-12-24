using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>Как поднимать туннель на узлах.</summary>
/// <remarks>
/// Всё, что относится к контейнеру (образ, монтирование, команда, TUN), описано в
/// <see cref="AwgContainerStepOptions"/>: туннель и AWG-сервис собирают его одинаково.
/// Здесь только то, чем туннель отличается: свой проект compose и ожидание handshake
/// на обеих сторонах.
/// </remarks>
public sealed record TunnelStepOptions : AwgContainerStepOptions
{
    /// <summary>
    /// Имя файла compose в каталоге интерфейса. Каталог интерфейса — и проект compose:
    /// у каждого интерфейса свой файл и свой проект, поэтому интерфейсы не мешают друг другу.
    /// </summary>
    public string ComposeFileName { get; init; } = Consts.Files.ComposeFileName;

    /// <summary>Имя сервиса внутри compose-файла.</summary>
    public string ComposeServiceName { get; init; } = "tunnel";

    /// <summary>
    /// Команда контейнера на входной стороне (A): поднимает интерфейс и расширяет
    /// <c>AllowedIPs</c> пира B до всего IPv4.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Отдельно от <see cref="AwgContainerStepOptions.Command"/>: строка, разрешающая пиру
    /// «весь интернет», нужна только той стороне, за которой стоят клиенты. Серверу B она
    /// не только не нужна, но и вредна — он ходит в туннель только к адресу A.
    /// </para>
    /// <para>
    /// Подстановки: <c>{config}</c>, <c>{interface}</c>, <c>{peer}</c> (публичный ключ B),
    /// <c>{allowed}</c> (адрес B в туннеле плюс <see cref="Consts.Network.AllowedAllIpv4"/>).
    /// </para>
    /// </remarks>
    public string ClientCommand { get; init; } = Consts.Containers.AwgClientUpCommand;

    /// <summary>Сколько раз и с каким шагом ждать handshake после подъёма.</summary>
    public int HandshakeAttempts { get; init; } = 10;

    /// <summary>Пауза между проверками handshake.</summary>
    public TimeSpan HandshakeDelay { get; init; } = TimeSpan.FromSeconds(3);
}
