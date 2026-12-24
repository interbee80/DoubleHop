using System;
using System.Collections.Generic;
using System.ComponentModel;
using DoubleHop.Core.Deployment.Options;

namespace DoubleHop.Core.Models.Services;

/// <summary>
/// Сервис, чей контейнер работает на стороне B: A пробрасывает в него трафик через туннель.
/// </summary>
/// <remarks>
/// Так устроены TCP-протоколы (VLESS, WebProxy, SOCKS5, MTProto): клиент приходит на
/// <see cref="AbstractServiceViewModels.PublicPort"/> узла A, а сам сервис слушает
/// <see cref="TargetPort"/> на узле B. У AmneziaWG наоборот — контейнер стоит на A,
/// а на B только NAT, поэтому порта «на B» у неё нет и быть не должно: поле, которое
/// ни на что не влияет, только путает.
/// </remarks>
public abstract class PortForwardServiceViewModels: AbstractServiceViewModels
{
    /// <summary>С какого порта начинаются значения по умолчанию.</summary>
    private const int SuggestedPortMin = 20000;

    /// <summary>Сколько портов в диапазоне значений по умолчанию.</summary>
    private const int SuggestedPortRange = 20000;

    /// <summary>
    /// Порт, который слушает контейнер сервиса на узле B.
    /// </summary>
    /// <remarks>
    /// По умолчанию выводится из <see cref="AbstractProtocolViewModels.Id"/>, а не берётся
    /// случайным: иначе порт менялся бы при каждом запуске до сохранения проекта, а два
    /// новых сервиса могли получить одно и то же значение. Совпадение всё равно возможно
    /// (диапазон ограничен), и это ловит проверка конфигурации; но «само по себе» оно
    /// больше не появляется.
    /// </remarks>
    [DisplayName("Model.Service.TargetPort.Title")]
    [Description(Descriptions.Service.TargetPort)]
    public ushort TargetPort { get; set => SetProperty(ref field, value); }

    /// <summary>
    /// Значение по умолчанию ставится в конструкторе: в инициализаторе поля нельзя
    /// обратиться к <see cref="AbstractProtocolViewModels.Id"/> — он ещё не доступен.
    /// </summary>
    protected PortForwardServiceViewModels()
    {
        TargetPort = SuggestedFor(Id);

        // Порт для клиента зависит от порта контейнера только в прямом режиме,
        // но уведомлять о нём нужно в обоих: карточка показывает значение.
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TargetPort))
                OnPropertyChanged(nameof(EntryPort));
        };
    }

    /// <summary>
    /// Порт для клиента: напрямую — порт контейнера, в туннеле — публичный порт узла A.
    /// </summary>
    /// <remarks>
    /// В прямом режиме пробрасывать некуда: контейнер слушает прямо на узле (compose пишет
    /// <c>network_mode: host</c>), поэтому клиент подключается на <see cref="TargetPort"/>,
    /// а публичный порт A не используется вовсе.
    /// </remarks>
    public override ushort EntryPort => IsDirect ? TargetPort : PublicPort;

    /// <summary>Порт по умолчанию для сервиса с таким идентификатором.</summary>
    /// <remarks>
    /// <see cref="Guid.GetHashCode"/> считается из байтов идентификатора и одинаков
    /// в разных процессах, поэтому значение не «прыгает» между запусками приложения.
    /// </remarks>
    public static ushort SuggestedFor(Guid id) =>
        (ushort)(SuggestedPortMin + (int)((uint)id.GetHashCode() % SuggestedPortRange));

    /// <summary>
    /// Что пробрасывать: пары «порт на A → порт на B».
    /// </summary>
    /// <remarks>
    /// Обычно пара одна; у веб-прокси их две (HTTPS и HTTP для выдачи сертификата), поэтому
    /// список отдаёт сама модель, а проброс и проверки портов работают с ним и не знают
    /// про конкретный протокол.
    /// </remarks>
    public virtual IReadOnlyList<PortForwardRule> Ports =>
        TargetPort == 0 ? [] : [new PortForwardRule(PublicPort, TargetPort)];
}
