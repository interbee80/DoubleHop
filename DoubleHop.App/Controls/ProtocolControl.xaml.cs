using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using DoubleHop.App.Drag;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Localization;

namespace DoubleHop.App.Controls;

public partial class ProtocolControl : UserControl
{
    /// <summary>
    /// Режим «только чтение»: переключатель состояния заблокирован и не пишет в модель,
    /// кнопки «Копировать» и «Удалить» скрыты. Кнопка ссылок и QR остаётся.
    /// </summary>
    public static readonly DependencyProperty IsReadOnlyProperty =
        DependencyProperty.Register(
            nameof(IsReadOnly),
            typeof(bool),
            typeof(ProtocolControl),
            new PropertyMetadata(false, OnIsReadOnlyChanged));

    /// <summary>
    /// Выбран ли этот узел в схеме. Сквозной признак: слева его даёт выбор в списке
    /// (<c>ListBoxItem.IsSelected</c>), на полотне — <see cref="NodeCanvas.SelectedItem"/>,
    /// а подсветка карточки (фон и рамка) сделана триггером в XAML.
    /// </summary>
    public static readonly DependencyProperty IsSelectedProperty =
        DependencyProperty.Register(
            nameof(IsSelected),
            typeof(bool),
            typeof(ProtocolControl),
            new PropertyMetadata(false));

    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    /// <summary>Выбран ли узел: подсвечивает карточку (см. триггер в XAML).</summary>
    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    /// <summary>Точка нажатия: перетаскивание начинается только после порога, иначе это клик.</summary>
    private Point _dragOrigin;

    /// <summary>Узел, который можно потащить из карточки; null — нажали на элемент управления внутри.</summary>
    private AbstractProtocolViewModels? _dragNode;

    public ProtocolControl()
    {
        InitializeComponent();
        ApplyReadOnly();
    }

    private static void OnIsReadOnlyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((ProtocolControl)d).ApplyReadOnly();

    /// <summary>
    /// В режиме чтения состояние показывается, но не меняется: биндинг становится OneWay,
    /// иначе значение можно записать в модель из кода (IsEnabled спасает только от кликов).
    /// Видимые признаки режима (блокировка переключателя, скрытые кнопки) — в XAML.
    /// </summary>
    private void ApplyReadOnly()
    {
        StateCheck.SetBinding(CheckBox.IsCheckedProperty, new Binding(nameof(AbstractProtocolViewModels.On))
        {
            
            Mode = IsReadOnly ? BindingMode.OneWay : BindingMode.TwoWay,
        });
    }

    #region Перетаскивание карточки

    /// <summary>
    /// Запоминает, откуда начали тянуть. Если нажали на редактор внутри карточки
    /// (заголовок, флажок, кнопку), перетаскивание не начинается — там свой жест.
    /// </summary>
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);

        _dragNode = IsInsideEditor(e.OriginalSource as DependencyObject)
            ? null
            : DataContext as AbstractProtocolViewModels;
        _dragOrigin = e.GetPosition(this);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        _dragNode = null;
    }

    /// <summary>
    /// Тянем только после системного порога и только при зажатой левой кнопке,
    /// поэтому обычный клик по карточке (выбор в списке) жестом не считается.
    /// </summary>
    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);

        if (_dragNode is not { } node || e.LeftButton != MouseButtonState.Pressed)
            return;

        var position = e.GetPosition(this);
        if (Math.Abs(position.X - _dragOrigin.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(position.Y - _dragOrigin.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        // Внутри DoDragDrop крутится свой цикл сообщений, повторный вход сюда исключён.
        _dragNode = null;
        NodeDragDrop.Begin(this, node);
    }

    /// <summary>Идёт ли нажатие по элементу с собственным поведением мыши (текст, флажок, кнопка).</summary>
    /// <remarks>
    /// Обход через <see cref="VisualTreeWalk"/>: нажатие может прийтись на текст карточки,
    /// а <c>OriginalSource</c> у него — контентный элемент (<see cref="System.Windows.Documents.Run"/>),
    /// для которого прямой <see cref="VisualTreeHelper.GetParent"/> бросает исключение.
    /// </remarks>
    private bool IsInsideEditor(DependencyObject? source) =>
        VisualTreeWalk.HasAncestor(source, this,
            current => current is TextBoxBase or PasswordBox or ButtonBase or Selector or ScrollBar or Thumb);

    #endregion

    private void OnCardDuplicateClick(object sender, RoutedEventArgs e)
    {
        //ToDo: копирование пока нельзя
    }

    /// <summary>
    /// «Поделиться подключением»: варианты (конфиг, ссылка, QR) собирает <c>ShareFactory</c>
    /// по модели сервиса. Для узлов и туннелей делиться нечем — там нет готового подключения.
    /// </summary>
    private void OnCardShareClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not AbstractServiceViewModels service)
        {
            MessageBox.Show(
                Localizer.T("Dialog.Protocol.NoShare"),
                Localizer.T("Dialog.Protocol.NoShareTitle"), MessageBoxButton.OK, MessageBoxImage.Information);

            return;
        }

        var window = new ShareWindow(service)
        {
            Owner = Window.GetWindow(this),
        };

        window.ShowDialog();
    }

    /// <summary>
    /// Удаление карточки: сначала спрашиваем модель, можно ли убрать элемент, потом —
    /// человека. Сама модель диалогов не показывает: ей это недоступно и не нужно.
    /// </summary>
    private void OnCardDeleteClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AbstractProtocolViewModels node)
            return;

        if (!node.CanRemove(out var reason))
        {
            MessageBox.Show(
                reason ?? Localizer.T("Dialog.Protocol.InUse"),
                Localizer.T("Dialog.Warning"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            return;
        }

        if (MessageBox.Show(
                Localizer.T("Dialog.Protocol.DeleteTitle"),
                Localizer.T("Dialog.Warning"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        node.Remove();
    }

}
