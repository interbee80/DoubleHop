using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Windows.Input;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Mvvm;

namespace DoubleHop.Core.Models.Services;

/// <summary>
/// Telegram WebProxy (tproxy): mtproto-proxy, tproxy-server и Caddy в контейнере на узле B.
/// </summary>
/// <remarks>
/// <para>
/// Клиенты подключаются по HTTPS на домен, который указывает на входной узел; в туннеле
/// узел A пробрасывает 443 и 80 в контейнер на узле B. Поэтому в модели важны две вещи:
/// домен (он же имя в ссылке и домен для сертификата) и секрет из 32 hex-символов.
/// </para>
/// <para>
/// Порт 80 нужен Caddy для проверки домена при выдаче сертификата, поэтому он есть
/// в модели отдельным полем, а не подразумевается. В прямом режиме порты не настраиваются
/// вовсе: контейнер слушает 443 и 80, как в оригинальных скриптах Amnezia.
/// </para>
/// </remarks>
[Description(Descriptions.Types.WebProxy)]
public class TgWebProxyServiceViewModels: PortForwardServiceViewModels
{
    public override ProtocolType Protocol => ProtocolType.WebProxy;

    [DisplayName("Model.WebProxy.HttpsPort.Title")]
    [Description(Descriptions.WebProxy.HttpsPort)]
    public override ushort PublicPort { get; set => SetProperty(ref field, value); } = 443;

    [DisplayName("Model.WebProxy.HttpPort.Title")]
    [Description(Descriptions.WebProxy.HttpPort)]
    public ushort HttpPort { get; set => SetProperty(ref field, value); } = 80;

    /// <summary>
    /// Порт на B, в который пробрасывается 80: нужен Caddy для проверки домена.
    /// </summary>
    /// <remarks>
    /// HTTPS на B — унаследованный <see cref="PortForwardServiceViewModels.TargetPort"/>:
    /// снаружи его видит только узел A, поэтому значение может быть любым свободным.
    /// В прямом режиме оба порта «на B» не используются: контейнер слушает 443 и 80 прямо
    /// на узле, и клиент приходит туда же.
    /// </remarks>
    [DisplayName("Model.WebProxy.HttpTargetPort.Title")]
    [Description(Descriptions.WebProxy.HttpTargetPort)]
    public ushort HttpTargetPort { get; set => SetProperty(ref field, value); } = 8080;

    /// <summary>
    /// Два проброса: HTTPS для клиентов и HTTP для проверки домена при выдаче сертификата.
    /// </summary>
    /// <remarks>
    /// Только для туннеля: в прямом режиме пробрасывать некуда, и порты там фиксированы
    /// (<see cref="EntryPorts"/>).
    /// </remarks>
    public override IReadOnlyList<PortForwardRule> Ports
    {
        get
        {
            var rules = new List<PortForwardRule>();

            if (TargetPort > 0)
                rules.Add(new PortForwardRule(PublicPort, TargetPort));

            if (HttpPort > 0 && HttpTargetPort > 0)
                rules.Add(new PortForwardRule(HttpPort, HttpTargetPort));

            return rules;
        }
    }

    /// <summary>
    /// Порт для клиента: в туннеле — публичный порт A, напрямую — 443.
    /// </summary>
    /// <remarks>
    /// В прямом режиме порт не настраивается: ссылка <c>tg://webproxy</c> порта не содержит,
    /// и клиент всегда приходит на 443. Раньше здесь стоял порт контейнера, и при значении
    /// по умолчанию (20 000–40 000) ссылка вела на порт, где никто не слушает.
    /// </remarks>
    public override ushort EntryPort => IsDirect ? Consts.Network.WebProxyHttpsPort : PublicPort;

    /// <summary>
    /// Порты наружу: в прямом режиме их два и они не настраиваются — 443 и 80.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Caddy внутри контейнера слушает 443 и 80 всегда: на 443 приходит клиент, на 80 —
    /// проверка домена Let's Encrypt (HTTP-01). Оригинальные скрипты Amnezia публикуют
    /// именно эту пару, поэтому в прямом режиме порты фиксированы: иначе сертификат
    /// не выпустится, а ссылка без порта приведёт клиента в пустоту.
    /// </para>
    /// <para>
    /// В туннеле порты остаются настраиваемыми: там 443 и 80 слушает узел A, а в контейнер
    /// на B они приходят по туннелю на любые свободные порты.
    /// </para>
    /// </remarks>
    public override IReadOnlyList<ushort> EntryPorts => IsDirect
        ? [Consts.Network.WebProxyHttpsPort, Consts.Network.WebProxyHttpPort]
        : base.EntryPorts;

    [DisplayName("Model.WebProxy.Secret.Title")]
    [Description(Descriptions.WebProxy.Secret)]
    public string Secret { get; set => SetProperty(ref field, value); } = "";

    [DisplayName("Model.WebProxy.Hostname.Title")]
    [Description(Descriptions.WebProxy.Hostname)]
    public string Hostname { get; set => SetProperty(ref field, value); } = "";

    [DisplayName("Model.WebProxy.CarrierMode.Title")]
    [Description(Descriptions.WebProxy.CarrierMode)]
    public SecretMode CarrierMode { get; set => SetProperty(ref field, value); }

    [DisplayName("Model.WebProxy.Workers.Title")]
    [Description(Descriptions.WebProxy.Workers)]
    public ushort Workers { get; set => SetProperty(ref field, value); } = 1;
    
    [DisplayName("Model.WebProxy.AcmeEmail.Title")]
    [Description(Descriptions.WebProxy.AcmeEmail)]
    public string AcmeEmail { get; set => SetProperty(ref field, value); } = "";

    /// <summary>
    /// Ссылка для клиента: собирается из домена и секрета, поэтому не хранится.
    /// </summary>
    /// <remarks>
    /// Раньше это было поле, которое заполнялось после развёртывания. Но домен и секрет уже
    /// есть в модели, а формат ссылки от прогона не зависит: хранить копию значило бы иметь
    /// два источника правды, которые разойдутся при смене домена или секрета.
    /// </remarks>
    [JsonIgnore]
    [DisplayName("Model.WebProxy.PublicLink.Title")]
    [Description(Descriptions.WebProxy.PublicLink)]
    public string PublicLink =>
        string.IsNullOrWhiteSpace(Hostname) || string.IsNullOrWhiteSpace(Secret)
            ? ""
            : $"tg://webproxy?server={Hostname.Trim()}&secret={Secret.Trim().ToLowerInvariant()}";
    
    [JsonIgnore]
    public ICommand GenerateServerKey => new RelayCommand(() => Secret = NewSecret());

    public TgWebProxyServiceViewModels()
    {
        // Секрет нужен всегда: без него конфиг не собрать, а генерировать руками — лишний
        // шаг, который забывают. Пользователь может заменить значение.
        if (string.IsNullOrWhiteSpace(Secret))
            Secret = NewSecret();
    }

    /// <summary>Новый секрет: 32 hex-символа, как ждёт mtproto-proxy.</summary>
    public static string NewSecret() =>
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
}
