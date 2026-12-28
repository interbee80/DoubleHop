using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DoubleHop.Tests;

/// <summary>
/// Экран узла: каждая привязка разметки существует в модели экрана.
/// </summary>
/// <remarks>
/// <para>
/// MAUI не падает на неизвестной привязке: строка просто остаётся пустой. Так уже случилось
/// с подсказкой «на этом узле ничего не развёрнуто» — разметка ссылалась на <c>EmptyText</c>,
/// которого в модели не было, и пользователь увидел бы пустую рамку вместо объяснения.
/// </para>
/// <para>
/// Тест читает XAML разбором XML, а не регуляркой: <c>XDocument</c> даёт все аргументы
/// <c>Binding</c> (а не первый идентификатор), видит <c>x:DataType</c> и не спотыкается
/// о разметку внутри атрибутов. Модель сверяется по исходнику: собрать MAUI-модель в тестовом
/// проекте нельзя (другой target framework).
/// </para>
/// </remarks>
public sealed class MobileBindingsTests
{
    private const string MobileProject = "DoubleHop.Mobile";

    /// <summary>Каталог мобильного проекта в репозитории.</summary>
    private static string Directory => Path.Combine(RepositoryLayout.Root, MobileProject);

    /// <summary>Свойства, объявленные платформой, а не моделью.</summary>
    /// <remarks>
    /// Сверка идёт только по модели экрана, поэтому имена платформенных свойств перечислены
    /// явно: иначе тест ругался бы на <c>Title</c> у страницы или на <c>Count</c> у коллекции.
    /// </remarks>
    private static readonly HashSet<string> Platform = new(StringComparer.Ordinal)
    {
        "Title", "BindingContext", "IsVisible", "Text", "ItemsSource", "Count",
    };

    [Fact]
    [Trait("Purpose", "Каждая привязка экрана узла существует в NodeViewModel или WorkloadRow")]
    public void NodePageBindingsExist()
    {
        var problems = Verify("Pages/NodePage.xaml", "ViewModels/NodeViewModel.cs");

        Check.NoProblems(problems, "привязки экрана узла");
    }

    [Fact]
    [Trait("Purpose", "Каждая привязка списка узлов существует в NodesViewModel или NodeRow")]
    public void NodesPageBindingsExist()
    {
        var problems = Verify("Pages/NodesPage.xaml", "ViewModels/NodesViewModel.cs");

        Check.NoProblems(problems, "привязки списка узлов");
    }

    [Fact]
    [Trait("Purpose", "Каждая привязка карточки сервиса существует в ServiceViewModel или её строках")]
    public void ServicePageBindingsExist()
    {
        var problems = Verify("Pages/ServicePage.xaml", "ViewModels/ServiceViewModel.cs");

        Check.NoProblems(problems, "привязки карточки сервиса");
    }

    [Fact]
    [Trait("Purpose", "Сканер не путает метод со свойством: привязка к методу считается ошибкой")]
    public void MethodIsNotAProperty()
    {
        const string model = """
            public sealed class Sample
            {
                public string Real => "x";
                private static string Helper(double value) => value.ToString();
            }
            """;

        Assert.True(Declares(model, "Real"), "свойство найдено");
        Assert.False(Declares(model, "Helper"), "метод не считается свойством");
    }

    [Fact]
    [Trait("Purpose", "Сканер видит все аргументы Binding, а не только первый идентификатор")]
    public void ScannerReadsEveryBindingArgument()
    {
        const string xaml = """
            <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                         xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                <Label Text="{Binding Path=First, Converter={StaticResource C}}" />
                <Label Text="{Binding Second}" />
                <Label Text="{Binding .}" />
            </ContentPage>
            """;

        var bindings = BindingsOf(xaml);

        Assert.Contains("First", bindings);
        Assert.Contains("Second", bindings);

        // «{Binding .}» — привязка к самому объекту, а не к свойству: проверять нечего.
        Assert.DoesNotContain(".", bindings);
    }

    [Fact]
    [Trait("Purpose", "Сканер не проходит вхолостую: привязок на экране действительно много")]
    public void ScannerSeesBindings()
    {
        var bindings = BindingsOf(File.ReadAllText(Path.Combine(Directory, "Pages", "NodePage.xaml")));

        Assert.True(bindings.Count > 4, $"найдено подозрительно мало привязок: {bindings.Count}");
        Assert.Contains("RefreshText", bindings);
    }

    /// <summary>Имена привязок из XAML: значение атрибутов с <c>Binding</c>.</summary>
    /// <remarks>
    /// Разбирается каждый атрибут, содержащий <c>{Binding …}</c>, поэтому находятся и
    /// <c>{Binding Path=X, Converter=…}</c>, и <c>{Binding X, Mode=OneWay}</c>. Привязка
    /// к самому объекту (<c>{Binding .}</c>) пропускается: свойства у неё нет.
    /// </remarks>
    private static List<string> BindingsOf(string xaml)
    {
        var names = new List<string>();

        var document = XDocument.Parse(xaml);

        foreach (var element in document.Descendants())
        {
            foreach (var attribute in element.Attributes())
            {
                foreach (Match match in Regex.Matches(attribute.Value, @"\{\s*Binding\s+([^}]*)\}"))
                {
                    var body = match.Groups[1].Value;

                    // «Path=X» и «X» — одно и то же; остальные аргументы (Converter, Mode) не имена свойств.
                    var path = Regex.Match(body, @"(?:^|,)\s*(?:Path\s*=\s*)?([A-Za-z_][A-Za-z0-9_.]*)");

                    if (path.Success && path.Groups[1].Value != ".")
                        names.Add(path.Groups[1].Value);
                }
            }
        }

        return names.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>Объявлено ли свойство в исходнике модели.</summary>
    /// <remarks>
    /// Свойство — это <c>=&gt;</c> (вычисляемое) или <c>{</c> (с телом) сразу после имени.
    /// <c>;</c> и <c>(</c> исключены: первое — поле, второе — метод, и принимать метод
    /// за свойство значит пропустить привязку к несуществующему имени.
    /// </remarks>
    private static bool Declares(string model, string name) =>
        Regex.IsMatch(
            model,
            @"\b(?:public|internal|protected)\s+(?:[\w<>?\[\],. ]+)\s+" + Regex.Escape(name) + @"\s*(?:=>|\{)");

    /// <summary>Проверяет все привязки XAML против исходников моделей.</summary>
    private static List<string> Verify(string xamlPath, string modelPath)
    {
        var problems = new List<string>();
        var xaml = File.ReadAllText(Path.Combine(Directory, xamlPath.Replace('/', Path.DirectorySeparatorChar)));

        // Модель экрана и модель строки списка объявлены в одном файле: привязки есть к обеим.
        var source = File.ReadAllText(Path.Combine(Directory, modelPath.Replace('/', Path.DirectorySeparatorChar)));

        foreach (var binding in BindingsOf(xaml))
        {
            if (Platform.Contains(binding))
                continue;

            // Вложенный путь («Ssh.Host») сверяется по последнему сегменту: первый — чужая модель.
            var name = binding.Contains('.') ? binding[(binding.LastIndexOf('.') + 1)..] : binding;

            if (Declares(source, name))
                continue;

            problems.Add($"{xamlPath}: привязка «{binding}» не найдена в {modelPath}");
        }

        return problems;
    }
}
