using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Windows.Input;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Mvvm;
using DoubleHop.Core.Security;

namespace DoubleHop.Core.Models.Services;

/// <summary>
/// Telegram MTProto Proxy: официальный <c>mtproto-proxy</c> в контейнере на узле B.
/// </summary>
/// <remarks>
/// <para>
/// Клиент подключается к входному узлу на <see cref="AbstractServiceViewModels.PublicPort"/>,
/// дальше трафик идёт по туннелю (или прямо на узел), а уже оттуда — в дата-центры Telegram.
/// Поэтому сервис наследуется от <see cref="PortForwardServiceViewModels"/>: у него есть
/// и публичный порт на входе, и порт контейнера.
/// </para>
/// <para>
/// Секрет — 32 hex-символа: его mtproto-proxy получает аргументом <c>-S</c>. В ссылку секрет
/// идёт с префиксом, и префикс этот не украшение: <c>dd</c> — обычный режим с выравниванием
/// пакетов, <c>ee</c> — FakeTLS, маскировка под TLS настоящего домена. Голого секрета
/// в ссылке не бывает: такую ссылку оригинальные скрипты Amnezia не выдают.
/// </para>
/// <para>
/// FakeTLS требует домена: в ссылку уходит <c>ee</c>, секрет и hex-строка домена, а прокси
/// запускается с <c>--domain</c>. Без домена режим не собрать, и проверка конфигурации
/// сообщает об этом до первого SSH.
/// </para>
/// </remarks>
[Description(Descriptions.Types.MtProto)]
public class MtProtoServiceViewModels: PortForwardServiceViewModels
{
    public override ProtocolType Protocol => ProtocolType.MtProto;

    [DisplayName("Model.MtProto.Secret.Title")]
    [Description(Descriptions.MtProto.Secret)]
    public string Secret { get; set => SetProperty(ref field, value); } = SecretGen.Hex(16);

    [DisplayName("Model.MtProto.Workers.Title")]
    [Description(Descriptions.MtProto.Workers)]
    public ushort Workers { get; set => SetProperty(ref field, value); } = 4;

    [DisplayName("Model.MtProto.Tag.Title")]
    [Description(Descriptions.MtProto.Tag)]
    public string Tag { get; set => SetProperty(ref field, value); } = "";

    [DisplayName("Fake-TLS")]
    [Description(Descriptions.MtProto.FakeTls)]
    public bool FakeTls { get; set => SetProperty(ref field, value); } = true;

    /// <summary>
    /// Домен, под который маскируется прокси в режиме FakeTLS.
    /// </summary>
    /// <remarks>
    /// В ссылке он идёт hex-строкой (<c>ee&lt;секрет&gt;&lt;hex(домен)&gt;</c>), а на сервере —
    /// аргументом <c>--domain</c>: клиент и mtproto-proxy должны видеть один и тот же домен,
    /// иначе маскировка не сойдётся. Требуется только при включённом FakeTLS.
    /// </remarks>
    [DisplayName("Model.MtProto.FakeTlsDomain.Title")]
    [Description(Descriptions.MtProto.FakeTlsDomain)]
    public string FakeTlsDomain { get; set => SetProperty(ref field, value); } = "";

    /// <summary>
    /// Дополнительные секреты через запятую: каждый становится ещё одним <c>-S</c>.
    /// </summary>
    /// <remarks>
    /// Так прокси обслуживает несколько секретов сразу: можно выдать разным людям разные
    /// и отозвать один, не меняя остальные. Оригинальный <c>mtproxy/start.sh</c> делает то же
    /// самое переменной <c>MTPROXY_ADDITIONAL_SECRETS</c>.
    /// </remarks>
    [DisplayName("Model.MtProto.AdditionalSecrets.Title")]
    [Description(Descriptions.MtProto.AdditionalSecrets)]
    public string AdditionalSecrets { get; set => SetProperty(ref field, value); } = "";

