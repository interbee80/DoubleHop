using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DoubleHop.App2.Controls.Pipe;
using DoubleHop.Core2.Deployment.Steps;

namespace DoubleHop.App2.Controls.Pipe;

/// <summary>
/// Граф пайпа: карточки шагов по колонкам уровней и анимированные связи между ними.
/// </summary>
/// <remarks>
/// <para>
/// Колонка — «глубина» шага от старта: шаги, зависящие только от <see cref="StartPipe"/>,
/// стоят в первой колонке, зависящие от них — во второй, и так далее. Внутри колонки
/// карточки идут сверху вниз, а сама колонка центрируется по высоте графа.
/// </para>
/// <para>
/// Связи рисует <see cref="LinkLayer"/> — тот же слой, что на схеме протоколов, поэтому
/// пунктир бежит от зависимости к зависимому шагу точно так же. Сам <see cref="StartPipe"/>
/// на графе не показывается: он ничего не делает и только мешал бы читать схему.
/// </para>
/// </remarks>
public partial class PipeGraphControl : UserControl
{
    /// <summary>Ширина карточки шага.</summary>
    private const double CardWidth = 240;

    /// <summary>Расстояние между колонками (место для линий и подписей).</summary>
    private const double ColumnGap = 80;

    /// <summary>Расстояние между карточками в колонке.</summary>
    private const double RowGap = 10;

    /// <summary>Поля вокруг графа, чтобы линии у края не обрезались.</summary>
    /// <remarks>
    /// Имя с префиксом, потому что <c>Padding</c> уже есть у <see cref="Control"/>:
    /// скрывать его константой — верный способ однажды удивиться.
    /// </remarks>
    private const double GraphPadding = 16;

    private readonly Dictionary<AbstractPipeStep, PipeControl> _cards = new();

    /// <summary>Прямоугольники карточек в координатах полотна — для слоя связей.</summary>
    private readonly Dictionary<AbstractPipeStep, Rect> _bounds = new();

    public PipeGraphControl()
    {
        InitializeComponent();

        Links.Locate = item => item is AbstractPipeStep step && _bounds.TryGetValue(step, out var rect)
            ? rect
            : null;

        SizeChanged += (_, _) => Arrange();
    }

    #region Steps

    public static readonly DependencyProperty StepsProperty =
        DependencyProperty.Register(
            nameof(Steps),
            typeof(IReadOnlyList<AbstractPipeStep>),
            typeof(PipeGraphControl),
            new PropertyMetadata(null, OnStepsChanged));

    /// <summary>Шаги пайпа: порядок не важен, уровни считаются по зависимостям.</summary>
    public IReadOnlyList<AbstractPipeStep>? Steps
    {
        get => (IReadOnlyList<AbstractPipeStep>?)GetValue(StepsProperty);
        set => SetValue(StepsProperty, value);
    }

    private static void OnStepsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((PipeGraphControl)d).Rebuild();

    #endregion

    /// <summary>Создаёт карточки под текущий набор шагов и раскладывает граф.</summary>
    private void Rebuild()
    {
        foreach (var card in _cards.Values)
            card.SizeChanged -= OnCardSizeChanged;

        Surface.Children.Clear();
        _cards.Clear();
        _bounds.Clear();

        // StartPipe на графе не рисуем: он только точка входа.
        var displayed = (Steps ?? Array.Empty<AbstractPipeStep>())
            .Where(step => step is not StartPipe)
            .ToArray();

        foreach (var step in displayed)
        {
            var card = new PipeControl
            {
                DataContext = step,
                Width = CardWidth,
                Margin = new Thickness(0),
            };

            // Высота карточки зависит от длины пояснения, поэтому пересобираем раскладку,
            // как только она поменялась: линии должны идти от актуальных краёв.
            card.SizeChanged += OnCardSizeChanged;

            _cards[step] = card;
            Surface.Children.Add(card);
        }

        Arrange();
    }

