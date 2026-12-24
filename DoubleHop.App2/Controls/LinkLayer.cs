using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace DoubleHop.App2.Controls;

/// <summary>
/// Направленная связь схемы: поток идёт от узла <see cref="From"/> к узлу <see cref="To"/>.
/// </summary>
/// <remarks>
/// Направление задаётся не нарисованным наконечником, а движением пунктира вдоль линии
/// (см. <see cref="LinkLayer"/>): штрихи бегут от источника к цели.
/// </remarks>
public readonly record struct NodeLink(object From, object To);

/// <summary>
/// Слой связей полотна: направленные линии между карточками <see cref="NodeCanvas"/>.
/// </summary>
/// <remarks>
/// <para>
/// Слой лежит в шаблоне <see cref="NodeCanvas"/> под <c>ItemsPresenter</c>, поэтому линии
/// уходят под карточки и не перекрывают их: сама схема остаётся читаемой.
/// Рисуется одним <see cref="OnRender"/> по кэшу связей — в дереве нет ни одного
/// <c>Path</c>, поэтому перетаскивание карточек не перестраивает визуальное дерево.
/// </para>
/// <para>
/// Направление потока показывается анимацией: пунктир сдвигается вдоль линии от
/// <see cref="NodeLink.From"/> к <see cref="NodeLink.To"/>. Скорость привязана к реальному
/// времени (<see cref="RenderingEventArgs.RenderingTime"/>), поэтому не зависит от частоты кадров.
/// Когда анимации в системе отключены (<see cref="SystemParameters.ClientAreaAnimation"/>)
/// или слой не виден, остаётся статичный пунктир: направление тогда не читается — это
/// осознанный компромисс выбранного оформления без наконечников.
/// </para>
/// <para>
/// Геометрию слой считает сам по прямоугольникам карточек, а размеры карточек спрашивает
/// у полотна через <see cref="Locate"/>: карточки разной высоты и меняются по ходу работы.
/// </para>
/// </remarks>
public class LinkLayer : FrameworkElement
{
    /// <summary>Толщина линии.</summary>
    private const double LinkThickness = 1.6;

    /// <summary>Штрих и промежуток в толщинах пера: сплошная линия выглядела бы статичной.</summary>
    private static readonly double[] DashPattern = [3, 3];

    /// <summary>Длина цикла пунктира в пикселях: (штрих + промежуток) × толщина пера.</summary>
    private const double DashCycle = (3 + 3) * LinkThickness;

    /// <summary>Скорость бега штрихов, пикселей в секунду.</summary>
    private const double FlowSpeed = 24;

    /// <summary>Насколько линия не доходит до рамки карточки, пикселей.</summary>
    private const double Inset = 4;

    /// <summary>Предел изгиба линии, пикселей.</summary>
    private const double MaxBow = 26;

    /// <summary>Связи полотна с кэшем геометрии: пересобираются <see cref="SetLinks"/>.</summary>
    private readonly List<LinkVisual> _visuals = new();

    /// <summary>Узел, чьи связи выделены акцентом (выбранный на полотне); null — обычный цвет.</summary>
    private object? _highlight;

    /// <summary>Сдвиг пунктира вдоль линии, пикселей; растёт и заворачивается по циклу.</summary>
    private double _phase;

    /// <summary>Время предыдущего кадра: по нему считается шаг сдвига.</summary>
    private TimeSpan _lastFrame;

    /// <summary>Идёт ли кадровый цикл анимации.</summary>
    private bool _flowing;

    #region DependencyProperties

