using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DoubleHop.App2.Drag;
using DoubleHop.Core2.Models;

namespace DoubleHop.App2.Controls;

/// <summary>
/// Место связки в форме: пока ссылка не задана, показывает пунктирную область
/// с подсказкой «Перетащите сюда … для связки».
/// <para>
/// <see cref="Value"/> — что это место принимает, значение перечисления модели
/// (например <c>ProtocolType.Vps</c>). Подпись элемента берётся из <c>[EnumMember]</c>
/// конвертером <c>EnumMemberConverter</c> в XAML, поэтому новый тип узла не требует
/// правок в этом контроле.
/// </para>
/// <para>
/// Бросить сюда можно только подходящий узел: <see cref="CanAccept"/> сравнивает
/// <see cref="AbstractProtocolViewModels.Protocol"/> перетаскиваемой карточки со
/// <see cref="Value"/>, поэтому туннель не упадёт в место для VPS.
/// </para>
/// </summary>
public partial class DropControl : UserControl
{
    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(
            nameof(Value),
            typeof(Enum),
            typeof(DropControl),
            new PropertyMetadata(null));

    /// <summary>Что принимает место связки — значение перечисления (тип узла).</summary>
    public Enum? Value
    {
        get => (Enum?)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public DropControl()
    {
        InitializeComponent();
        AllowDrop = true;
    }

    /// <summary>
    /// Можно ли принять эти данные: перетаскивают узел схемы, и его тип совпадает
    /// с <see cref="Value"/> (пустое значение принимает любой узел).
    /// </summary>
    public bool CanAccept(IDataObject? data) => NodeDragDrop.Accepts(data, Value);

    /// <summary>Курсор и подсветка показывают, можно ли сюда бросить именно этот узел.</summary>
    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);

        var accepts = CanAccept(e.Data);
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

        // Узел забирает хозяин формы (Drop="..." в XAML): место связки знает
        // только тип узла, а не свойство модели, в которое надо записать ссылку.
    }

    /// <summary>Подсветка области, пока над ней держат подходящий узел.</summary>
    private void Highlight(bool active)
    {
        if (active)
            DropBorder.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        else
            DropBorder.ClearValue(Border.BorderBrushProperty);
    }
}
