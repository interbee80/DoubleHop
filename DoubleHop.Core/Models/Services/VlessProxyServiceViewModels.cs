using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows.Input;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Mvvm;
using DoubleHop.Core.Security;

namespace DoubleHop.Core.Models.Services;

/// <summary>VLESS + Reality на Xray-core в контейнере на узле B.</summary>
/// <remarks>
/// <para>
/// Reality не требует домена и сертификата: сервер притворяется настоящим сайтом
/// (<see cref="Dest"/>), клиент предъявляет UUID и общий публичный ключ, а SNI и отпечаток
/// берутся у настоящего домена. Поэтому здесь нет ни ACME, ни каталога сертификатов.
/// </para>
/// <para>
/// Приватный ключ остаётся на сервере, публичный уходит в ссылку. Публичный всегда
/// вычисляется из приватного — хранить его вторым полем значило бы завести копию,
/// которая однажды разойдётся.
/// </para>
/// </remarks>
[Description(Descriptions.Types.Vless)]
public class VlessProxyServiceViewModels: PortForwardServiceViewModels
{
    public override ProtocolType Protocol => ProtocolType.VLess;

    [DisplayName("Model.Vless.Uuid.Title")]
    [Description(Descriptions.Vless.Uuid)]
    public string Uuid { get; set => SetProperty(ref field, value); } = Guid.NewGuid().ToString();

    [DisplayName("Flow")]
    [Description(Descriptions.Vless.Flow)]
    public string Flow { get; set => SetProperty(ref field, value); } = "xtls-rprx-vision";

    [DisplayName("Model.Vless.Dest.Title")]
    [Description(Descriptions.Vless.Dest)]
    public string Dest { get; set => SetProperty(ref field, value); } = "www.microsoft.com:443";

    [DisplayName("SNI (serverNames)")]
    [Description(Descriptions.Vless.ServerNames)]
    public string ServerNames { get; set => SetProperty(ref field, value); } = "www.microsoft.com";

    [DisplayName("Short ID")]
    [Description(Descriptions.Vless.ShortId)]
    public string ShortId { get; set => SetProperty(ref field, value); } = SecretGen.Hex(4);

    [DisplayName("Model.Vless.PrivateKey.Title")]
    [Description(Descriptions.Vless.Keys)]
    public string PrivateKey { get; set => SetProperty(ref field, value); } = NewPrivateKey();

    [DisplayName("Model.Vless.Fingerprint.Title")]
    [Description(Descriptions.Vless.Fingerprint)]
    public string Fingerprint { get; set => SetProperty(ref field, value); } = "chrome";

    /// <summary>Публичный ключ Reality: вычисляется из приватного.</summary>
    /// <remarks>
    /// Значение кешируется по приватному ключу: пересчёт X25519 на каждом запросе привязки
    /// был бы заметен, а сам ключ меняется только вместе с приватным.
    /// </remarks>
    [JsonIgnore]
    [DisplayName("Model.Vless.PublicKey.Title")]
    [Description(Descriptions.Vless.Keys)]
    public string PublicKey
    {
        get
        {
            var privateKey = PrivateKey?.Trim() ?? "";

            if (string.Equals(_cachedFor, privateKey, StringComparison.Ordinal))
                return _cachedPublicKey;

            _cachedFor = privateKey;
            _cachedPublicKey = PublicKeyOf(privateKey);

            return _cachedPublicKey;
        }
    }

    /// <summary>Ссылка для клиента: адрес узла A, порт, UUID и параметры Reality.</summary>
    [JsonIgnore]
    [DisplayName("Model.Vless.Link.Title")]
    [Description(Descriptions.Vless.Link)]
    public string PublicLink
    {
        get
        {
            var host = EntryHost;
            var uuid = Uuid?.Trim() ?? "";
            var serverName = FirstServerName();
            var publicKey = PublicKey;

            if (host.Length == 0 || EntryPort == 0 || uuid.Length == 0
                || serverName.Length == 0 || publicKey.Length == 0)
                return "";

            var parameters = new List<string>
            {
                "encryption=none",
                "security=reality",
                "type=tcp",
                "headerType=none",
                $"sni={serverName}",
                $"fp={(string.IsNullOrWhiteSpace(Fingerprint) ? "chrome" : Fingerprint.Trim())}",
                $"pbk={publicKey}",
            };

            if (!string.IsNullOrWhiteSpace(ShortId))
                parameters.Add($"sid={ShortId.Trim()}");

            if (!string.IsNullOrWhiteSpace(Flow))
                parameters.Add($"flow={Flow.Trim()}");

            var label = string.IsNullOrWhiteSpace(Title) ? "VLESS" : Title.Trim();

            return $"vless://{uuid}@{host}:{EntryPort}?" + string.Join("&", parameters) +
                   "#" + Uri.EscapeDataString(label);
        }
    }

    [JsonIgnore]
    public ICommand GenerateKeys => new RelayCommand(() =>
    {
        Uuid = Guid.NewGuid().ToString();
        ShortId = SecretGen.Hex(4);
        PrivateKey = NewPrivateKey();
    });

    public VlessProxyServiceViewModels()
    {
        // Порт 8443 по умолчанию: 443 обычно занят MTProto или веб-прокси.
        if (PublicPort == 0)
            PublicPort = 8443;

        PropertyChanged += (_, e) =>
        {
            // Порт в ссылке — EntryPort: в прямом режиме он равен порту контейнера, поэтому
            // уведомлять нужно и о смене размещения, и о смене порта контейнера.
            if (e.PropertyName is nameof(Uuid) or nameof(Flow) or nameof(ServerNames)
                or nameof(ShortId) or nameof(PrivateKey) or nameof(Fingerprint)
                or nameof(PublicPort) or nameof(TargetPort) or nameof(EntryPort)
                or nameof(IsDirect) or nameof(ServiceRoute)
                or nameof(EntryHost) or nameof(Title))
                OnPropertyChanged(nameof(PublicLink));

            // Публичный ключ считается из приватного — привязка должна узнать об этом.
            if (e.PropertyName == nameof(PrivateKey))
                OnPropertyChanged(nameof(PublicKey));
        };
    }

    /// <summary>Новый приватный ключ Reality: X25519 в base64url без паддинга.</summary>
    public static string NewPrivateKey() => Base64Url.Encode(X25519.GeneratePrivateKey());

    /// <summary>Публичный ключ по приватному; пусто — ключ битый.</summary>
    public static string PublicKeyOf(string privateKey)
    {
        var raw = Base64Url.TryDecode(privateKey);

        return raw is { Length: 32 } ? Base64Url.Encode(X25519.PublicFromPrivate(raw)) : "";
    }

    /// <summary>Первый SNI из списка: именно он попадает в ссылку.</summary>
    private string FirstServerName()
    {
        if (string.IsNullOrWhiteSpace(ServerNames))
            return "";

        var names = ServerNames.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return names.Length == 0 ? "" : names[0];
    }

    private string _cachedFor = "";
    private string _cachedPublicKey = "";
}
