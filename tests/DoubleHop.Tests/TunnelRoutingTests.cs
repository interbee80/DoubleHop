using System;
using System.Linq;
using DoubleHop.Core2.Deployment.Awg;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Deployment.Steps;
using DoubleHop.Core2.Models;
using DoubleHop.Core2.Models.Services;
using DoubleHop.Core2.Ssh;

namespace DoubleHop.Tests;

/// <summary>
/// Туннельный режим: то, без чего «подключился, а интернета нет».
/// </summary>
/// <remarks>
/// <para>
/// Три расхождения, найденные на живом стенде и закрытые здесь: клиентский трафик не
/// шифровался (у пира B был <c>AllowedIPs</c> только на адрес B в туннеле), ufw резал
/// пересылку политикой <c>deny (routed)</c> и на A, и на B, а осиротевший TUN после
/// аварии держал интерфейс и уводил контейнер в рестарт-цикл.
/// </para>
/// <para>
/// Проверяются именно строки команд: они уходят на узлы как есть, и ошибка в них видна
/// не компилятору, а человеку с телефоном в руке.
/// </para>
/// </remarks>
public class TunnelRoutingTests
{
    [Fact]
    [Trait("Purpose", "Сторона A расширяет AllowedIPs пира B, иначе пакеты клиентов не шифруются")]
    public void TunnelClientSideWidensPeerAllowedIps()
    {
        var tunnel = TestGraph.Tunnel();
        var plan = TunnelConfigBuilder.Build(tunnel, Consts.Paths.Awg, ["10.20.20.0/24"]);
        var options = new TunnelStepOptions();

        var client = TunnelSetupStep.ContainerCommand(tunnel, plan, options, TunnelSide.A);
        var server = TunnelSetupStep.ContainerCommand(tunnel, plan, options, TunnelSide.B);

        // Сторона A: подъём интерфейса, расширение пира и удержание контейнера.
        Assert.True(client.Contains("awg-quick up ", StringComparison.Ordinal),
            "A поднимает интерфейс: " + client);
        Assert.True(client.Contains(
                $"awg set awg0 peer '{tunnel.PeerB.PublicKey.Trim()}' allowed-ips '10.10.10.2/32,0.0.0.0/0'",
                StringComparison.Ordinal),
            "A разрешает пиру B весь IPv4 и сохраняет адрес B в туннеле: " + client);
        Assert.True(client.Contains("exec tail -f /dev/null", StringComparison.Ordinal),
            "A остаётся в foreground: " + client);
        Assert.True(client.StartsWith("if awg-quick up ", StringComparison.Ordinal),
            "падение awg-quick не должно маскироваться запуском tail: " + client);

        // Стороне B расширение не нужно и вредно: она ходит в туннель только к адресу A.
        Assert.False(server.Contains("awg set", StringComparison.Ordinal),
            "B не расширяет AllowedIPs: " + server);
        Assert.True(server.Contains("exec tail -f /dev/null", StringComparison.Ordinal), "B держит контейнер");
        Assert.True(server.Contains($"{Consts.Containers.AwgConfig.TrimEnd('/')}/awg0.conf", StringComparison.Ordinal),
            "обе стороны берут конфиг по одному пути: " + server);
    }

    [Fact]
    [Trait("Purpose", "Конфиг туннеля не содержит 0.0.0.0/0: маршруты в main трогать нельзя")]
    public void TunnelConfigKeepsNarrowAllowedIps()
    {
        var tunnel = TestGraph.Tunnel();
        var plan = TunnelConfigBuilder.Build(tunnel, Consts.Paths.Awg, ["10.20.20.0/24"]);

        // Расширение делается в рантайме (awg set), иначе awg-quick положил бы
        // default dev awg0 в main и узел A потерял бы интернет и SSH.
        Assert.False(plan.SideA.Content.Contains("0.0.0.0/0", StringComparison.Ordinal),
            "в конфиге стороны A не должно быть 0.0.0.0/0:\n" + plan.SideA.Content);
        Assert.True(plan.SideA.Content.Contains("AllowedIPs = 10.10.10.2/32", StringComparison.Ordinal),
            "адрес B в туннеле остаётся разрешённым");

        // Сервер разрешает подсеть клиентов, иначе выбрасывает их пакеты как чужие.
        Assert.True(plan.SideB.Content.Contains("10.20.20.0/24", StringComparison.Ordinal),
            "B разрешает клиентскую подсеть:\n" + plan.SideB.Content);
    }

