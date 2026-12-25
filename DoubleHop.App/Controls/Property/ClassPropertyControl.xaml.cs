using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using DoubleHop.App.Drag;
using DoubleHop.App.WpfConverters;
using DoubleHop.Core.Models;
using DoubleHop.Core.Localization;

namespace DoubleHop.App.Controls.Property;

/// <summary>
/// Строка формы для ссылки на узел схемы: пока свойство пустое — место связки
/// («Перетащите сюда VPS для связки»), после броска — карточка узла.
/// <para>
/// <see cref="Property"/> — имя свойства DataContext формы (например <c>VpsA</c>),
/// <see cref="Value"/> — что принимает место связки (например <c>ProtocolType.Vps</c>).
/// Узел, брошенный в место связки, пишется прямо в это свойство модели, поэтому
/// собственный обработчик <c>Drop</c> в форме больше не нужен.
/// </para>
/// <para>
/// <see cref="Value"/> должен соответствовать типу узла, который хранит свойство:
/// проверку «пускать или нет» делает <see cref="DropControl"/> по
/// <see cref="AbstractProtocolViewModels.Protocol"/> перетаскиваемой карточки.
/// </para>
/// </summary>
public partial class ClassPropertyControl : AbstractPropertyControl
{
    #region DependencyProperties

    /// <summary>
    /// Что принимает место связки — значение перечисления (тип узла, например
    /// <c>ProtocolType.Vps</c>). <see cref="AbstractPropertyControl.Property"/> и
    /// подпись/подсказка живут в базовом классе.
    /// </summary>
    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(
            nameof(Value),
            typeof(Enum),
            typeof(ClassPropertyControl),
            new PropertyMetadata(null));

    /// <summary>
    /// Принимать маршрут сервиса: туннель или VPS.
    /// </summary>
    /// <remarks>
    /// Маршрут — это интерфейс (<see cref="IServiceRoute"/>), а не значение
    /// <see cref="ProtocolType"/>, поэтому обычным <see cref="Value"/> его не описать.
    /// При включённом флаге место связки принимает любую карточку маршрута и не принимает
    /// сервисы; проверка одна на подсветку и на запись.
    /// </remarks>
    public static readonly DependencyProperty AcceptsServiceRouteProperty =
        DependencyProperty.Register(
            nameof(AcceptsServiceRoute),
            typeof(bool),
            typeof(ClassPropertyControl),
            new PropertyMetadata(false));

    /// <summary>
    /// Зеркало свойства модели: сюда пишет бросок, обратно в модель значение уходит
    /// по TwoWay-биндингу. Так не нужен ни рефлексия на запись, ни обработчик в форме.
    /// </summary>
    private static readonly DependencyProperty SelectedNodeProperty =
        DependencyProperty.Register(
            nameof(SelectedNode),
            typeof(object),
            typeof(ClassPropertyControl),
            new PropertyMetadata(null));

    #endregion

    #region Properties

