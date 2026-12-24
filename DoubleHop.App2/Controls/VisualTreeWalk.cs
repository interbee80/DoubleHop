using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace DoubleHop.App2.Controls;

/// <summary>
/// Обход дерева от <c>OriginalSource</c> мышиных событий.
/// </summary>
/// <remarks>
/// Источник события бывает контентным элементом (<see cref="System.Windows.Documents.Run"/>,
/// <c>Hyperlink</c>, <c>Bold</c>) — он не Visual, и <see cref="VisualTreeHelper.GetParent"/>
/// на нём бросает <see cref="InvalidOperationException"/> «Run не является Visual или Visual3D».
/// Поэтому у таких элементов берём логического родителя (для Run это TextBlock) и дальше
/// снова идём по визуальному дереву.
/// </remarks>
internal static class VisualTreeWalk
{
    /// <summary>Родитель элемента: визуальный для Visual, логический для контентных элементов.</summary>
    public static DependencyObject? ParentOf(DependencyObject child) =>
        child is Visual or Visual3D
            ? VisualTreeHelper.GetParent(child)
            : LogicalTreeHelper.GetParent(child);

    /// <summary>Ближайший предок (включая сам элемент), который лежит прямо на Canvas.</summary>
    public static FrameworkElement? ElementOnCanvas(DependencyObject? source)
    {
        for (var current = source; current is not null; current = ParentOf(current))
            if (current is FrameworkElement element && ParentOf(element) is Canvas)
                return element;

        return null;
    }

    /// <summary>
    /// Есть ли среди предков элемента подходящий (сам элемент не считается);
    /// подъём прекращается на <paramref name="stopAt"/>.
    /// </summary>
    public static bool HasAncestor(DependencyObject? source, DependencyObject? stopAt,
        Func<DependencyObject, bool> match)
    {
        for (var current = source; current is not null && !ReferenceEquals(current, stopAt); current = ParentOf(current))
            if (match(current))
                return true;

        return false;
    }
}
