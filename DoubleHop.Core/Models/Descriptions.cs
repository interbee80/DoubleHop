namespace DoubleHop.Core.Models;

/// <summary>
/// Ключи подсказок к полям моделей: то, что видно в форме под каждым полем.
/// </summary>
/// <remarks>
/// <para>
/// Здесь больше нет текста — только ключи файлов языка вида
/// <c>Model.&lt;Группа&gt;.&lt;Поле&gt;.Description</c>. Сам текст лежит в
/// <c>Languages/en.json</c> и <c>Languages/ru.json</c>, а переводятся ключи конвертерами формы
/// (<c>DescriptionConverter</c> через <c>Localizer.TOr</c>), поэтому смена языка обновляет
/// подсказки без перезапуска.
/// </para>
/// <para>
/// Ключи собраны в одном месте, потому что одно и то же поле встречается в нескольких
/// моделях (адрес пира — у туннеля и у сервиса, секрет — у двух прокси): общий ключ гарантирует,
/// что объяснение не разойдётся. Так же обстоит дело с подписями — их ключи строятся как
/// <c>Model.&lt;Группа&gt;.&lt;Поле&gt;.Title</c> и стоят прямо в <c>[DisplayName]</c>.
/// </para>
/// <para>
/// Константы, а не свойства: <see cref="System.ComponentModel.DescriptionAttribute"/> требует
/// константу на этапе компиляции.
/// </para>
/// </remarks>
public static class Descriptions
{
    /// <summary>Поля SSH-доступа к узлу.</summary>
    public static class Ssh
    {
        public const string Host = "Model.Ssh.Host.Description";

        public const string Port = "Model.Ssh.Port.Description";

        public const string User = "Model.Ssh.User.Description";

        public const string AuthMethod = "Model.Ssh.AuthMethod.Description";

        public const string PrivateKeyPath = "Model.Ssh.PrivateKeyPath.Description";

        public const string Password = "Model.Ssh.Password.Description";

        public const string RootPassword = "Model.Ssh.RootPassword.Description";

        public const string HostKeyFingerprint = "Model.Ssh.HostKeyFingerprint.Description";

        public const string AllowUnknownHostKey = "Model.Ssh.AllowUnknownHostKey.Description";

        public const string UserHint = "Model.Ssh.UserHint.Description";
    }

    /// <summary>Поля узла VPS.</summary>
    public static class Vps
    {
        public const string PublicAddress = "Model.Vps.PublicAddress.Description";

        public const string ClientAddress = "Model.Vps.ClientAddress.Description";
    }

    /// <summary>Поля стороны туннеля (пира).</summary>
    public static class Peer
    {
        public const string Address = "Model.Peer.Address.Description";

        public const string PrivateKey = "Model.Peer.PrivateKey.Description";

        public const string PublicKey = "Model.Peer.PublicKey.Description";
    }

    /// <summary>Поля туннеля.</summary>
    public static class Tunnel
    {
        public const string ListenPort = "Model.Tunnel.ListenPort.Description";

        public const string Peers = "Model.Tunnel.Peers.Description";

        public const string VpsA = "Model.Tunnel.VpsA.Description";

        public const string VpsB = "Model.Tunnel.VpsB.Description";
    }

    /// <summary>Поля протокола AmneziaWG: обфускация и параметры интерфейса.</summary>
    public static class Amnezia
    {
        public const string Interface = "Model.Amnezia.Interface.Description";

        public const string Mtu = "Model.Amnezia.Mtu.Description";

        public const string Jc = "Model.Amnezia.Jc.Description";

        public const string Jmin = "Model.Amnezia.Jmin.Description";

        public const string Jmax = "Model.Amnezia.Jmax.Description";

        public const string S1 = "Model.Amnezia.S1.Description";

        public const string S2 = "Model.Amnezia.S2.Description";

        public const string S3 = "Model.Amnezia.S3.Description";

        public const string S4 = "Model.Amnezia.S4.Description";

        public const string H1 = "Model.Amnezia.H1.Description";

        public const string H2 = "Model.Amnezia.H2.Description";

        public const string H3 = "Model.Amnezia.H3.Description";

        public const string H4 = "Model.Amnezia.H4.Description";

        /// <summary>Правило, которое проверяет пайп и о котором стоит помнить руками.</summary>
        public const string MagicUnique = "Model.Amnezia.MagicUnique.Description";

        /// <summary>Второе правило размеров: иначе пакеты различимы по длине.</summary>
        public const string JunkSizes = "Model.Amnezia.JunkSizes.Description";
    }

