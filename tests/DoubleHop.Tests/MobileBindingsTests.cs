using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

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
/// Тест читает XAML с диска и сверяет имена привязок со свойствами модели по исходнику:
/// собрать MAUI-модель в тестовом проекте нельзя (это другой target framework), а имя
/// свойства — обычный текст, и его достаточно найти в объявлении класса.
/// </para>
/// </remarks>
public sealed class MobileBindingsTests
{
    private const string MobileProject = "DoubleHop.Mobile";

    /// <summary>Каталог мобильного проекта в репозитории.</summary>
    private static string Directory => Path.Combine(RepositoryLayout.Root, MobileProject);

    /// <summary>Свойства, которые есть у <see cref="Xamarin.Forms"/>-страницы и её базовых классов.</summary>
    /// <remarks>
    /// Сверка идёт только по модели экрана, поэтому имена, объявленные платформой,
    /// перечислены явно: иначе тест ругался бы на <c>Title</c> у страницы.
    /// </remarks>
    private static readonly HashSet<string> Platform = new(StringComparer.Ordinal)
    {
        "Title", "BindingContext", "IsVisible", "Text", "ItemsSource",
    };

    [Fact]
    [Trait("Purpose", "Каждая привязка экрана узла существует в NodeViewModel или WorkloadRow")]
    public void NodePageBindingsExist()
    {
        var problems = Verify(
            "Pages/NodePage.xaml",
            "ViewModels/NodeViewModel.cs",
            extraTypes: ["ViewModels/NodeViewModel.cs"]);

        Check.NoProblems(problems, "привязки экрана узла");
    }

    [Fact]
    [Trait("Purpose", "Каждая привязка списка узлов существует в NodesViewModel или NodeRow")]
    public void NodesPageBindingsExist()
    {
        var problems = Verify(
            "Pages/NodesPage.xaml",
            "ViewModels/NodesViewModel.cs",
            extraTypes: ["ViewModels/NodesViewModel.cs"]);

        Check.NoProblems(problems, "привязки списка узлов");
    }

    [Fact]
    [Trait("Purpose", "Сканер привязок не проходит вхолостую: он видит и привязки, и отсутствие свойства")]
    public void ScannerSeesBindings()
    {
        var bindings = BindingsOf(File.ReadAllText(Path.Combine(Directory, "Pages", "NodePage.xaml")));

        Assert.True(bindings.Count > 4, $"найдено подозрительно мало привязок: {bindings.Count}");
        Assert.Contains("RefreshText", bindings);

        // Свойство, которого в модели заведомо нет, обязано считаться ошибкой.
        var model = File.ReadAllText(Path.Combine(Directory, "ViewModels", "NodeViewModel.cs"));
        Assert.False(Declares(model, "NoSuchPropertyAnywhere"), "сканер не выдумывает свойства");
        Assert.True(Declares(model, "RefreshText"), "сканер видит объявленные свойства");
    }

    /// <summary>Имена привязок из XAML: <c>{Binding Имя}</c> и <c>{Binding Path=Имя}</c>.</summary>
    private static List<string> BindingsOf(string xaml)
    {
        var names = new List<string>();

        foreach (Match match in Regex.Matches(xaml, @"\{Binding\s+(?:Path\s*=\s*)?([A-Za-z_][A-Za-z0-9_.]*)"))
            names.Add(match.Groups[1].Value);

        return names.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>Объявлено ли свойство в исходнике модели.</summary>
    private static bool Declares(string model, string name) =>
        Regex.IsMatch(model, @"\b(?:public|internal|protected)\s+(?:[\w<>?\[\],. ]+)\s+" + Regex.Escape(name) + @"\s*(?:=>|\{|;|\()");

    /// <summary>Проверяет все привязки XAML против исходников моделей.</summary>
    private static List<string> Verify(string xamlPath, string modelPath, string[] extraTypes)
    {
        var problems = new List<string>();
        var xaml = File.ReadAllText(Path.Combine(Directory, xamlPath.Replace('/', Path.DirectorySeparatorChar)));

        // Модели экрана и строки списка лежат рядом: привязки есть к обеим.
        var sources = extraTypes
            .Select(relative => File.ReadAllText(Path.Combine(Directory, relative.Replace('/', Path.DirectorySeparatorChar))))
            .ToArray();

        foreach (var binding in BindingsOf(xaml))
        {
            if (Platform.Contains(binding))
                continue;

            // Вложенный путь («Ssh.Host») сверяется по последнему сегменту: первый — чужая модель.
            var name = binding.Contains('.') ? binding[(binding.LastIndexOf('.') + 1)..] : binding;

            if (sources.Any(source => Declares(source, name)))
                continue;

            problems.Add($"{xamlPath}: привязка «{binding}» не найдена в {modelPath}");
        }

        return problems;
    }
}
