using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DoubleHop.Core2.Models;
using DoubleHop.Tests.Xaml;

namespace DoubleHop.Tests;

/// <summary>
/// Проверки самой проверки: детектор обязан находить битые имена, а не проходить всегда.
/// </summary>
/// <remarks>
/// Без этих тестов P0-тест мог бы «зеленеть» из-за сломанного регулярного выражения
/// или слишком мягкого разбора путей — и не заметить настоящую ошибку в разметке.
/// </remarks>
public class XamlScannerTests
{
    private const string GoodForm = """
        <UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                     xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                     xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
                     xmlns:property="clr-namespace:DoubleHop.App2.Controls.Property"
                     xmlns:models="clr-namespace:DoubleHop.Core2.Models;assembly=DoubleHop.Core2"
                     d:DataContext="{d:DesignInstance Type=models:VpsViewModels, IsDesignTimeCreatable=True}">
            <StackPanel>
                <property:TextPropertyControl Property="PublicAddress"/>
                <property:TextPropertyControl Property="Ssh.Host"/>
                <TextBlock Text="{Binding Ssh.User, Mode=OneWay}"/>
            </StackPanel>
        </UserControl>
        """;

    private const string BrokenForm = """
        <UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                     xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                     xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
                     xmlns:property="clr-namespace:DoubleHop.App2.Controls.Property"
                     xmlns:models="clr-namespace:DoubleHop.Core2.Models;assembly=DoubleHop.Core2"
                     d:DataContext="{d:DesignInstance Type=models:VpsViewModels, IsDesignTimeCreatable=True}">
            <StackPanel>
                <property:TextPropertyControl Property="Dns"/>
                <property:TextPropertyControl Property="Ssh.Nope"/>
                <TextBlock Text="{Binding PublicInterface}"/>
            </StackPanel>
        </UserControl>
        """;

    [Fact]
    [Trait("Purpose", "Заведомо битые имена в разметке должны находиться все сразу")]
    public void BrokenFormIsReported()
    {
        var control = ScanText("Broken.xaml", BrokenForm);
        var problems = Problems(control);

        Check.Equal(3, problems.Count,
            "ожидались три битых ссылки (Dns, Ssh.Nope, PublicInterface)");

        Assert.True(problems.Any(problem => problem.Contains("Dns", StringComparison.Ordinal)),
            "не найдено отсутствующее свойство Dns");
        Assert.True(problems.Any(problem => problem.Contains("Nope", StringComparison.Ordinal)),
            "не найдено отсутствующее вложенное свойство Ssh.Nope");
        Assert.True(problems.Any(problem => problem.Contains("PublicInterface", StringComparison.Ordinal)),
            "не найдена битая привязка PublicInterface");
    }

    [Fact]
    [Trait("Purpose", "Правильная форма не должна давать ложных срабатываний, включая вложенные пути")]
    public void GoodFormIsClean()
    {
        var problems = Problems(ScanText("Good.xaml", GoodForm));

        Check.NoProblems(problems, "корректная форма");
    }

    [Fact]
    [Trait("Purpose", "Форма без d:DataContext проверяется как непроверяемая, а не проходит молча")]
    public void FormWithoutDesignDataContextIsReported()
    {
        const string withoutContext = """
            <UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:property="clr-namespace:DoubleHop.App2.Controls.Property">
                <property:TextPropertyControl Property="PublicAddress"/>
            </UserControl>
            """;

        var control = ScanText("NoContext.xaml", withoutContext);

        Assert.True(control.ContextType is null, "тип DataContext не должен определиться");
        Assert.True(control.Problem is { Length: > 0 }, "должна быть причина, почему форму не проверить");
    }

    [Fact]
    [Trait("Purpose", "Привязки с явным источником не относятся к DataContext и не должны проверяться")]
    public void BindingsWithExplicitSourceAreIgnored()
    {
        var control = ScanText("Source.xaml", GoodForm.Replace(
            "<TextBlock Text=\"{Binding Ssh.User, Mode=OneWay}\"/>",
            "<TextBlock Text=\"{Binding Ssh.User, Mode=OneWay}\"/>" + Environment.NewLine +
            "            <TextBlock Text=\"{Binding Nope, ElementName=Other}\"/>",
            StringComparison.Ordinal));

        var bindings = control.References.Where(reference => !reference.FromPropertyAttribute).ToArray();

        Check.Equal(1, bindings.Length, "в проверку должна попасть только привязка к DataContext");
        Check.Equal("Ssh.User", bindings[0].Path, "привязка с ElementName не должна попасть в проверку");
    }

    [Fact]
    [Trait("Purpose", "Путь привязки разрешается по сегментам: ошибка ловится на любом уровне")]
    public void PropertyPathWalksNestedSegments()
    {
        Assert.True(PropertyPath.FirstMissing(typeof(VpsViewModels), "PublicAddress") is null,
            "PublicAddress есть у VpsViewModels");
        Assert.True(PropertyPath.FirstMissing(typeof(VpsViewModels), "Ssh.Host") is null,
            "Ssh.Host разрешается через SshAccess");

        Assert.True(PropertyPath.FirstMissing(typeof(VpsViewModels), "Dns") is not null,
            "Dns удалён из VpsViewModels — путь обязан считаться битым");
        Assert.True(PropertyPath.FirstMissing(typeof(VpsViewModels), "Ssh.НетТакого") is not null,
            "отсутствующее вложенное свойство должно находиться");
    }

    /// <summary>Разбирает XAML из строки через временный файл (сканер читает файлы).</summary>
    private static XamlControl ScanText(string name, string content)
    {
        var directory = Path.Combine(Path.GetTempPath(), "doublehop-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        var path = Path.Combine(directory, name);
        File.WriteAllText(path, content);

        try
        {
            return XamlScanner.Scan(path);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Битые ссылки формы — те же правила, что и в P0-тестах.</summary>
    private static IReadOnlyList<string> Problems(XamlControl control)
    {
        if (control.ContextType is not { } type)
            return [$"{control.Name}: {control.Problem}"];

        return control.References
            .Select(reference => (reference, missing: PropertyPath.FirstMissing(type, reference.Path)))
            .Where(pair => pair.missing is not null)
            .Select(pair => $"{pair.reference.Describe()}: {pair.missing}")
            .ToArray();
    }
}