    private void OnCardSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.HeightChanged)
            Arrange();
    }

    /// <summary>Раскладывает карточки по колонкам и обновляет связи.</summary>
    private void Arrange()
    {
        if (_cards.Count == 0)
        {
            _bounds.Clear();
            Links.SetLinks(Array.Empty<NodeLink>());
            Surface.Width = 0;
            Surface.Height = 0;
            return;
        }

        var levels = ComputeLevels();
        var columns = _cards.Keys
            .GroupBy(step => levels[step])
            .OrderBy(group => group.Key)
            .Select(group => group.ToArray())
            .ToArray();

        // Сначала измеряем карточки: высота зависит от текста пояснения.
        foreach (var card in _cards.Values)
            card.Measure(new Size(CardWidth, double.PositiveInfinity));

        var heights = _cards.ToDictionary(pair => pair.Key, pair => pair.Value.DesiredSize.Height);
        var tallest = columns.Max(column => column.Sum(step => heights[step]) + RowGap * (column.Length - 1));

        var bounds = new Dictionary<AbstractPipeStep, Rect>();

        for (var columnIndex = 0; columnIndex < columns.Length; columnIndex++)
        {
            var column = columns[columnIndex];
            var left = GraphPadding + columnIndex * (CardWidth + ColumnGap);
            var columnHeight = column.Sum(step => heights[step]) + RowGap * (column.Length - 1);

            // Центрируем колонку по высоте графа: короткая ветка не липнет к верхнему краю.
            var top = GraphPadding + (tallest - columnHeight) / 2;

            foreach (var step in column)
            {
                var height = heights[step];

                // Позицию задаём только через Canvas.Left/Top: раскладывает карточки полотно,
                // и ручной Arrange имён бы рассинхрон с тем, что реально видно на экране.
                Canvas.SetLeft(_cards[step], left);
                Canvas.SetTop(_cards[step], top);

                bounds[step] = new Rect(left, top, CardWidth, height);
                top += height + RowGap;
            }
        }

        Surface.Width = GraphPadding * 2 + columns.Length * CardWidth + (columns.Length - 1) * ColumnGap;
        Surface.Height = GraphPadding * 2 + tallest;

        // Пересборка связей — только когда раскладка действительно изменилась:
        // Arrange вызывается ещё и из SizeChanged карточек, и лишние пересборки
        // заставили бы слой пересчитывать геометрию на каждом кадре раскладки.
        var same = bounds.Count == _bounds.Count &&
                   bounds.All(pair => _bounds.TryGetValue(pair.Key, out var known) && known == pair.Value);

        _bounds.Clear();
        foreach (var pair in bounds)
            _bounds[pair.Key] = pair.Value;

        if (same)
            return;

        Links.SetLinks(BuildLinks(levels));
        Links.InvalidateVisual();
    }

    /// <summary>
    /// Уровень каждого шага: 0 — зависит только от старта, дальше — на единицу больше
    /// самого глубокого из своих зависимостей.
    /// </summary>
    private Dictionary<AbstractPipeStep, int> ComputeLevels()
    {
        var levels = new Dictionary<AbstractPipeStep, int>();

        int LevelOf(AbstractPipeStep step)
        {
            if (levels.TryGetValue(step, out var known))
                return known;

            // Шаг графа строится сверху вниз, поэтому циклов быть не может; страховка —
            // чтобы не уйти в бесконечность, если граф когда-нибудь соберут иначе.
            levels[step] = 0;

            var deep = step.DependsOn
                .Where(dependency => dependency is not StartPipe && _cards.ContainsKey(dependency))
                .Select(LevelOf)
                .DefaultIfEmpty(-1)
                .Max();

            levels[step] = deep + 1;
            return levels[step];
        }

        foreach (var step in _cards.Keys)
            LevelOf(step);

        return levels;
    }

    /// <summary>Связи между показанными шагами: от каждой зависимости к её шагу.</summary>
    private IEnumerable<NodeLink> BuildLinks(IReadOnlyDictionary<AbstractPipeStep, int> levels)
    {
        foreach (var step in _cards.Keys.OrderBy(step => levels[step]))
            foreach (var dependency in step.DependsOn)
                if (_cards.ContainsKey(dependency))
                    yield return new NodeLink(dependency, step);
    }
}
