using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace DoubleHop.App2.Controls;

/// <summary>
/// Полотно схемы, которое умеет сообщать размер своего содержимого.
/// </summary>
/// <remarks>
/// <para>
/// Обычный <see cref="Canvas"/> возвращает из <see cref="MeasureOverride"/> нулевой размер
/// (дети позиционируются абсолютно и в общей раскладке не участвуют). Для <see cref="ScrollViewer"/>
/// это значит «содержимое нулевое» — полосы прокрутки не появляются никогда, и карточки
/// за границей окна просто недоступны.
/// </para>
/// <para>
/// Здесь размер считается по крайним карточкам: правый нижний угол всех детей
/// (<c>Canvas.Left/Top</c> + <c>DesiredSize</c>) плюс воздух, чтобы крайние узлы
/// не прилипали к границе и было куда их тащить.
/// </para>
/// <para>
/// <c>Canvas.Left/Top</c> помечены как «влияет на раскладку» (arrange), а не на измерение,
/// поэтому перемещение карточки само по себе не пересчитывает наш размер. Без подписки на
/// эти свойства размер содержимого остаётся тем, что был посчитан при первом измерении
/// (все карточки ещё в нуле), и полосы прокрутки не появляются. Изменение размера
/// карточки пересчёт запускает само — размер ребёнка инвалидирует измерение родителя.
/// </para>
/// </remarks>
public class CardCanvas : Canvas
{
    /// <summary>Запас справа и снизу: карточку можно утащить дальше последней и схема растянется.</summary>
    private const double Tail = 240;

    protected override Size MeasureOverride(Size constraint)
    {
        base.MeasureOverride(constraint);

        var width = 0.0;
        var height = 0.0;

        foreach (UIElement child in InternalChildren)
        {
            // Позиция карточки — Canvas.Left/Top; у только что добавленного ребёнка её ещё нет.
            var left = GetLeft(child);
            var top = GetTop(child);

            var right = (double.IsNaN(left) ? 0 : left) + child.DesiredSize.Width;
            var bottom = (double.IsNaN(top) ? 0 : top) + child.DesiredSize.Height;

            width = Math.Max(width, right);
            height = Math.Max(height, bottom);
        }

        return new Size(Clamp(width + Tail, constraint.Width), Clamp(height + Tail, constraint.Height));
    }

    protected override void OnVisualChildrenChanged(DependencyObject visualAdded, DependencyObject visualRemoved)
    {
        base.OnVisualChildrenChanged(visualAdded, visualRemoved);

        if (visualRemoved is UIElement removed)
            Watch(removed, attach: false);

        if (visualAdded is UIElement added)
            Watch(added, attach: true);
    }

    /// <summary>Подписка на переезд карточки: позиция меняет размер содержимого, а не только раскладку.</summary>
    private void Watch(UIElement child, bool attach)
    {
        foreach (var property in new[] { LeftProperty, TopProperty })
        {
            var descriptor = DependencyPropertyDescriptor.FromProperty(property, child.GetType());
            if (descriptor is null)
                continue;

            if (attach)
                descriptor.AddValueChanged(child, OnChildPositionChanged);
            else
                descriptor.RemoveValueChanged(child, OnChildPositionChanged);
        }
    }

    private void OnChildPositionChanged(object? sender, EventArgs e) => InvalidateMeasure();

    /// <summary>
    /// Размер содержимого, но не меньше отведённого места.
    /// </summary>
    /// <remarks>
    /// Бесконечное ограничение — это <see cref="ScrollViewer"/> спрашивает, сколько нужно
    /// содержимому: его нельзя возвращать наружу, иначе размер станет бесконечным.
    /// Конечное ограничение — обычная раскладка: полотно не должно сжиматься меньше окна,
    /// иначе клики и перетаскивание мимо карточек попадали бы в пустоту.
    /// </remarks>
    private static double Clamp(double content, double available) =>
        double.IsInfinity(available) || double.IsNaN(available)
            ? content
            : Math.Max(content, available);
}