    /// <summary>
    /// Ссылка для клиента: собирается из адреса входного узла, порта и секрета.
    /// </summary>
    /// <remarks>
    /// Не хранится в модели: адрес и порт меняются, а копия ссылки разошлась бы с ними.
    /// Её собирают там, где показывают — в карточке и в шаринге.
    /// </remarks>
    [JsonIgnore]
    [DisplayName("Model.MtProto.Link.Title")]
    [Description(Descriptions.MtProto.Link)]
    public string PublicLink
    {
        get
        {
            var host = EntryHost;
            var secret = SecretInLink();

            return host.Length == 0 || EntryPort == 0 || secret.Length == 0
                ? ""
                : $"tg://proxy?server={host}&port={EntryPort}&secret={secret}";
        }
    }

    [JsonIgnore]
    public ICommand GenerateSecret => new RelayCommand(() => Secret = SecretGen.Hex(16));

    public MtProtoServiceViewModels()
    {
        // Секрет нужен всегда: без него не собрать ни конфиг, ни ссылку.
        if (string.IsNullOrWhiteSpace(Secret))
            Secret = SecretGen.Hex(16);

        // Порт по умолчанию 443: FakeTLS надёжно работает только на нём.
        if (PublicPort == 0)
            PublicPort = 443;

        // Ссылка вычисляемая, а её поля меняются в карточке: без явного уведомления
        // привязка продолжила бы показывать старое значение.
        PropertyChanged += (_, e) =>
        {
            // Порт в ссылке — EntryPort: в прямом режиме он равен порту контейнера, поэтому
            // уведомлять нужно и о смене размещения, и о смене порта контейнера.
            if (e.PropertyName is nameof(Secret) or nameof(FakeTls) or nameof(FakeTlsDomain)
                or nameof(PublicPort) or nameof(TargetPort) or nameof(EntryPort) or nameof(IsDirect)
                or nameof(ServiceRoute) or nameof(EntryHost))
                OnPropertyChanged(nameof(PublicLink));
        };
    }

    /// <summary>Секрет в том виде, в каком он попадает в ссылку.</summary>
    /// <remarks>
    /// <para>
    /// Режимов ровно два, как в оригинальных скриптах: FakeTLS — <c>ee</c> плюс секрет плюс
    /// hex-строка домена, обычный — <c>dd</c> плюс секрет. Голого секрета в ссылке не бывает.
    /// </para>
    /// <para>
    /// Без домена FakeTLS не собрать: mtproto-proxy запустится без <c>--domain</c>, то есть
    /// в обычном режиме, и ссылка должна говорить то же самое — <c>dd</c>. Молча выдать
    /// <c>ee</c>-ссылку, за которой на сервере ничего нет, значило бы «клиент не подключится,
    /// а причина не видна». Что домен нужен, сообщает проверка конфигурации.
    /// </para>
    /// </remarks>
    private string SecretInLink()
    {
        var secret = Secret.Trim().ToLowerInvariant();

        if (secret.Length == 0)
            return "";

        var domain = FakeTlsDomain.Trim().ToLowerInvariant();

        return FakeTls && domain.Length > 0
            ? "ee" + secret + DomainHex(domain)
            : "dd" + secret;
    }

    /// <summary>Домен в hex: так его ждёт клиент в <c>ee</c>-секрете.</summary>
    private static string DomainHex(string domain) =>
        Convert.ToHexStringLower(Encoding.UTF8.GetBytes(domain));

    /// <summary>
    /// Дополнительные секреты списком: пустые и повторяющиеся значения отбрасываются.
    /// </summary>
    /// <remarks>
    /// Список нужен сборщику конфига (meta для скрипта запуска) и проверке конфигурации:
    /// разбирать строку через запятую в двух местах — значит однажды разойтись в правилах.
    /// </remarks>
    [JsonIgnore]
    public IReadOnlyList<string> AdditionalSecretList => AdditionalSecrets
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(secret => secret.ToLowerInvariant())
        .Distinct(StringComparer.Ordinal)
        .ToArray();
}
