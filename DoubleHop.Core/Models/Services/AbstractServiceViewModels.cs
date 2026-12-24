using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Serialization;
using DoubleHop.Core.Deployment.Options;

namespace DoubleHop.Core.Models.Services;

/// <summary>
/// Сервис проекта: где он развёрнут и на каком порту его видит клиент.
/// </summary>
/// <remarks>
/// <para>
/// Маршрут у сервиса один — <see cref="ServiceRoute"/>: либо туннель, либо VPS для прямого
/// размещения. Вид маршрута различается проверкой типа, а не двумя полями: «в туннеле» и
/// «напрямую» — это два вида одного маршрута, и два поля допускали бы невозможное состояние
/// «оба сразу».
/// </para>
/// <para>
/// В файл пишется только идентификатор маршрута (<see cref="ServiceRouteId"/>): объектная
/// ссылка — производное значение, а хранить её копию значило бы заводить второе место правды.
/// Файлы прежних форматов с <c>TunnelId</c> и <c>DirectVpsId</c> читаются как раньше — эти
/// свойства остались только для чтения (см. <see cref="TunnelId"/>, <see cref="DirectVpsId"/>).
/// </para>
/// </remarks>
public abstract class AbstractServiceViewModels: AbstractProtocolViewModels
{
    /// <summary>Маршрут сервиса: туннель или VPS; null — маршрут не выбран.</summary>
    [DisplayName("Model.Service.ServiceRoute.Title")]
    [Description(Descriptions.Service.ServiceRoute)]
    [JsonIgnore]
    public IServiceRoute? ServiceRoute
    {
        get;
        set
        {
            if (ReferenceEquals(field, value))
                return;

            if (!SetProperty(ref field, value))
                return;

            ServiceRouteId = value?.Id;
            OnRouteChanged();
        }
    }

    /// <summary>Идентификатор маршрута в файле проекта: одна ссылка вместо двух.</summary>
    [JsonInclude]
    public Guid? ServiceRouteId { get; protected set; }

    /// <summary>
    /// Legacy: идентификатор туннеля из файлов прежнего формата.
    /// </summary>
    /// <remarks>
    /// Только читается при загрузке и обнуляется после связывания — обратно в файл не пишется.
    /// Удалять нельзя: без него перестанут открываться сохранённые проекты.
    /// </remarks>
    [JsonInclude]
    [JsonPropertyName("TunnelId")]
    [Obsolete("Читается только из старых файлов: маршрут хранится в ServiceRouteId")]
    public Guid? TunnelId { get; internal set; }

    /// <summary>Legacy: идентификатор узла прямого размещения из файлов прежнего формата.</summary>
    [JsonInclude]
    [JsonPropertyName("DirectVpsId")]
    [Obsolete("Читается только из старых файлов: маршрут хранится в ServiceRouteId")]
    public Guid? DirectVpsId { get; internal set; }

    /// <summary>Сервис развёрнут напрямую на одном VPS, без туннеля.</summary>
    [JsonIgnore]
    public bool IsDirect => ServiceRoute is VpsViewModels;

    /// <summary>Сервис развёрнут в туннеле.</summary>
    [JsonIgnore]
    public bool IsTunnel => ServiceRoute is TunnelViewModels;

    [DisplayName("Model.Service.PublicPort.Title")]
    [Description(Descriptions.Service.PublicPort)]
    public virtual ushort PublicPort { get; set => SetProperty(ref field, value); }

    /// <summary>
    /// Порт, на который клиент подключается и который открывается в брандмауэре.
    /// </summary>
    /// <remarks>
    /// В туннельном режиме это публичный порт узла A, а в прямом — порт контейнера:
    /// пробрасывать некуда, контейнер слушает сам узел. Вычисляемое значение, а не поле:
    /// порт из модели и так есть, а копия однажды разошлась бы с ним.
    /// </remarks>
    [JsonIgnore]
    [DisplayName("Model.Service.EntryPort.Title")]
    [Description(Descriptions.Service.EntryPort)]
    public virtual ushort EntryPort => PublicPort;

    /// <summary>
    /// Порты, которые нужно открыть снаружи: их слушает сам сервис на своём узле.
    /// </summary>
    /// <remarks>
    /// Обычно один; у веб-прокси в прямом режиме их два (HTTPS и HTTP для проверки домена).
    /// </remarks>
    [JsonIgnore]
    public virtual IReadOnlyList<ushort> EntryPorts => EntryPort == 0 ? [] : [EntryPort];

    /// <summary>
    /// Имя контейнера сервиса на узле — выводится из названия, отдельного поля нет.
    /// </summary>
    /// <remarks>
    /// <para>
    /// В проект не пишется: это производное значение, и хранить его копию значило бы заводить
    /// второе место с тем же именем, которое однажды разойдётся с моделью. Идентификатор
    /// сервиса тут не участвует — он нужен только для связей внутри проекта.
    /// </para>
    /// <para>
    /// Наследник может переопределить имя, если у него есть более естественная основа:
    /// у AmneziaWG это имя интерфейса.
    /// </para>
    /// </remarks>
    [JsonIgnore]
    [DisplayName("Model.Service.ContainerName.Title")]
    [Description(Descriptions.Service.ContainerName)]
    public virtual string ContainerName => Consts.Markers.ServiceContainer(Protocol, Title);

