using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DoubleHop.Tests;

/// <summary>
/// Строки интерфейса не должны оставаться в разметке и коде литералами.
/// </summary>
/// <remarks>
/// <para>
/// Тест читает файлы приложения прямо с диска: проект тестов ссылается только на
/// <c>DoubleHop.Core</c>, поэтому типов окна он не видит и проверять разметку может
/// только как текст.
/// </para>
/// <para>
/// Комментарии и <c>///</c>-документация намеренно не считаются: это документация кода,
/// её не переводят. Ищется именно то, что видит пользователь, — значения атрибутов разметки
/// и строковые литералы C#.
/// </para>
/// <para>
/// Сейчас проверяется только <c>DoubleHop.App</c>. Модели и шаги в <c>DoubleHop.Core</c>
/// ещё держат русские тексты: их перенос — следующий этап, после которого проверку нужно
/// распространить и на Core.
/// </para>
/// </remarks>
public sealed class LocalizationScannerTests
{
    /// <summary>Каталог приложения.</summary>
    private static string AppDirectory => Path.Combine(RepositoryLayout.Root, "DoubleHop.App");

    private static IEnumerable<string> SourceFiles(string extension) =>
        Directory.EnumerateFiles(AppDirectory, "*" + extension, SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal
                                         ) &&
                           !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static bool HasCyrillic(string text) =>
        text.Any(symbol => symbol is >= '\u0400' and <= '\u04FF');