    /// <summary>Цвет линий.</summary>
    public static readonly DependencyProperty LinkBrushProperty =
        DependencyProperty.Register(
            nameof(LinkBrush),
            typeof(Brush),
            typeof(LinkLayer),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Цвет линий выбранного узла.</summary>
    public static readonly DependencyProperty ActiveLinkBrushProperty =
        DependencyProperty.Register(
            nameof(ActiveLinkBrush),
            typeof(Brush),
            typeof(LinkLayer),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Анимирован ли поток по линиям; выключение оставляет статичный пунктир.</summary>
    public static readonly DependencyProperty IsFlowAnimatedProperty =
        DependencyProperty.Register(
            nameof(IsFlowAnimated),
            typeof(bool),
            typeof(LinkLayer),
            new PropertyMetadata(true, OnFlowSettingChanged));

    public Brush? LinkBrush
    {
        get => (Brush?)GetValue(LinkBrushProperty);
        set => SetValue(LinkBrushProperty, value);
    }

    public Brush? ActiveLinkBrush
    {
        get => (Brush?)GetValue(ActiveLinkBrushProperty);
        set => SetValue(ActiveLinkBrushProperty, value);
    }

    public bool IsFlowAnimated
    {
        get => (bool)GetValue(IsFlowAnimatedProperty);
        set => SetValue(IsFlowAnimatedProperty, value);
    }

    #endregion

    /// <summary>
    /// Прямоугольник карточки узла на полотне; null — карточки ещё нет (контейнер не построен).
    /// Ставит <see cref="NodeCanvas"/>: только он знает и размеры контейнеров, и модель.
    /// </summary>
    public Func<object, Rect?>? Locate { get; set; }

    /// <summary>Выбранный узел: его связи рисуются акцентным цветом.</summary>
    public object? Highlight
    {
        get => _highlight;
        set
        {
            if (ReferenceEquals(_highlight, value))
                return;

            _highlight = value;
            InvalidateVisual();
        }
    }

    public LinkLayer()
    {
        // Слой не должен ловить мышь: клики и перетаскивание принадлежат карточкам
        // и полотну (см. NodeCanvas).
        IsHitTestVisible = false;

        IsVisibleChanged += (_, _) => UpdateFlow();
        Loaded += (_, _) => UpdateFlow();
        Unloaded += (_, _) => StopFlow();
    }

    /// <summary>Задаёт связи, которые рисует слой (кэш геометрии при этом сбрасывается).</summary>
    public void SetLinks(IEnumerable<NodeLink> links)
    {
        _visuals.Clear();

        foreach (var link in links)
            _visuals.Add(new LinkVisual(link));

        UpdateFlow();
        InvalidateVisual();
    }

    #region Кадровый цикл

    /// <summary>
    /// Можно ли двигать пунктир: есть связи, слой виден, анимации разрешены настройками
    /// системы и полотна.
    /// </summary>
    private bool CanFlow =>
        _visuals.Count > 0 && IsVisible && IsFlowAnimated && SystemParameters.ClientAreaAnimation;

    /// <summary>Включает или выключает кадровый цикл под текущие условия.</summary>
    public void UpdateFlow()
    {
        if (!CanFlow)
        {
            StopFlow();
            return;
        }

        if (_flowing)
            return;

        _flowing = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopFlow()
    {
        if (!_flowing)
            return;

        _flowing = false;
        CompositionTarget.Rendering -= OnRendering;

        // Возврат в начало цикла: без анимации линия выглядит одинаково в любой момент времени.
        if (_phase == 0)
            return;

        _phase = 0;
        InvalidateVisual();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        // Настройки анимаций могли поменяться на ходу — проверяем каждый кадр, а не по событию.
        if (!CanFlow)
        {
            StopFlow();
            InvalidateVisual();
            return;
        }

        var frame = ((RenderingEventArgs)e).RenderingTime;

        // WPF иногда поднимает Rendering дважды на один кадр: второй раз шаг не нужен.
        if (frame == _lastFrame)
            return;

        var step = _lastFrame == TimeSpan.Zero ? TimeSpan.Zero : frame - _lastFrame;
        _lastFrame = frame;

        _phase = (_phase + step.TotalSeconds * FlowSpeed) % DashCycle;
        InvalidateVisual();
    }

    private static void OnFlowSettingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((LinkLayer)d).UpdateFlow();

    #endregion

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        if (_visuals.Count == 0)
            return;

        var normalBrush = LinkBrush ?? Brushes.SlateGray;
        var activeBrush = ActiveLinkBrush ?? normalBrush;

        // Знак сдвига задаёт сторону потока: перо идёт по геометрии от From к To,
        // поэтому убывающий DashStyle.Offset гонит штрихи к цели, а не к началу.
        var offset = -_phase / LinkThickness;

        var normalPen = CreatePen(normalBrush, offset);
        var activePen = ReferenceEquals(activeBrush, normalBrush) ? normalPen : CreatePen(activeBrush, offset);

        foreach (var visual in _visuals)
        {
            if (GeometryOf(visual) is not { } geometry)
                continue;

            drawingContext.DrawGeometry(null, IsHighlighted(visual) ? activePen : normalPen, geometry);
        }
    }

    /// <summary>Одно перо на цвет: сдвиг пунктира одинаков у всех линий, фаза общая.</summary>
    private static Pen CreatePen(Brush brush, double offset) =>
        new(brush, LinkThickness)
        {
            // Плоские концы штрихов: круглые съедают промежуток, и поток выглядит сплошным.
            StartLineCap = PenLineCap.Flat,
            EndLineCap = PenLineCap.Flat,
            DashCap = PenLineCap.Flat,
            DashStyle = new DashStyle(DashPattern, offset),
        };

    private bool IsHighlighted(LinkVisual visual) =>
        _highlight is not null &&
        (ReferenceEquals(visual.Link.From, _highlight) || ReferenceEquals(visual.Link.To, _highlight));

    #region Геометрия

    /// <summary>
    /// Геометрия линии с кэшем: при перетаскивании карточки прямоугольники меняются
    /// каждый кадр, поэтому сравниваем их, а не пересобираем кривую вслепую.
    /// </summary>
    private StreamGeometry? GeometryOf(LinkVisual visual)
    {
        if (Locate is null)
            return null;

        if (Locate(visual.Link.From) is not { } from || Locate(visual.Link.To) is not { } to)
            return null;

        if (visual.Geometry is not null && visual.From == from && visual.To == to)
            return visual.Geometry;

        visual.From = from;
        visual.To = to;
        visual.Geometry = BuildGeometry(visual.Link, from, to);

        return visual.Geometry;
    }

    /// <summary>Кривая от карточки <paramref name="link"/>.From к карточке .To.</summary>
    private static StreamGeometry? BuildGeometry(NodeLink link, Rect from, Rect to)
    {
        var direction = Center(to) - Center(from);
        if (direction.Length < 1)
            return null;

        direction.Normalize();

        var start = BorderPoint(from, direction);
        var end = BorderPoint(to, -direction);
        var line = end - start;
        var length = line.Length;

        if (length < 1)
            return null;

        // Небольшой изгиб: линия не выглядит натянутой струной, но остаётся предсказуемой.
        // Сторона изгиба берётся от самих узлов, поэтому не дрожит при перерисовке.
        var bow = Math.Min(length * 0.12, MaxBow) * (IsAscending(link.From, link.To) ? 1 : -1);
        var normal = new Vector(-line.Y, line.X) / length * bow;

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(start, false, false);
            context.BezierTo(start + line * 0.33 + normal, start + line * 0.66 + normal, end, true, false);
        }

        // Замороженная геометрия дешевле в отрисовке и не может быть испорчена извне.
        geometry.Freeze();

        return geometry;
    }

    private static Point Center(Rect rect) => new(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

    /// <summary>
    /// Устойчивый порядок двух узлов: сторона изгиба линии не должна меняться от кадра к кадру.
    /// </summary>
    /// <remarks>
    /// Хеш объекта постоянен в пределах процесса, поэтому годится как замена идентификатору
    /// модели: слой рисует связи между любыми объектами, а не только узлами схемы.
    /// </remarks>
    private static bool IsAscending(object from, object to) =>
        RuntimeHelpers.GetHashCode(from).CompareTo(RuntimeHelpers.GetHashCode(to)) < 0;

    /// <summary>
    /// Точка на рамке карточки, где линия из её центра выходит наружу.
    /// </summary>
    /// <remarks>
    /// Выход ищется по направлению на соседнюю карточку, поэтому линия не проходит
    /// сквозь карточку, даже если сосед оказался слева или ниже.
    /// </remarks>
    private static Point BorderPoint(Rect rect, Vector direction)
    {
        var center = Center(rect);

        // Полуразмер с отступом: линия заканчивается чуть в стороне от рамки.
        var halfWidth = rect.Width / 2 + Inset;
        var halfHeight = rect.Height / 2 + Inset;

        var scaleX = Math.Abs(direction.X) > double.Epsilon ? halfWidth / Math.Abs(direction.X) : double.PositiveInfinity;
        var scaleY = Math.Abs(direction.Y) > double.Epsilon ? halfHeight / Math.Abs(direction.Y) : double.PositiveInfinity;
        var scale = Math.Min(scaleX, scaleY);

        return double.IsPositiveInfinity(scale)
            ? center
            : new Point(center.X + direction.X * scale, center.Y + direction.Y * scale);
    }

    #endregion

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);

        // Полотно изменило размер (окно, панели) — линии пересчитываются по новым местам.
        InvalidateVisual();
    }

    /// <summary>Связь вместе с кэшем её геометрии.</summary>
    private sealed class LinkVisual(NodeLink link)
    {
        public NodeLink Link { get; } = link;

        /// <summary>Прямоугольники, под которые посчитана <see cref="Geometry"/>.</summary>
        public Rect From { get; set; }

        public Rect To { get; set; }

        public StreamGeometry? Geometry { get; set; }
    }
}