    [Fact]
    [Trait("Purpose", "Маршрутизация разрешает пересылку клиентских подсетей в ufw на A и на B")]
    public void TunnelRoutingAllowsForwardingInUfw()
    {
        var clientSide = TunnelRoutingStep.ClientSideCommand(
            ["10.20.20.0/24"], "awg0", new TunnelRoutingStepOptions());

        var serverSide = TunnelRoutingStep.ServerSideCommand(["10.20.20.0/24"]);

        foreach (var (side, command) in new[] { ("A", clientSide), ("B", serverSide) })
        {
            Assert.True(command.Contains("ufw route allow from '10.20.20.0/24'", StringComparison.Ordinal),
                $"{side}: пересылка клиентской подсети разрешена в ufw: " + command);
            Assert.True(command.Contains("command -v ufw", StringComparison.Ordinal),
                $"{side}: если ufw нет, шаг не падает: " + command);
            Assert.True(command.Contains("sysctl -qw net.ipv4.ip_forward=1", StringComparison.Ordinal),
                $"{side}: форвардинг включён: " + command);
        }

        // Прежнее поведение на месте: policy-rule и таблица на A, MASQUERADE на B.
        Assert.True(clientSide.Contains("ip rule add from 10.20.20.0/24 lookup 100", StringComparison.Ordinal),
            "A: клиентская подсеть уходит в таблицу 100: " + clientSide);
        Assert.True(clientSide.Contains("dev 'awg0' table 100", StringComparison.Ordinal),
            "A: маршрут по умолчанию в туннель: " + clientSide);
        Assert.True(serverSide.Contains("-j MASQUERADE", StringComparison.Ordinal),
            "B: клиентский трафик маскируется в WAN: " + serverSide);
    }

    [Fact]
    [Trait("Purpose", "Проброс порта в туннель привязан к внешнему интерфейсу и разрешён в ufw")]
    public void PortForwardAllowsRoutingIntoTheTunnel()
    {
        var tunnel = TestGraph.Tunnel();

        var command = PortForwardStep.ClientSideCommand(
            [new PortForwardRule(443, 30003)], "10.10.10.2", tunnel, new PortForwardStepOptions());

        Assert.True(command.Contains(
                "-t nat -A PREROUTING -i \"$WAN\" -p tcp --dport 443", StringComparison.Ordinal),
            "DNAT цепляется только к пакетам с внешнего интерфейса: " + command);
        Assert.False(command.Contains("-A PREROUTING -p tcp --dport 443", StringComparison.Ordinal),
            "правило без -i перехватывало бы и HTTPS клиентов из туннеля: " + command);
        Assert.True(command.Contains("DNAT --to-destination 10.10.10.2:30003", StringComparison.Ordinal),
            "порт перенаправлен в туннель: " + command);
        Assert.True(command.Contains("[ -n \"$WAN\" ]", StringComparison.Ordinal),
            "пустой WAN — это ошибка, а не правило с пустым интерфейсом: " + command);
        Assert.True(command.Contains("-j MASQUERADE", StringComparison.Ordinal),
            "обратный трафик маскируется: " + command);
        Assert.True(command.Contains("ufw route allow out on 'awg0' to 10.10.10.2 port 30003 proto tcp",
                StringComparison.Ordinal),
            "пересылка в туннель разрешена в ufw точечно: " + command);
    }

    [Fact]
    [Trait("Purpose", "Сброс контейнеров чистит осиротевшие TUN и сокет AmneziaWG")]
    public void ContainerResetCleansStaleInterfaces()
    {
        var command = ContainerResetStep.ResetCommand(new ContainerResetStepOptions());

        Assert.True(command.Contains("docker rm -f", StringComparison.Ordinal),
            "контейнеры прошлых прогонов убираются: " + command);
        Assert.True(command.Contains($"for dir in {Consts.Paths.Awg}/*/", StringComparison.Ordinal),
            "чистим только интерфейсы из нашего корня AWG: " + command);
        Assert.True(command.Contains("ip link del \"$iface\"", StringComparison.Ordinal),
            "осиротевший TUN удаляется: " + command);
        Assert.True(command.Contains("/var/run/amneziawg/\"$iface\".sock", StringComparison.Ordinal),
            "сокет userspace-демона удаляется: " + command);
    }
}