    /// <summary>
    /// Адрес, по которому к сервису подключается клиент; пусто — маршрут не задан.
    /// </summary>
    /// <remarks>
    /// В туннеле это адрес входного узла A, при прямом размещении — адрес самого узла.
    /// Правило адреса одно и записано у узла (<see cref="VpsViewModels.ClientAddress"/>),
    /// здесь только выбор источника.
    /// </remarks>
    [JsonIgnore]
    [DisplayName("Model.Service.EntryHost.Title")]
    [Description(Descriptions.Service.EntryHost)]
    public string EntryHost => ServiceRoute switch
    {
        TunnelViewModels { VpsA: { } entry } => entry.ClientAddress,
        VpsViewModels direct => direct.ClientAddress,
        _ => "",
    };

    /// <summary>
    /// Название входа маршрута для карточки: у туннеля — его сторона A, у прямого VPS — сам узел.
    /// </summary>
    /// <remarks>
    /// Карточка показывает маршрут текстом, а не объектом: у интерфейса есть только название
    /// маршрута, а «откуда» и «куда» зависят от его вида. Вычисляем здесь, чтобы разметке
    /// не приходилось приводить тип.
    /// </remarks>
    [JsonIgnore]
    public string RouteSourceTitle => ServiceRoute switch
    {
        TunnelViewModels tunnel => tunnel.PeerA.Title,
        VpsViewModels direct => direct.Title,
        _ => "",
    };

    /// <summary>Название выхода маршрута: у туннеля — сторона B, у прямого VPS выхода нет.</summary>
    [JsonIgnore]
    public string RouteTargetTitle => ServiceRoute is TunnelViewModels tunnel ? tunnel.PeerB.Title : "";
    protected AbstractServiceViewModels()
    {
        PropertyChanged += (_, e) =>
        {
            // Имя контейнера и порт для клиента выводятся из других полей — карточка должна
            // узнать о их смене, иначе будет показывать старое значение.
            if (e.PropertyName == nameof(Title))
                OnPropertyChanged(nameof(ContainerName));

            if (e.PropertyName == nameof(PublicPort))
                OnPropertyChanged(nameof(EntryPort));
        };
    }

    /// <summary>Поднимает события вычисляемых свойств, зависящих от маршрута.</summary>
    private void OnRouteChanged()
    {
        OnPropertyChanged(nameof(IsDirect));
        OnPropertyChanged(nameof(IsTunnel));
        OnPropertyChanged(nameof(EntryHost));
        OnPropertyChanged(nameof(EntryPort));
        OnPropertyChanged(nameof(RouteSourceTitle));
        OnPropertyChanged(nameof(RouteTargetTitle));
        TrackRoute();
    }

    private IServiceRoute? _trackedRoute;
    private VpsViewModels? _trackedEntryNode;

    /// <summary>
    /// Перевешивает подписки на маршрут и узел, от которого зависит <see cref="EntryHost"/>.
    /// </summary>
    /// <remarks>
    /// Для туннеля следим ещё и за его стороной A: у неё может смениться адрес, а адрес
    /// в ссылке для клиента — вычисляемое свойство, и уведомить о нём может только тот,
    /// кто следит за источником.
    /// </remarks>
    private void TrackRoute()
    {
        if (_trackedRoute is not null)
            _trackedRoute.PropertyChanged -= OnRouteValueChanged;

        if (_trackedEntryNode is not null)
            _trackedEntryNode.PropertyChanged -= OnRouteValueChanged;

        _trackedRoute = ServiceRoute;
        _trackedEntryNode = ServiceRoute switch
        {
            TunnelViewModels tunnel => tunnel.VpsA,
            VpsViewModels direct => direct,
            _ => null,
        };

        if (_trackedRoute is not null)
            _trackedRoute.PropertyChanged += OnRouteValueChanged;

        // Для прямого размещения узел и маршрут — один объект: вторую подписку не ставим.
        if (_trackedEntryNode is not null && !ReferenceEquals(_trackedEntryNode, _trackedRoute))
            _trackedEntryNode.PropertyChanged += OnRouteValueChanged;
    }

    /// <summary>
    /// Реакция на изменения маршрута: перевешивает подписку при смене стороны A туннеля
    /// и уведомляет об адресе только когда адрес действительно мог измениться.
    /// </summary>
    /// <remarks>
    /// Раньше здесь уведомлялось любое изменение свойств маршрута, включая название: адрес от
    /// него не зависит, а лишняя перерисовка карточки и пересчёт ссылок — шум. Адрес меняется
    /// в двух случаях: у туннеля сменилась сторона A, у узла — его адрес подключения.
    /// </remarks>
    private void OnRouteValueChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (ReferenceEquals(sender, _trackedRoute) && e.PropertyName == nameof(TunnelViewModels.VpsA))
            TrackRoute();

        if (e.PropertyName is nameof(TunnelViewModels.VpsA) or nameof(VpsViewModels.ClientAddress))
            OnPropertyChanged(nameof(EntryHost));
    }
}
