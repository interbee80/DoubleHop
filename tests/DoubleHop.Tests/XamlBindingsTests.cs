using System;
using System.Collections.Generic;
using System.Linq;

namespace DoubleHop.Tests;

/// <summary>
/// P0: каждая форма <c>Controls/Edit</c> и <c>Controls/Read</c> ссылается только на то,
/// что у её DataContext действительно есть.
/// </summary>
/// <remarks>
/// <para>
/// Разметка в WPF не проверяется компилятором: <c>{Binding Dns}</c> при отсутствии свойства
/// не падает, а молча показывает пустоту. Поэтому контракт «имя в XAML ↔ публичное свойство
/// модели» держится тестом, а не вниманием.
/// </para>
/// <para>
/// Сканируются оба вида ссылок: <c>Property="X"</c> (строки форм свойств) и <c>{Binding X...}</c>.
/// Путь проверяется по сегментам, то есть <c>Tunnel.PeerA.Title</c> требует всех трёх свойств.
/// </para>
/// </remarks>
public class XamlBindingsTests
{
    private static readonly Lazy<IReadOnlyList<Xaml.XamlControl>> EditControls =
        new(() => Xaml.XamlScanner.ScanDirectory(System.IO.Path.Combine(RepositoryLayout.Controls, "Edit")));

    private static readonly Lazy<IReadOnlyList<Xaml.XamlControl>> ReadControls =
        new(() => Xaml.XamlScanner.ScanDirectory(System.IO.Path.Combine(RepositoryLayout.Controls, "Read")));

    /// <summary>Все формы обоих режимов.</summary>
    private static IEnumerable<Xaml.XamlControl> AllControls => EditControls.Value.Concat(ReadControls.Value);

    [Fact]
    [Trait("Purpose", "Без объявленного d:DataContext форму нельзя проверить, и привязки в ней живут вслепую")]
    public void EveryFormDeclaresDesignDataContext()
    {
        var problems = AllControls
            .Where(control => control.ContextType is null)
            .Select(control => $"{Rel(control.FullPath)}: {control.Problem}")
            .ToArray();

        Assert.True(AllControls.Count() >= 10,
            $"ожидались формы Edit и Read, а найдено {AllControls.Count()} файлов в {RepositoryLayout.Controls}");

        Check.NoProblems(problems, "формы без проверяемого DataContext");
    }

    [Fact]
    [Trait("Purpose", "Property=\"X\" должен существовать у типа формы: иначе строка формы привяжется к пустоте")]
    public void EveryPropertyAttributeExistsOnDataContext()
    {
        var problems = new List<string>();

        foreach (var control in AllControls)
        {
            if (control.ContextType is not { } type)
                continue;

            foreach (var reference in control.References.Where(reference => reference.FromPropertyAttribute))
            {
                if (Xaml.PropertyPath.FirstMissing(type, reference.Path) is { } missing)
                {
                    problems.Add(
                        $"{Rel(control.FullPath)}:{reference.Line} {reference.Describe()}: {missing}");
                }
            }
        }

        Check.NoProblems(problems, "Property=\"...\" без свойства в модели");
    }

    [Fact]
    [Trait("Purpose", "Путь привязки должен разрешаться по типу DataContext, включая вложенные сегменты")]
    public void EveryBindingPathExistsOnDataContext()
    {
        var problems = new List<string>();

        foreach (var control in AllControls)
        {
            if (control.ContextType is not { } type)
                continue;

            foreach (var reference in control.References.Where(reference => !reference.FromPropertyAttribute))
            {
                if (Xaml.PropertyPath.FirstMissing(type, reference.Path) is { } missing)
                {
                    problems.Add(
                        $"{Rel(control.FullPath)}:{reference.Line} {reference.Describe()}: {missing}");
                }
            }
        }

        Check.NoProblems(problems, "привязки к отсутствующим свойствам");
    }

    [Fact]
    [Trait("Purpose", "Сканер не должен «проходить» на пустом месте: у форм есть и Property=, и привязки")]
    public void ScannerFindsReferences()
    {
        var controls = AllControls.ToArray();

        Assert.True(controls.Length > 0, "не найдено ни одной формы Edit/Read");

        var propertyRows = controls.Sum(control =>
            control.References.Count(reference => reference.FromPropertyAttribute));
        var bindings = controls.Sum(control => control.References.Count(reference => !reference.FromPropertyAttribute));

        Assert.True(propertyRows > 0, "не найдено ни одного Property=\"...\" — сканер разметки сломан");
        Assert.True(bindings > 0, "не найдено ни одной привязки — сканер разметки сломан");
    }

    /// <summary>Путь относительно корня репозитория — так сообщение короче и кликабельнее.</summary>
    private static string Rel(string path) =>
        System.IO.Path.GetRelativePath(RepositoryLayout.Root, path).Replace('\\', '/');
}
