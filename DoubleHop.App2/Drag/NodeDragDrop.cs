using System;
using System.Windows;
using DoubleHop.Core2.Enums;
using DoubleHop.Core2.Models;

namespace DoubleHop.App2.Drag;

/// <summary>
/// Перетаскивание узла схемы: карточка (<see cref="Controls.ProtocolControl"/>) кладёт
/// в <see cref="DataObject"/> сам узел, место связки (<see cref="Controls.DropControl"/>)
/// принимает его, только если тип узла совпадает с тем, что это место ждёт.
/// <para>
/// Протокол сравнения — <c>ProtocolType</c>: <see cref="AbstractProtocolViewModels.Protocol"/>
/// узла против <c>Value</c> места связки. Формат данных — тип узла, поэтому узел
/// передаётся ссылкой, без сериализации (перетаскивание живёт внутри одного процесса).
/// </para>
/// </summary>
public static class NodeDragDrop
{
    /// <summary>Формат данных перетаскивания: узел схемы как он есть.</summary>
    public static readonly Type Format = typeof(AbstractProtocolViewModels);

    /// <summary>
    /// Начинает перетаскивание узла. Вызов блокирующий: управление возвращается,
    /// когда пользователь отпустил кнопку мыши. <paramref name="source"/> — карточка,
    /// от которой тянут; она же получает события перетаскивания.
    /// </summary>
    /// <remarks>
    /// Эффект <see cref="DragDropEffects.Copy"/>: узел не переносится из схемы, а
    /// связывается — тот же принцип, что у ссылок <c>VpsAId</c>/<c>ServiceRouteId</c>.
    /// </remarks>
    public static void Begin(UIElement source, AbstractProtocolViewModels node) =>
        DragDrop.DoDragDrop(source, new DataObject(Format, node), DragDropEffects.Copy);

    /// <summary>Узел из данных перетаскивания; null — тянут не узел схемы.</summary>
    public static AbstractProtocolViewModels? NodeOf(IDataObject? data) =>
        data is not null && data.GetDataPresent(Format) ? data.GetData(Format) as AbstractProtocolViewModels : null;

    /// <summary>
    /// Можно ли положить эти данные в место связки: тип узла должен совпадать
    /// с <paramref name="value"/> (пустое <paramref name="value"/> принимает любой узел).
    /// </summary>
    /// <remarks>
    /// Само правило живёт в <see cref="ServiceRouteRules"/>: так его проверяют тесты,
    /// и подсветка с приёмом броска не могут разойтись.
    /// </remarks>
    public static bool Accepts(IDataObject? data, Enum? value) =>
        ServiceRouteRules.AcceptsNode(NodeOf(data), value as ProtocolType?);

    /// <summary>
    /// Принимает ли место связки маршрут сервиса: туннель или VPS, но не сервис.
    /// </summary>
    public static bool AcceptsServiceRoute(IDataObject? data) =>
        ServiceRouteRules.AcceptsRoute(NodeOf(data));
}