    [Fact]
    [Trait("Purpose", "В разметке не осталось русских подписей литералами: всё видимое идёт через {loc:Tr}")]
    public void XamlHasNoCyrillicLiterals()
    {
        var problems = new List<string>();

        foreach (var path in SourceFiles(".xaml"))
        {
            // Комментарии разметки — не UI: вырезаем целиком, вместе с переносами строк,
            // чтобы номера строк в отчёте соответствовали файлу на диске.
            var text = File.ReadAllText(path);
            var withoutComments = System.Text.RegularExpressions.Regex.Replace(
                text, "(?s)<!--.*?-->", match => new string('\n', match.Value.Count(ch => ch == '\n')));

            var lines = withoutComments.Split('\n');
            for (var index = 0; index < lines.Length; ++index)
            {
                if (HasCyrillic(lines[index]))
                    problems.Add($"{Path.GetFileName(path)}:{index + 1}: {lines[index].Trim()}");
            }
        }

        Assert.True(problems.Count == 0,
            "в XAML остались русские строки:" + Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    [Fact]
    [Trait("Purpose", "В коде приложения не осталось русских строковых литералов (комментарии не считаются)")]
    public void CodeHasNoCyrillicStringLiterals()
    {
        var problems = new List<string>();

        foreach (var path in SourceFiles(".cs"))
        {
            var withoutComments = StripComments(File.ReadAllText(path));

            foreach (var literal in StringLiterals(withoutComments))
            {
                if (HasCyrillic(literal))
                    problems.Add($"{Path.GetFileName(path)}: {literal}");
            }
        }

        Assert.True(problems.Count == 0,
            "в коде остались русские литералы:" + Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    [Fact]
    [Trait("Purpose", "Сканер не «проходит» на пустом месте: файлы действительно читаются и литералы находятся")]
    public void ScannerActuallySeesFilesAndLiterals()
    {
        var xamlFiles = SourceFiles(".xaml").ToArray();
        var codeFiles = SourceFiles(".cs").ToArray();

        Assert.True(xamlFiles.Length > 30, $"разметки найдено слишком мало: {xamlFiles.Length}");
        Assert.True(codeFiles.Length > 30, $"файлов кода найдено слишком мало: {codeFiles.Length}");

        // В заведомо размеченном тексте литерал обязан найтись, иначе проверка выше бессмысленна.
        var probe = StripComments("var text = \"Привет\"; // комментарий");
        Assert.Contains("Привет", StringLiterals(probe));

        // А комментарий — не находиться.
        Assert.DoesNotContain("Привет", StringLiterals(StripComments("// Привет")));
    }

    [Fact]
    [Trait("Purpose", "Каждый ключ, на который ссылаются разметка и код, есть в en.json: опечатка иначе всплывает в UI")]
    public void EveryReferencedKeyExistsInEnglish()
    {
        var english = LoadEnglish();

        // У ключа множественного числа самого текста нет — только формы (Exception.Count.one и т. д.).
        bool Exists(string key) =>
            english.TryGet(key, out _) ||
            PluralSuffixes.Any(suffix => english.TryGet(key + suffix, out _));

        var missing = ReferencedKeys()
            .Where(key => !Exists(key))
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToArray();

        Assert.True(missing.Length == 0,
            "ключи, которых нет в en.json: " + string.Join(", ", missing));
    }

    /// <summary>Суффиксы форм множественного числа.</summary>
    private static readonly string[] PluralSuffixes = [".one", ".few", ".many", ".other"];

    [Fact]
    [Trait("Purpose", "Сканер ключей действительно находит ссылки, а не проходит вхолостую")]
    public void KeyScannerFindsReferences()
    {
        var keys = ReferencedKeys();

        Assert.True(keys.Count > 60, $"найдено подозрительно мало ключей: {keys.Count}");
        Assert.Contains("Main.Menu.File.Save", keys);
        Assert.Contains("Settings.Title", keys);
        Assert.Contains("Control.Protocol.Copy", keys);

        // Ключи из Core: сообщения проверок конфигурации и заголовки шагов пайпа.
        Assert.Contains("Issue.Tunnel.DifferentSubnets", keys);
        Assert.Contains("Steps.ConfigCheck.Title", keys);
    }

    [Fact]
    [Trait("Purpose", "В атрибутах моделей Core не осталось русского текста: подпись и подсказка — это ключи")]
    public void ModelAttributesHaveNoCyrillicText()
    {
        var problems = new List<string>();

        foreach (var path in CoreSourceFiles())
        {
            var text = StripComments(File.ReadAllText(path));

            foreach (var literal in AttributeLiterals(text, "DisplayName").Concat(AttributeLiterals(text, "Description")))
            {
                if (HasCyrillic(literal))
                    problems.Add($"{Path.GetFileName(path)}: {literal}");
            }
        }

        Assert.True(problems.Count == 0,
            "в атрибутах моделей остался русский текст:" + Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    [Fact]
    [Trait("Purpose", "Каждый ключ из атрибутов Core есть в en.json: иначе в форме появилось бы имя ключа")]
    public void EveryModelAttributeKeyExistsInEnglish()
    {
        var english = LoadEnglish();
        var descriptionKeys = DescriptionConstantKeys();

        bool Exists(string key) =>
            english.TryGet(key, out _) ||
            PluralSuffixes.Any(suffix => english.TryGet(key + suffix, out _));

        var missing = new List<string>();

        foreach (var path in CoreSourceFiles())
        {
            var text = StripComments(File.ReadAllText(path));

            // [DisplayName("Model.X.Y.Title")] — ключ записан прямо.
            foreach (var literal in AttributeLiterals(text, "DisplayName"))
            {
                if (IsKeyLike(literal) && !Exists(literal))
                    missing.Add($"{Path.GetFileName(path)}: {literal}");
            }

            // [Description("Model.X.Y.Description")] — тоже прямо.
            foreach (var literal in AttributeLiterals(text, "Description"))
            {
                if (IsKeyLike(literal) && !Exists(literal))
                    missing.Add($"{Path.GetFileName(path)}: {literal}");
            }

            // [Description(Descriptions.Группа.Имя)] — ключ берётся из константы.
            foreach (System.Text.RegularExpressions.Match match in
                     System.Text.RegularExpressions.Regex.Matches(text, @"\[Description\(Descriptions\.(\w+)\.(\w+)\)\]"))
            {
                var constName = $"{match.Groups[1].Value}.{match.Groups[2].Value}";

                if (!descriptionKeys.TryGetValue(constName, out var key))
                    missing.Add($"{Path.GetFileName(path)}: нет константы Descriptions.{constName}");
                else if (!Exists(key))
                    missing.Add($"{Path.GetFileName(path)}: Descriptions.{constName} → {key}");
            }
        }

        Assert.True(missing.Count == 0,
            "ключи атрибутов, которых нет в en.json:" + Environment.NewLine + string.Join(Environment.NewLine, missing));
    }

    [Fact]
    [Trait("Purpose", "Сканер атрибутов видит реальные ключи моделей, а не проходит вхолостую")]
    public void ModelAttributeScannerFindsKeys()
    {
        var descriptionKeys = DescriptionConstantKeys();

        Assert.True(descriptionKeys.Count > 60, $"констант Descriptions найдено мало: {descriptionKeys.Count}");
        Assert.Equal("Model.Ssh.Host.Description", descriptionKeys["Ssh.Host"]);

        var titles = CoreSourceFiles()
            .SelectMany(path => AttributeLiterals(StripComments(File.ReadAllText(path)), "DisplayName"))
            .Count(IsKeyLike);

        Assert.True(titles > 40, $"подписей-ключей найдено мало: {titles}");
    }

    /// <summary>Исходники моделей и сервисов Core.</summary>
    private static IEnumerable<string> CoreSourceFiles() =>
        Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, "DoubleHop.Core"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                           !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    /// <summary>
    /// Строки, которым кириллица разрешена по решению §11 задачи локализации.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Это не «белый список на честном слове», а четыре содержательные категории:
    /// </para>
    /// <list type="bullet">
    /// <item>сгенерированное содержимое — то, что уезжает на узел в <c>start.sh</c>,
    /// <c>compose.yaml</c> и <c>*.conf</c>: это артефакт развёртывания, а не интерфейс;</item>
    /// <item><c>Slug.cs</c> — таблица транслитерации «а → a»: это данные, а не текст;</item>
    /// <item><c>[Obsolete]</c> — сообщение компилятору, пользователь его не видит;</item>
    /// <item><c>#region</c> и прочие директивы препроцессора — структура файла для редактора,
    /// как и комментарии, которые сканер вырезает заранее.</item>
    /// </list>
    /// </remarks>
    private static bool IsAllowedCyrillic(string fileName, string line) =>
        fileName == "Slug.cs"
        || line.TrimStart().StartsWith('#')
        || line.Contains("builder.Append", StringComparison.Ordinal)
        || line.Contains("AppendLine(", StringComparison.Ordinal)
        || line.Contains("echo ", StringComparison.Ordinal)
        || line.Contains("[ -n ", StringComparison.Ordinal)
        || line.Contains("# Сгенерировано", StringComparison.Ordinal)
        || line.Contains("[Obsolete(", StringComparison.Ordinal);

    [Fact]
    [Trait("Purpose", "В Core не осталось пользовательской кириллицы: весь видимый текст идёт из файла языка")]
    public void CoreHasNoUserVisibleCyrillic()
    {
        var problems = new List<string>();

        foreach (var path in CoreSourceFiles())
        {
            var fileName = Path.GetFileName(path);
            var lines = StripComments(File.ReadAllText(path)).Split('\n');

            for (var index = 0; index < lines.Length; ++index)
            {
                if (!HasCyrillic(lines[index]))
                    continue;

                if (IsAllowedCyrillic(fileName, lines[index]))
                    continue;

                problems.Add($"{fileName}:{index + 1}: {lines[index].Trim()}");
            }
        }

        Assert.True(problems.Count == 0,
            "в Core остались пользовательские русские строки:" + Environment.NewLine +
            string.Join(Environment.NewLine, problems));
    }

    [Fact]
    [Trait("Purpose", "Сканер исключений не глушит проверку целиком: он видит и текст, и разрешённые строки")]
    public void CoreCyrillicScannerDistinguishesAllowedLines()
    {
        // Разрешённые категории проходят…
        Assert.True(IsAllowedCyrillic("MtprotoConfigBuilder.cs", "builder.AppendLine(\"# Сгенерировано DoubleHop\");"));
        Assert.True(IsAllowedCyrillic("Slug.cs", "('а', \"a\"),"));
        Assert.True(IsAllowedCyrillic("AbstractServiceViewModels.cs", "[Obsolete(\"Читается только из старых файлов\")]"));

        // …а обычное сообщение — нет.
        Assert.False(IsAllowedCyrillic("ConfigValidator.cs", "yield return Problem(\"не задан порт\", subject);"));
    }

    /// <summary>Строковые литералы внутри атрибутов с указанным именем: <c>[DisplayName("…")]</c>.</summary>
    private static IEnumerable<string> AttributeLiterals(string text, string attribute) =>
        System.Text.RegularExpressions.Regex
            .Matches(text, @"\[" + attribute + @"\(""((?:[^""\\]|\\.)*)""\)\]")
            .Select(match => match.Groups[1].Value);

    /// <summary>Значение похоже на ключ файла языка, а не на обычный текст.</summary>
    private static bool IsKeyLike(string text) =>
        System.Text.RegularExpressions.Regex.IsMatch(text, @"^[A-Z][A-Za-z0-9]*(?:\.[A-Za-z0-9]+)+$");

    /// <summary>Карта «Группа.Имя» → значение константы из <c>Descriptions.cs</c>.</summary>
    private static Dictionary<string, string> DescriptionConstantKeys()
    {
        var path = Path.Combine(RepositoryLayout.Root, "DoubleHop.Core", "Models", "Descriptions.cs");
        var text = File.ReadAllText(path);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);

        // Группы объявлены как вложенные статические классы: идём по файлу, запоминая текущую.
        var group = "";
        foreach (var line in text.Split('\n'))
        {
            var groupMatch = System.Text.RegularExpressions.Regex.Match(line, @"public static class (\w+)");
            if (groupMatch.Success)
                group = groupMatch.Groups[1].Value;

            var constMatch = System.Text.RegularExpressions.Regex.Match(
                line, @"public const string (\w+)\s*=\s*""([^""]*)""");

            if (constMatch.Success)
                map[$"{group}.{constMatch.Groups[1].Value}"] = constMatch.Groups[2].Value;
        }

        return map;
    }

    /// <summary>Эталонный язык прямо с диска: разбор без запуска приложения.</summary>
    private static DoubleHop.Core.Localization.LanguageInfo LoadEnglish()
    {
        var path = Path.Combine(AppDirectory, "Languages", "en.json");
        var diagnostics = new List<string>();
        var language = DoubleHop.Core.Localization.LanguageFileParser.Parse(File.ReadAllText(path), "en", diagnostics);

        Assert.True(language is not null, "en.json не разобрался: " + string.Join(" | ", diagnostics));
        return language!;
    }

    /// <summary>
    /// Все ключи, на которые ссылаются <c>{loc:Tr}</c>, <c>MessageKey</c>,
    /// <c>ConverterParameter</c> и вызовы <see cref="DoubleHop.Core.Localization.Localizer"/> с литералом.
    /// </summary>
    /// <remarks>
    /// Вызовы с интерполяцией (<c>$"Enum.{тип}.{член}"</c>) сюда не попадают — их ключи
    /// строятся в рантайме, и проверить их можно только тестом самого конвертера.
    /// </remarks>
    private static List<string> ReferencedKeys()
    {
        var keys = new List<string>();
        var keyPattern = new System.Text.RegularExpressions.Regex(@"^[A-Z][A-Za-z0-9]*(?:\.[A-Za-z0-9]+)+$");

        void Add(string? candidate)
        {
            if (candidate is null)
                return;

            var value = candidate.StartsWith("NullAs:", StringComparison.Ordinal)
                ? candidate["NullAs:".Length..]
                : candidate;

            if (keyPattern.IsMatch(value))
                keys.Add(value);
        }

        foreach (var path in SourceFiles(".xaml"))
        {
            var text = File.ReadAllText(path);

            foreach (System.Text.RegularExpressions.Match match in
                     System.Text.RegularExpressions.Regex.Matches(text, @"\{loc:Tr\s+(?:Key=)?([A-Za-z][\w.]*)\s*\}"))
            {
                Add(match.Groups[1].Value);
            }

            foreach (System.Text.RegularExpressions.Match match in
                     System.Text.RegularExpressions.Regex.Matches(text, "MessageKey=\"([^\"]+)\""))
            {
                Add(match.Groups[1].Value);
            }

            // Только значения в кавычках: неквотированные — это {x:Static …}, то есть члены перечислений.
            foreach (System.Text.RegularExpressions.Match match in
                     System.Text.RegularExpressions.Regex.Matches(text, "ConverterParameter=\"([^\"]+)\""))
            {
                Add(match.Groups[1].Value);
            }

            foreach (System.Text.RegularExpressions.Match match in
                     System.Text.RegularExpressions.Regex.Matches(text, @"ConverterParameter=(NullAs:[\w.]+)"))
            {
                Add(match.Groups[1].Value);
            }
        }

        foreach (var path in SourceFiles(".cs").Concat(CoreSourceFiles()))
        {
            var text = File.ReadAllText(path);

            // Прямые вызовы переводчика.
            foreach (System.Text.RegularExpressions.Match match in
                     System.Text.RegularExpressions.Regex.Matches(
                         text, @"Localizer\.(?:T|F|Plural)\(\s*""([^""]+)"""))
            {
                Add(match.Groups[1].Value);
            }

            // Проверки конфигурации идут через хелпер Problem("ключ", …): ключ — первый аргумент.
            foreach (System.Text.RegularExpressions.Match match in
                     System.Text.RegularExpressions.Regex.Matches(text, @"\bProblem\(\s*""([^""]+)"""))
            {
                Add(match.Groups[1].Value);
            }
        }

        return keys.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Вырезает <c>//</c>- и <c>/* */</c>-комментарии, не трогая содержимое литералов.
    /// </summary>
    /// <remarks>
    /// Разбор посимвольный: регулярка спутала бы <c>//</c> внутри строки (адреса вида
    /// <c>socks5://…</c>) с началом комментария и «съела» бы остаток строки.
    /// </remarks>
    private static string StripComments(string text)
    {
        var result = new StringBuilder(text.Length);
        var inString = false;
        var inChar = false;
        var inBlockComment = false;
        var inLineComment = false;
        var escaped = false;

        for (var index = 0; index < text.Length; ++index)
        {
            var current = text[index];
            var next = index + 1 < text.Length ? text[index + 1] : '\0';

            if (inLineComment)
            {
                if (current == '\n')
                {
                    inLineComment = false;
                    result.Append(current);
                }

                continue;
            }

            if (inBlockComment)
            {
                if (current == '*' && next == '/')
                {
                    inBlockComment = false;
                    ++index;
                }
                else if (current == '\n')
                {
                    result.Append(current);
                }

                continue;
            }

            if (inString || inChar)
            {
                if (current == '\n')
                {
                    // Незакрытый литерал не должен «съесть» остаток файла.
                    inString = false;
                    inChar = false;
                }

                result.Append(current);

                if (escaped)
                    escaped = false;
                else if (current == '\\')
                    escaped = true;
                else if (inString && current == '"')
                    inString = false;
                else if (inChar && current == '\'')
                    inChar = false;

                continue;
            }

            if (current == '/' && next == '/')
            {
                inLineComment = true;
                ++index;
                continue;
            }

            if (current == '/' && next == '*')
            {
                inBlockComment = true;
                ++index;
                continue;
            }

            if (current == '"')
            {
                inString = true;
                result.Append(current);
                continue;
            }

            if (current == '\'')
            {
                inChar = true;
                result.Append(current);
                continue;
            }

            result.Append(current);
        }

        return result.ToString();
    }

    /// <summary>Содержимое строковых литералов (обычных и <c>@"…"</c>) без кавычек.</summary>
    private static IEnumerable<string> StringLiterals(string text)
    {
        var index = 0;

        while (index < text.Length)
        {
            if (text[index] != '"')
            {
                ++index;
                continue;
            }

            var verbatim = index > 0 && text[index - 1] == '@';
            var builder = new StringBuilder();
            ++index;

            while (index < text.Length)
            {
                var current = text[index];

                if (verbatim)
                {
                    if (current == '"' && index + 1 < text.Length && text[index + 1] == '"')
                    {
                        builder.Append('"');
                        index += 2;
                        continue;
                    }

                    if (current == '"')
                    {
                        ++index;
                        break;
                    }
                }
                else
                {
                    if (current == '\\' && index + 1 < text.Length)
                    {
                        builder.Append(text[index + 1]);
                        index += 2;
                        continue;
                    }

                    if (current == '"')
                    {
                        ++index;
                        break;
                    }
                }

                builder.Append(current);
                ++index;
            }

            yield return builder.ToString();
        }
    }
}