    /// <summary>Поля, общие для всех сервисов.</summary>
    public static class Service
    {
        public const string Tunnel = "Model.Service.Tunnel.Description";

        public const string ServiceRoute = "Model.Service.ServiceRoute.Description";

        public const string PublicPort = "Model.Service.PublicPort.Description";

        public const string TargetPort = "Model.Service.TargetPort.Description";

        public const string ContainerName = "Model.Service.ContainerName.Description";

        public const string EntryHost = "Model.Service.EntryHost.Description";

        public const string EntryPort = "Model.Service.EntryPort.Description";
    }

    /// <summary>Поля Telegram WebProxy (tproxy).</summary>
    public static class WebProxy
    {
        public const string Secret = "Model.WebProxy.Secret.Description";

        public const string Hostname = "Model.WebProxy.Hostname.Description";

        public const string CarrierMode = "Model.WebProxy.CarrierMode.Description";

        public const string Workers = "Model.WebProxy.Workers.Description";

        public const string HttpsPort = "Model.WebProxy.HttpsPort.Description";

        public const string HttpPort = "Model.WebProxy.HttpPort.Description";

        public const string HttpsTargetPort = "Model.WebProxy.HttpsTargetPort.Description";

        public const string HttpTargetPort = "Model.WebProxy.HttpTargetPort.Description";

        public const string AcmeEmail = "Model.WebProxy.AcmeEmail.Description";

        public const string PublicLink = "Model.WebProxy.PublicLink.Description";

        public const string LinkHint = "Model.WebProxy.LinkHint.Description";
    }

    /// <summary>Поля сервиса AmneziaWG для устройств.</summary>
    public static class AwgService
    {
        public const string Peer = "Model.AwgService.Peer.Description";

        public const string AmneziaConfig = "Model.AwgService.AmneziaConfig.Description";

        public const string Dns = "Model.AwgService.Dns.Description";

        public const string Peers = "Model.AwgService.Peers.Description";

        public const string PresharedKey = "Model.AwgService.PresharedKey.Description";
    }

    /// <summary>Поля MTProto-прокси.</summary>
    public static class MtProto
    {
        public const string Workers = "Model.MtProto.Workers.Description";

        public const string Tag = "Model.MtProto.Tag.Description";

        public const string FakeTls = "Model.MtProto.FakeTls.Description";

        public const string FakeTlsDomain = "Model.MtProto.FakeTlsDomain.Description";

        public const string AdditionalSecrets = "Model.MtProto.AdditionalSecrets.Description";

        public const string Secret = "Model.MtProto.Secret.Description";

        public const string Link = "Model.MtProto.Link.Description";
    }

    /// <summary>Поля SOCKS5-прокси.</summary>
    public static class Sock5
    {
        public const string User = "Model.Sock5.User.Description";

        public const string Password = "Model.Sock5.Password.Description";

        public const string MaxConnect = "Model.Sock5.MaxConnect.Description";

        public const string Link = "Model.Sock5.Link.Description";
    }

    /// <summary>Поля VLESS + Reality (Xray).</summary>
    public static class Vless
    {
        public const string Uuid = "Model.Vless.Uuid.Description";

        public const string Flow = "Model.Vless.Flow.Description";

        public const string Dest = "Model.Vless.Dest.Description";

        public const string ServerNames = "Model.Vless.ServerNames.Description";

        public const string ShortId = "Model.Vless.ShortId.Description";

        public const string Keys = "Model.Vless.Keys.Description";

        public const string Fingerprint = "Model.Vless.Fingerprint.Description";

        public const string Link = "Model.Vless.Link.Description";
    }

    /// <summary>Что за сущность: короткие описания для подсказки на карточке.</summary>
    /// <remarks>
    /// Это подсказки к типам, а не к полям: они отвечают на вопрос «что это вообще»,
    /// когда человек впервые видит карточку в схеме.
    /// </remarks>
    public static class Types
    {
        public const string Vps = "Model.Types.Vps.Description";

        public const string Tunnel = "Model.Types.Tunnel.Description";

        public const string Peer = "Model.Types.Peer.Description";

        public const string AmneziaWg = "Model.Types.AmneziaWg.Description";

        public const string WebProxy = "Model.Types.WebProxy.Description";

        public const string MtProto = "Model.Types.MtProto.Description";

        public const string Vless = "Model.Types.Vless.Description";

        public const string Sock5 = "Model.Types.Sock5.Description";

        public const string Ssh = "Model.Types.Ssh.Description";

        public const string AmneziaConfig = "Model.Types.AmneziaConfig.Description";
    }
}
