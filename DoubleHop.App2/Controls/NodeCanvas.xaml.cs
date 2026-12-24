using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DoubleHop.Core2.Models;
using DoubleHop.Core2.Models.Services;
using PointF = System.Drawing.PointF;

namespace DoubleHop.App2.Controls;

/// <summary>
/// Полотно схемы: все узлы проекта нарисованы карточками <see cref="ReadProtocolControl"/>
/// на <see cref="Canvas"/>, положение каждой берётся из <see cref="AbstractProtocolViewModels.Position"/>.
/// <para>
/// Карточку можно тащить по полотну правой кнопкой мыши — позиция пишется в модель, поэтому
/// схема сохраняется вместе с проектом. Левая кнопка занята перетаскиванием узла в место
/// связки (см. <see cref="ProtocolControl"/>), поэтому за перемещение отвечает правая.
/// </para>
/// <para>
/// Выбор узла ставится кликом — на отпускании левой кнопки (см. <see cref="SelectOnClick"/>),
/// а не на нажатии: нажатие на карточке может оказаться началом перетаскивания.
/// </para>
/// <para>
/// Связи узлов рисует <see cref="LinkLayer"/> — слой в шаблоне под карточками. Список связей
/// полотно собирает из модели (см. <see cref="RefreshLinks"/>), поэтому новых полей в модели
/// нет: направление потока задано смыслом связей — от стороны A в туннель, из туннеля в B,
/// а сервис направляет поток в свой туннель.
/// </para>
/// </summary>
public partial class NodeCanvas : ItemsControl
{
    /// <summary>Отступ первой карточки от края полотна.</summary>
    private const double Offset = 12;

    /// <summary>Шаг сетки для узлов без позиции: чуть больше карточки (Width=220 в разметке).</summary>
    private const double ColumnStep = 240;
    private const double RowStep = 150;

    /// <summary>Сколько колонок в раскладке узлов без позиции.</summary>
    private const int Columns = 6;

    /// <summary>Размер карточки до того, как контейнер измерен.</summary>
    private const double CardWidth = 220;
    private const double CardHeight = 140;

    /// <summary>
    /// Предел схемы по каждой оси. Не бесконечность: карточку, утащенную далеко,
    /// иначе можно было бы потерять, прокручивая полотно в пустоту.
    /// </summary>
    private const double MaxExtent = 20000;

    /// <summary>Узел, который сейчас тащат правой кнопкой; null — перетаскивания нет.</summary>
    private AbstractProtocolViewModels? _movingNode;

    /// <summary>Узлы, которым полотно уже подобрало место (см. <see cref="PlaceUnpositioned"/>).</summary>
    private readonly HashSet<AbstractProtocolViewModels> _placed = new();

    /// <summary>Узлы, за изменениями которых следит полотно (см. <see cref="ObserveNodes"/>).</summary>
    private readonly HashSet<AbstractProtocolViewModels> _observed = new();

    /// <summary>Слой связей из шаблона; null — шаблон ещё не применён.</summary>
    private LinkLayer? _linkLayer;

    /// <summary>Карточка перетаскиваемого узла: нужна для размеров и координат.</summary>
    private FrameworkElement? _movingContainer;

    /// <summary>Где внутри карточки взялись мышью, чтобы она не прыгала под курсором.</summary>
    private Point _grabOffset;

    /// <summary>
    /// Где нажали левой кнопкой: отпускание в пределах системного порога считается кликом,
    /// дальше порога — уже перетаскивание узла (см. <see cref="SelectOnClick"/>).
    /// </summary>
    private Point _pressPoint;

    /// <summary>Узел под левой кнопкой в момент нажатия; null — нажали мимо карточки.</summary>
    private object? _pressedItem;