    /// <summary>Что принимает место связки — значение перечисления (тип узла).</summary>
    public Enum? Value
    {
        get => (Enum?)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>Принимать маршрут сервиса (туннель или VPS) вместо узла заданного протокола.</summary>
    public bool AcceptsServiceRoute
    {
        get => (bool)GetValue(AcceptsServiceRouteProperty);
        set => SetValue(AcceptsServiceRouteProperty, value);
    }

    private object? SelectedNode
    {
        get => GetValue(SelectedNodeProperty);
        set => SetCurrentValue(SelectedNodeProperty, value);
    }

    #endregion

    protected override TextBlock TitleElement => Title;

    protected override TextBlock HintElement => Hint;

    public ClassPropertyControl()
    {
        InitializeComponent();

        // Бросок принимает сама строка, а не место связки: тогда перетаскивание работает
        // и на уже занятую сторону (переприсваивание ссылки), и на пустую.
        AllowDrop = true;

        Rebuild();
    }

    /// <summary>Собирает биндинги обоих видов от имени свойства (см. <see cref="AbstractPropertyControl.Property"/>).</summary>
    protected override void RebuildEditor()
    {
        if (string.IsNullOrWhiteSpace(Property))
        {
            ClearBindings();
            return;
        }

        // Место связки и карточка смотрят на одно свойство модели.
        Visibility = Visibility.Visible;
        DropZone.SetBinding(FrameworkElement.DataContextProperty, new Binding(Property));
        Card.SetBinding(FrameworkElement.DataContextProperty, new Binding(Property));

        // Через это зеркало бросок записывает узел в модель.
        SetBinding(SelectedNodeProperty, new Binding(Property)
        {
            Mode = BindingMode.TwoWay,
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
        });

        // Видимость считаем от зеркала, а не от DataContext карточек: у карточки DataContext
        // уже подменён значением свойства, и путь "VpsA" разрешался бы относительно самого узла
        // (BindingStatus.PathError). Source = this указывает на DataContext этой строки.
        DropZone.SetBinding(UIElement.VisibilityProperty, new Binding
        {
            Source = this,
            Path = new PropertyPath(SelectedNodeProperty),
            Converter = FindConverter("NullToVisibleConverter", static () => new NullToVisibleConverter()),
        });
        Card.SetBinding(UIElement.VisibilityProperty, new Binding
        {
            Source = this,
            Path = new PropertyPath(SelectedNodeProperty),
            Converter = FindConverter("NullToCollapsedConverter", static () => new NullToCollapsedConverter()),
        });
    }

    private void ClearBindings()
    {
        DropZone.ClearValue(FrameworkElement.DataContextProperty);
        DropZone.ClearValue(UIElement.VisibilityProperty);
        Card.ClearValue(FrameworkElement.DataContextProperty);
        Card.ClearValue(UIElement.VisibilityProperty);
        ClearValue(SelectedNodeProperty);

        // Без имени свойства строке нечего показывать — убираем её из формы целиком.
        Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// Бросок над строкой: подсветка и курсор показывают, что узел подходит,
    /// а сама запись происходит в <see cref="TryAssign"/>.
    /// </summary>
    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);

        var accepts = Accepts(e.Data);
        e.Effects = accepts ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        Highlight(accepts);
    }

    protected override void OnDragLeave(DragEventArgs e)
    {
        base.OnDragLeave(e);
        Highlight(false);
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);

        Highlight(false);
        e.Handled = true;

        // Тип проверяем и здесь: событие могло прийти и не от подходящего узла.
        if (!Accepts(e.Data))
            return;

        if (NodeDragDrop.NodeOf(e.Data) is { } node)
            TryAssign(node);
    }

    /// <summary>
    /// Принимает ли эта строка брошенный узел: маршрут — по интерфейсу, остальные — по протоколу.
    /// </summary>
    private bool Accepts(IDataObject? data) =>
        AcceptsServiceRoute
            ? NodeDragDrop.AcceptsServiceRoute(data)
            : NodeDragDrop.Accepts(data, Value);
    /// <summary>
    /// Ставит узел в строку. Переприсваивание уже занятой ссылки — та же операция:
    /// новое значение уходит в модель и заменяет прежнее (и <c>…Id</c> вместе с ним).
    /// </summary>
    /// <returns>false — узел уже стоит в другой ссылке этой же модели.</returns>
    private bool TryAssign(AbstractProtocolViewModels node)
    {
        if (IsAlreadyLinked(node))
        {
            MessageBox.Show(
                Localizer.T("Dialog.Class.SameItem"),
                Localizer.T("Dialog.Warning"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }

        SelectedNode = node;
        return true;
    }

    /// <summary>Подсветка строки, пока над ней держат подходящий узел.</summary>
    private void Highlight(bool active)
    {
        if (active)
            Frame.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        else
            Frame.ClearValue(Border.BorderBrushProperty);
    }

    /// <summary>
    /// Стоит ли этот узел в другой ссылке той же модели (другое свойство того же типа).
    /// Один узел — одна точка: иначе сторона A и сторона B туннеля окажутся одним VPS.
    /// </summary>
    private bool IsAlreadyLinked(AbstractProtocolViewModels node)
    {
        if (DataContext is not { } target || string.IsNullOrWhiteSpace(Property))
            return false;

        var property = target.GetType().GetProperty(Property);
        if (property is null)
            return false;

        return target.GetType().GetProperties()
            .Where(other => other.Name != Property && other.CanRead)
            .Where(other => other.PropertyType == property.PropertyType)
            .Any(other => ReferenceEquals(other.GetValue(target), node));
    }

    /// <summary>Конвертер из ресурсов приложения (как у остальных строк формы), с запасным экземпляром.</summary>
    private static IValueConverter FindConverter(string resourceKey, Func<IValueConverter> fallback) =>
        PropertyRow.FindConverter(resourceKey, fallback) ?? fallback();
}
