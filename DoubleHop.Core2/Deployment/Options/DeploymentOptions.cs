using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>
/// Все настройки развёртывания в одном месте: по объекту на шаг плюс общий признак чистки.
/// </summary>
/// <remarks>
/// <para>
/// Раньше они передавались позиционно: у <c>BuildDeploymentPipe</c> было двадцать параметров,
/// у модели прогона — восемнадцать, а проверочный пайп вызывал сборку строкой из девятнадцати
/// <c>null</c>. Добавление шага означало правку трёх сигнатур и одного вызова с подсчётом
/// запятых, где легко переставить два соседних <c>null</c> и не заметить этого.
/// </para>
/// <para>
/// Здесь у каждого набора есть значение по умолчанию, поэтому вызов описывает только то,
/// что действительно меняется: <c>new DeploymentOptions { PruneImages = false }</c>.
/// Настройки SSH сюда не входят: сборщик пайпа получает уже готовые сессии, а создаёт их
/// тот, кто знает про таймауты подключения.
/// </para>
/// </remarks>
public sealed record DeploymentOptions
{
    /// <summary>Docker на узле: ставить ли, если его нет.</summary>
    public DockerStepOptions Docker { get; init; } = new();

    /// <summary>Свободное место на узле до начала работы.</summary>
    public DiskCheckStepOptions Disk { get; init; } = new();

    /// <summary>Брандмауэр: устанавливать ли ufw и включать ли его.</summary>
    public FirewallStepOptions Firewall { get; init; } = new();

    /// <summary>Правила ufw для портов туннеля и публичных портов сервисов.</summary>
    public FirewallPortsStepOptions FirewallPorts { get; init; } = new();

    /// <summary>Сброс наших контейнеров прошлых прогонов.</summary>
    public ContainerResetStepOptions ContainerReset { get; init; } = new();

    /// <summary>Образ из реестра.</summary>
    public PullImageStepOptions Pull { get; init; } = new();

    /// <summary>Уборка неиспользуемых образов.</summary>
    public PruneStepOptions Prune { get; init; } = new();

    /// <summary>Делать ли уборку образов вообще.</summary>
    public bool PruneImages { get; init; } = true;

    /// <summary>Туннель: каталоги, образ, команда, ожидание handshake.</summary>
    public TunnelStepOptions Tunnel { get; init; } = new();

    /// <summary>Маршрутизация клиентских подсетей через туннель.</summary>
    public TunnelRoutingStepOptions Routing { get; init; } = new();

    /// <summary>AWG-сервис: контейнер на узле A.</summary>
    public AwgContainerStepOptions AwgService { get; init; } = new();

    /// <summary>Telegram WebProxy (tproxy).</summary>
    public TproxyStepOptions Tproxy { get; init; } = new();

    /// <summary>Проброс публичных портов сервисов на узел B.</summary>
    public PortForwardStepOptions PortForward { get; init; } = new();

    /// <summary>Выход клиентского трафика в интернет на узле прямого сервиса (NAT и форвард).</summary>
    public DirectRoutingStepOptions DirectRouting { get; init; } = new();

    /// <summary>Внешние ключи Telegram.</summary>
    public TelegramKeysStepOptions TelegramKeys { get; init; } = new();

    /// <summary>MTProto-прокси.</summary>
    public MtprotoStepOptions Mtproto { get; init; } = new();

    /// <summary>SOCKS5-прокси.</summary>
    public Socks5StepOptions Socks5 { get; init; } = new();

    /// <summary>VLESS + Reality.</summary>
    public VlessStepOptions Vless { get; init; } = new();
}