    /// <summary>
    /// Выбранный узел — общий с остальным окном: сюда приходит выбор из списка слева,
    /// а клик по карточке пишет обратно (см. <see cref="SelectOnClick"/>).
    /// Карточки получают <see cref="ProtocolControl.IsSelected"/> в <see cref="SyncSelection"/>.
    /// </summary>
    public static readonly DependencyProperty SelectedItemProperty =
        DependencyProperty.Register(
            nameof(SelectedItem),
            typeof(object),
            typeof(NodeCanvas),
            new PropertyMetadata(null, OnSelectedItemChanged));

    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);

        // SetCurrentValue, а не SetValue: у свойства живёт TwoWay-биндинг к SelectedProtocol,
        // и SetValue снёс бы его — выбор из карточки перестал бы попадать в модель.
        set => SetCurrentValue(SelectedItemProperty, value);
    }

    /// <summary>
    /// Анимирован ли поток по связям. Выключение оставляет статичный пунктир: направление
    /// тогда видно только по смыслу схемы (наконечников у линий нет).
    /// </summary>
    public static readonly DependencyProperty IsFlowAnimatedProperty =
        DependencyProperty.Register(
            nameof(IsFlowAnimated),
            typeof(bool),
            typeof(NodeCanvas),
            new PropertyMetadata(true));

    public bool IsFlowAnimated
    {
        get => (bool)GetValue(IsFlowAnimatedProperty);
        set => SetValue(IsFlowAnimatedProperty, value);
    }

    public NodeCanvas()
    {
        InitializeComponent();

        // Контейнеры строятся не сразу: после генерации карточек нужно раздать им признак
        // выбора, а связям — узнать размеры новых карточек.
        ItemContainerGenerator.StatusChanged += (_, _) =>
        {
            if (ItemContainerGenerator.Status != GeneratorStatus.ContainersGenerated)
                return;

            SyncSelection();
            ObserveNodes();
            RefreshLinks();
            EnsureVisible(SelectedItem);
        };
    }

    /// <summary>Слой связей живёт в шаблоне, поэтому появляется вместе с ним, а не в конструкторе.</summary>
    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _linkLayer = Template?.FindName("Links", this) as LinkLayer;
        if (_linkLayer is not null)
        {
            // Слой рисует связи между любыми объектами, поэтому полотно передаёт свой способ
            // найти карточку узла: ключом в связях служит сам узел модели.
            _linkLayer.Locate = item => item is AbstractProtocolViewModels node ? BoundsOf(node) : null;
            _linkLayer.Highlight = SelectedItem;
        }

        ObserveNodes();
        RefreshLinks();
    }

    private static void OnSelectedItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var canvas = (NodeCanvas)d;
        canvas.SyncSelection();
        canvas.EnsureVisible(e.NewValue);

        if (canvas._linkLayer is not null)
            canvas._linkLayer.Highlight = e.NewValue;
    }

    /// <summary>
    /// Прокручивает полотно к карточке выбранного узла.
    /// </summary>
    /// <remarks>
    /// Схема может быть больше окна, и узел, выбранный в списке слева, иначе оказался бы
    /// за кадром: признак выбора у него есть, а увидеть его нельзя.
    /// <c>BringIntoView</c> обрабатывает <see cref="System.Windows.Controls.ScrollViewer"/> из шаблона.
    /// </remarks>
    private void EnsureVisible(object? item)
    {
        if (item is null || ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement container)
            return;

        container.BringIntoView();
    }

    /// <summary>Проставляет карточкам признак выбора: выбранной может быть только одна.</summary>
    private void SyncSelection()
    {
        for (var index = 0; index < Items.Count; index++)
        {
            if (ItemContainerGenerator.ContainerFromIndex(index) is not DependencyObject container)
                continue;

            var card = FindAll<ProtocolControl>(container).FirstOrDefault();
            if (card is not null)
                card.IsSelected = ReferenceEquals(card.DataContext, SelectedItem);
        }
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                yield return match;

            foreach (var nested in FindAll<T>(child))
                yield return nested;
        }
    }

    /// <summary>Полотно, на котором лежат карточки: Canvas из ItemsPanel этого контрола.</summary>
    /// <remarks>
    /// Ищем от готового контейнера вверх по дереву: так находится именно полотно,
    /// а не Canvas внутри шаблона карточки (у флажка он тоже есть, но ниже по дереву).
    /// </remarks>
    private Canvas? Surface
    {
        get
        {
            for (var index = 0; index < Items.Count; index++)
                if (ItemContainerGenerator.ContainerFromIndex(index) is DependencyObject container)
                    return AncestorCanvas(container);

            return null;
        }
    }

    private static Canvas? AncestorCanvas(DependencyObject? source)
    {
        for (var current = source; current is not null; current = VisualTreeHelper.GetParent(current))
            if (current is Canvas canvas)
                return canvas;

        return null;
    }

    /// <summary>
    /// Ставит узел в точку полотна, не давая карточке уехать за границы схемы.
    /// Координаты округляются до пикселя — в файле позиции остаются целыми.
    /// </summary>
    /// <remarks>
    /// Предел — не видимая область, а <see cref="MaxExtent"/>: полотно прокручивается
    /// (<see cref="CardCanvas"/> сообщает размер содержимого), поэтому карточку нужно
    /// пускать за край окна — прокрутка дотянется. Ограничение остаётся только от
    /// отрицательных координат и от «уехало в бесконечность».
    /// </remarks>
    public void MoveNode(AbstractProtocolViewModels node, double left, double top)
    {
        var size = SizeOf(node);

        left = Math.Clamp(left, 0, Math.Max(0, MaxExtent - size.Width));
        top = Math.Clamp(top, 0, Math.Max(0, MaxExtent - size.Height));

        node.Position = new PointF((float)Math.Round(left), (float)Math.Round(top));
    }

    protected override void OnItemsChanged(NotifyCollectionChangedEventArgs e)
    {
        base.OnItemsChanged(e);

        // Смена ItemsSource (открыли другой проект) — размещённые узлы забываем,
        // у нового проекта свои позиции.
        if (e.Action == NotifyCollectionChangedAction.Reset)
            _placed.Clear();

        // Раскладку считаем не в момент изменения коллекции, а после того, как контейнеры
        // построены: до этого у карточек нет размеров, а они нужны, чтобы не наложить узлы.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            PlaceUnpositioned();
            SyncSelection();
            ObserveNodes();
            RefreshLinks();
        }));
    }

    #region Связи узлов

    /// <summary>
    /// Прямоугольник карточки узла на полотне: место берётся из модели, размер — у контейнера.
    /// </summary>
    /// <remarks>
    /// Размер спрашиваем у контейнера, а не у <see cref="CardWidth"/>: карточки разной высоты,
    /// и высота меняется по ходу работы (текст, свойства). Контейнера может ещё не быть —
    /// тогда связи этой карточки в этом кадре просто не рисуются.
    /// </remarks>
    private Rect? BoundsOf(AbstractProtocolViewModels node)
    {
        if (ItemContainerGenerator.ContainerFromItem(node) is not FrameworkElement { ActualWidth: > 0 } container)
            return null;

        var position = node.Position;

        return new Rect(position.X, position.Y, container.ActualWidth, container.ActualHeight);
    }

    /// <summary>
    /// Собирает связи полотна из модели. Новых полей в модели для этого не нужно:
    /// стороны туннеля (<see cref="TunnelViewModels.VpsA"/>, <see cref="TunnelViewModels.VpsB"/>)
    /// и маршрут сервиса (<see cref="AbstractServiceViewModels.ServiceRoute"/>) уже хранят всё, что нужно.
    /// </summary>
    /// <remarks>
    /// Направление задано смыслом узлов: поток идёт от стороны A в туннель и из туннеля
    /// в сторону B (A — публичный вход, B — целевая сторона), а сервис направляет поток
    /// в свой туннель и в его сторону A: публичный порт сервиса открыт именно на A.
    /// Слой показывает это движением пунктира.
    /// </remarks>
    private void RefreshLinks()
    {
        if (_linkLayer is null)
            return;

        var links = new List<NodeLink>();

        foreach (var node in Items.OfType<AbstractProtocolViewModels>())
        {
            if (node is TunnelViewModels tunnel)
            {
                if (tunnel.VpsA is { } vpsA)
                    links.Add(new NodeLink(vpsA, tunnel));

                if (tunnel.VpsB is { } vpsB)
                    links.Add(new NodeLink(tunnel, vpsB));
            }
            else if (node is AbstractServiceViewModels { ServiceRoute: TunnelViewModels serviceTunnel } tunnelService)
            {
                links.Add(new NodeLink(tunnelService, serviceTunnel));

                // Вторая нить — к стороне A: публичный порт сервиса открыт на ней,
                // поэтому от сервиса идёт пунктир и в сторону узла A туннеля.
                if (serviceTunnel.VpsA is { } serviceVpsA)
                    links.Add(new NodeLink(tunnelService, serviceVpsA));
            }
            else if (node is AbstractServiceViewModels { ServiceRoute: VpsViewModels directHost } directService)
            {
                // Прямой режим: клиент приходит на сам узел, где стоит контейнер сервиса,
                // поэтому нить идёт от сервиса к этому узлу — как к стороне A в туннеле.
                links.Add(new NodeLink(directService, directHost));
            }
        }

        _linkLayer.SetLinks(links);
    }

    /// <summary>
    /// Подписывается на изменения узлов и снимает подписки с ушедших: без этого полотно
    /// либо не узнаёт о новой связи и переезде карточки, либо держит узлы закрытого проекта.
    /// </summary>
    private void ObserveNodes()
    {
        var current = new HashSet<AbstractProtocolViewModels>(Items.OfType<AbstractProtocolViewModels>());

        foreach (var gone in _observed.Where(node => !current.Contains(node)).ToArray())
        {
            gone.PropertyChanged -= OnNodeChanged;
            _observed.Remove(gone);
        }

        foreach (var added in current)
            if (_observed.Add(added))
                added.PropertyChanged += OnNodeChanged;
    }

    /// <summary>
    /// Переезд карточки — перерисовать линии; новая или снятая связь — пересобрать их список.
    /// </summary>
    /// <remarks>
    /// При перетаскивании правой кнопкой <see cref="AbstractProtocolViewModels.Position"/>
    /// меняется на каждое движение мыши, поэтому здесь только <c>InvalidateVisual</c>:
    /// геометрию слой пересчитает один раз за кадр.
    /// </remarks>
    private void OnNodeChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AbstractProtocolViewModels.Position):
                _linkLayer?.InvalidateVisual();
                break;

            case nameof(TunnelViewModels.VpsA):
            case nameof(TunnelViewModels.VpsB):
            case nameof(AbstractServiceViewModels.ServiceRoute):
                RefreshLinks();
                break;
        }
    }

    #endregion

    #region Выбор левой кнопкой и перемещение правой

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);

        // Левый клик по карточке — выбор узла, но сам выбор ставится на отпускании
        // кнопки (см. SelectOnClick): нажатие может оказаться началом перетаскивания узла.
        if (e.ChangedButton == MouseButton.Left)
        {
            _pressPoint = e.GetPosition(this);
            _pressedItem = ContainerAt(e.OriginalSource as DependencyObject)?.DataContext;
            return;
        }

        if (e.ChangedButton != MouseButton.Right)
            return;

        if (ContainerAt(e.OriginalSource as DependencyObject) is not { } container ||
            container.DataContext is not AbstractProtocolViewModels node)
            return;

        if (Surface is not { } surface)
            return;

        var cursor = e.GetPosition(surface);
        _movingNode = node;
        _movingContainer = container;
        _grabOffset = new Point(cursor.X - node.Position.X, cursor.Y - node.Position.Y);

        CaptureMouse();

        // Правый клик по карточке не должен открывать контекстное меню: это захват перетаскивания.
        e.Handled = true;
    }

    /// <summary>
    /// Выбор узла по клику левой кнопкой: срабатывает на отпускании, а не на нажатии.
    /// </summary>
    /// <remarks>
    /// Порог системы отделяет клик от жеста: если курсор ушёл дальше
    /// <see cref="SystemParameters.MinimumHorizontalDragDistance"/> /
    /// <see cref="SystemParameters.MinimumVerticalDragDistance"/>, это перетаскивание узла
    /// в место связки (см. <see cref="ProtocolControl"/>), и выбор менять не нужно.
    /// Карточка под курсором должна совпасть с нажатой — отпускание кнопки, которую начали
    /// жать на другой карточке, кликом по этой не считается.
    /// </remarks>
    private void SelectOnClick(MouseButtonEventArgs e)
    {
        if (_pressedItem is not { } pressed)
            return;

        _pressedItem = null;

        var cursor = e.GetPosition(this);
        if (Math.Abs(cursor.X - _pressPoint.X) >= SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(cursor.Y - _pressPoint.Y) >= SystemParameters.MinimumVerticalDragDistance)
            return;

        if (ContainerAt(e.OriginalSource as DependencyObject)?.DataContext is { } released &&
            ReferenceEquals(released, pressed))
            SelectedItem = pressed;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);

        if (_movingNode is null || e.RightButton != MouseButtonState.Pressed || Surface is not { } surface)
            return;

        Drag(surface, e.GetPosition(surface));
        e.Handled = true;
    }

    protected override void OnPreviewMouseUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseUp(e);

        if (e.ChangedButton == MouseButton.Left)
        {
            SelectOnClick(e);
            return;
        }

        if (e.ChangedButton != MouseButton.Right || _movingNode is null)
            return;

        if (Surface is { } surface)
            Drag(surface, e.GetPosition(surface));

        StopDrag();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        StopDrag();
    }

    private void Drag(Canvas surface, Point cursor) =>
        MoveNode(_movingNode!, cursor.X - _grabOffset.X, cursor.Y - _grabOffset.Y);

    private void StopDrag()
    {
        _movingNode = null;
        _movingContainer = null;
        _pressedItem = null;

        if (IsMouseCaptured)
            ReleaseMouseCapture();
    }

    #endregion

    /// <summary>
    /// Раскладывает новые узлы сеткой от левого верхнего угла.
    /// </summary>
    /// <remarks>
    /// «Пустой» позиции у <see cref="PointF"/> нет, поэтому признак «узел ещё не размещён» —
    /// значение по умолчанию (0,0); без раскладки все новые карточки легли бы стопкой в углу.
    /// Узлы с сохранённой позицией (из файла) не трогаем, а уже разложенные запоминаем:
    /// иначе карточку, которую пользователь поставил ровно в угол, снова бы сдвинуло.
    /// </remarks>
    private void PlaceUnpositioned()
    {
        foreach (var node in Items.OfType<AbstractProtocolViewModels>()
                     .Where(node => !_placed.Contains(node) && IsUnplaced(node)))
        {
            _placed.Add(node);
            node.Position = FreeCell(node);
        }
    }

    private static bool IsUnplaced(AbstractProtocolViewModels node) => node.Position == default;

    /// <summary>Первая клетка сетки, которая не пересекается с уже размещёнными узлами.</summary>
    private PointF FreeCell(AbstractProtocolViewModels node)
    {
        for (var cell = 0; cell < Columns * 20; cell++)
        {
            var candidate = new PointF(
                (float)(Offset + cell % Columns * ColumnStep),
                (float)(Offset + cell / Columns * RowStep));

            if (!OverlapsAny(node, candidate))
                return candidate;
        }

        return new PointF((float)Offset, (float)Offset);
    }

    private bool OverlapsAny(AbstractProtocolViewModels node, PointF position) =>
        Items.OfType<AbstractProtocolViewModels>()
            .Where(other => !ReferenceEquals(other, node) && !IsUnplaced(other))
            .Any(other => Math.Abs(other.Position.X - position.X) < CardWidth &&
                          Math.Abs(other.Position.Y - position.Y) < CardHeight);

    private Size SizeOf(AbstractProtocolViewModels node) =>
        ItemContainerGenerator.ContainerFromItem(node) is FrameworkElement { ActualWidth: > 0 } container
            ? new Size(container.ActualWidth, container.ActualHeight)
            : new Size(CardWidth, CardHeight);

    /// <summary>
    /// Контейнер узла: ближайший предок элемента, который лежит прямо на полотне.
    /// </summary>
    /// <remarks>
    /// Обход — через <see cref="VisualTreeWalk"/>: <c>OriginalSource</c> бывает контентным
    /// элементом (<see cref="System.Windows.Documents.Run"/>), и прямой вызов
    /// <see cref="VisualTreeHelper.GetParent"/> на нём падал при клике по тексту карточки.
    /// </remarks>
    private static FrameworkElement? ContainerAt(DependencyObject? source) =>
        VisualTreeWalk.ElementOnCanvas(source);
}
