using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DoubleHop.Tests;

/// <summary>
/// Стражи мобильного кода: то, что нельзя увидеть глазами на ревью и что не ловится сборкой.
/// </summary>
/// <remarks>
/// <para>
/// Тесты этого класса читают исходники с диска: MAUI-страницы не собрать в тестовом проекте
/// (другой target framework), поэтому проверяется форма кода, а не его выполнение.
/// Это ловит рецидивы уже найденных дефектов — например, обработчик без <c>try/catch</c>,
/// который роняет процесс из <c>async void</c>.
/// </para>
/// </remarks>
public sealed class MobileGuardsTests
{
    /// <summary>Исходники мобильного проекта, кроме сгенерированных каталогов.</summary>
    private static IEnumerable<string> Sources() =>
        Directory.EnumerateFiles(
                Path.Combine(RepositoryLayout.Root, "DoubleHop.Mobile"),
                "*.cs",
                SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                           && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    [Fact]
    [Trait("Purpose", "Каждый обработчик async void обёрнут в try/catch: иначе исключение роняет процесс")]
    public void EveryAsyncVoidIsGuarded()
    {
        var problems = new List<string>();

        foreach (var path in Sources())
        {
            var text = File.ReadAllText(path);
            var fileName = Path.GetFileName(path);

            foreach (var (line, body) in AsyncVoidMethods(text))
            {
                // Тело метода должно содержать обработку исключения: без неё исключение
                // из async void уходит в SynchronizationContext и завершает приложение.
                if (!body.Contains("catch", StringComparison.Ordinal))
                    problems.Add($"{fileName}:{line}: async void без try/catch");
            }
        }

        Check.NoProblems(problems, "обработчики async void");
    }

    [Fact]
    [Trait("Purpose", "Стража не проходит вхолостую: она находит обработчики и видит незащищённый")]
    public void GuardSeesAsyncVoidMethods()
    {
        const string guarded = """
            private async void OnGood(object? sender, EventArgs e)
            {
                try { await Work(); }
                catch (Exception exception) { Report(exception); }
            }
            """;

        const string unguarded = """
            private async void OnBad(object? sender, EventArgs e) =>
                await Work();
            """;

        var good = AsyncVoidMethods(guarded).ToArray();
        Check.Equal(1, good.Length, "защищённый обработчик найден");
        Assert.Contains("catch", good[0].Body, StringComparison.Ordinal);

        var bad = AsyncVoidMethods(unguarded).ToArray();
        Check.Equal(1, bad.Length, "незащищённый обработчик найден");
        Assert.DoesNotContain("catch", bad[0].Body, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Purpose", "В мобильном коде нет обращения к контейнеру через страницу (Handler.MauiContext)")]
    public void NoServiceLocatorThroughPage()
    {
        var problems = new List<string>();

        foreach (var path in Sources())
        {
            // Комментарии не считаются: в них объясняется, почему так делать нельзя.
            var code = StripComments(File.ReadAllText(path));

            // Handler.MauiContext может быть null: цепочка с «!» падает на самом частом действии.
            if (code.Contains("MauiContext", StringComparison.Ordinal))
                problems.Add($"{Path.GetFileName(path)}: обращение к MauiContext вместо внедрения через DI");
        }

        Check.NoProblems(problems, "обращение к контейнеру через страницу");
    }

    /// <summary>Убирает строчные и блочные комментарии: в них разрешено обсуждать запрещённое.</summary>
    /// <remarks>
    /// Строковые литералы не разбираются: в мобильном коде их немного и запрещённого текста
    /// в них нет, а полноценный лексер здесь не нужен.
    /// </remarks>
    private static string StripComments(string text)
    {
        var builder = new StringBuilder(text.Length);
        var index = 0;

        while (index < text.Length)
        {
            // Строчный комментарий — до конца строки.
            if (text[index] == '/' && index + 1 < text.Length && text[index + 1] == '/')
            {
                while (index < text.Length && text[index] != '\n')
                    ++index;

                continue;
            }

            // Блочный — до закрывающей пары.
            if (text[index] == '/' && index + 1 < text.Length && text[index + 1] == '*')
            {
                var end = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                index = end < 0 ? text.Length : end + 2;
                continue;
            }

            builder.Append(text[index]);
            ++index;
        }

        return builder.ToString();
    }

    [Fact]
    [Trait("Purpose", "Стража действительно читает мобильные исходники, а не пустой список")]
    public void GuardReadsSources()
    {
        var sources = Sources().ToArray();

        Assert.True(sources.Length > 10, $"найдено подозрительно мало файлов: {sources.Length}");
        Assert.Contains(sources, path => Path.GetFileName(path) == "MauiProgram.cs");
        Assert.Contains(sources, path => Path.GetFileName(path) == "NodesPage.xaml.cs");
    }

    /// <summary>
    /// Методы <c>async void</c> и текст их тела.
    /// </summary>
    /// <remarks>
    /// Разбор нарочно простой: тело берётся от объявления до закрывающей скобки на нулевом
    /// уровне вложенности. Этого достаточно, чтобы ответить на вопрос «есть ли внутри catch»,
    /// и не требует компилятора в тестовом проекте.
    /// </remarks>
    private static IEnumerable<(int Line, string Body)> AsyncVoidMethods(string text)
    {
        var matches = Regex.Matches(text, @"\basync\s+void\s+\w+\s*\(");

        foreach (Match match in matches)
        {
            var start = match.Index;
            var line = text.Take(start).Count(symbol => symbol == '\n') + 1;
            var body = BodyOf(text, start);

            yield return (line, body);
        }
    }

    /// <summary>Тело метода: от объявления до парной закрывающей скобки.</summary>
    private static string BodyOf(string text, int start)
    {
        var open = text.IndexOf('{', start);

        // Выражение вместо тела («=> await ...») — это тоже весь метод целиком.
        var arrow = text.IndexOf("=>", start, StringComparison.Ordinal);

        if (open < 0 || (arrow >= 0 && arrow < open))
        {
            var end = arrow >= 0 ? text.IndexOf(';', arrow) : text.Length;
            return text[start..(end < 0 ? text.Length : end)];
        }

        var depth = 0;
        var builder = new StringBuilder();

        for (var index = open; index < text.Length; ++index)
        {
            var symbol = text[index];

            if (symbol == '{')
                ++depth;
            else if (symbol == '}')
                --depth;

            builder.Append(symbol);

            if (depth == 0)
                break;
        }

        return builder.ToString();
    }
}
