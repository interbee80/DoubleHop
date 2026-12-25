using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DoubleHop.Core.Localization;

namespace DoubleHop.Tests;

/// <summary>
/// Файлы языков в поставке: <c>DoubleHop.App/Languages</c>.
/// </summary>
/// <remarks>
/// <para>
/// Тест читает разметку с диска через <see cref="RepositoryLayout"/>, а не через сборку
/// приложения: проект тестов ссылается только на <c>DoubleHop.Core</c>, типов окна он не видит.
/// </para>
/// <para>
/// <see cref="LanguageFileParser"/> не держит состояния, поэтому эти проверки не мешают
/// <see cref="LocalizationTests"/>, которые правят статический <see cref="Localizer"/>.
/// </para>
/// </remarks>
public sealed class LanguageFilesTests
{
    /// <summary>Каталог с файлами языков в репозитории.</summary>
    private static string LanguagesDirectory =>
        Path.Combine(RepositoryLayout.Root, "DoubleHop.App", Localizer.DirectoryName);

    private static readonly Regex Placeholder = new(@"\{([A-Za-z][A-Za-z0-9_]*)\}", RegexOptions.Compiled);

    /// <summary>Суффиксы форм множественного числа: они зависят от языка и паритета не требуют.</summary>
    private static readonly string[] PluralSuffixes = [".one", ".few", ".many", ".other"];

    private static bool IsPluralForm(string key) =>
        PluralSuffixes.Any(suffix => key.EndsWith(suffix, StringComparison.Ordinal));

    /// <summary>Ключ без суффикса формы: <c>Peers.few</c> → <c>Peers</c>.</summary>
    private static string BaseOf(string key) =>
        IsPluralForm(key) ? key[..key.LastIndexOf('.')] : key;

    private static LanguageInfo Load(string code)
    {
        var path = Path.Combine(LanguagesDirectory, code + ".json");
        Assert.True(File.Exists(path), $"нет файла языка: {path}");

        var diagnostics = new List<string>();
        var language = LanguageFileParser.Parse(File.ReadAllText(path), code, diagnostics);

        Assert.True(language is not null,
            $"{code}.json не разобрался: {string.Join(" | ", diagnostics)}");

        return language!;
    }

    /// <summary>Плейсхолдеры строки; литеральные <c>{{ }}</c> в расчёт не идут.</summary>
    private static HashSet<string> PlaceholdersOf(string template)
    {
        var literalFree = template.Replace("{{", "", StringComparison.Ordinal)
                                  .Replace("}}", "", StringComparison.Ordinal);

        return Placeholder.Matches(literalFree)
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);
    }

    [Fact]
    [Trait("Purpose", "В поставке лежат ровно эталон en.json и русский ru.json")]
    public void ShippedLanguagesExist()
    {
        Assert.True(Directory.Exists(LanguagesDirectory), $"нет папки языков: {LanguagesDirectory}");

        var codes = Directory.GetFiles(LanguagesDirectory, "*.json")
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .ToArray();

        Assert.Contains("en", codes);
        Assert.Contains("ru", codes);
    }

    [Fact]
    [Trait("Purpose", "Файлы языков объявлены как Content с копированием в вывод и publish: иначе релиз уедет без переводов")]
    public void ProjectCopiesLanguageFilesToOutputAndPublish()
    {
        var project = Path.Combine(RepositoryLayout.Root, "DoubleHop.App", "DoubleHop.App.csproj");
        var text = File.ReadAllText(project);

        // Именно Content, а не Resource: Resource вшивается в сборку и снаружи не читается,
        // а язык должен добавляться файлом в папку рядом с exe, без пересборки.
        var item = Regex.Match(text, @"<Content[^>]*Include=""Languages[^""]*""[^>]*>", RegexOptions.Singleline);

        Assert.True(item.Success,
            "в DoubleHop.App.csproj нет Content-элемента для папки Languages — языки не попадут ни в сборку, ни в релиз");

        var attributes = item.Value;

        Assert.True(attributes.Contains("*.json", StringComparison.Ordinal),
            "Content для Languages должен охватывать *.json: " + attributes);

        Assert.True(attributes.Contains("CopyToOutputDirectory", StringComparison.Ordinal),
            "Content для Languages должен копироваться в выходной каталог: " + attributes);

        Assert.True(attributes.Contains("CopyToPublishDirectory", StringComparison.Ordinal),
            "Content для Languages должен копироваться в publish — иначе релизный архив будет без переводов: " + attributes);
    }

    [Theory]
    [Trait("Purpose", "Метаданные языка заполнены: код совпадает с файлом, есть самоназвание и правило числа")]
    [InlineData("en", "English", PluralRules.OneOther)]
    [InlineData("ru", "Русский", PluralRules.Slavic)]
    public void MetadataIsComplete(string code, string expectedName, string expectedRule)
    {
        var language = Load(code);

        Check.Equal(code, language.Code, "код языка");
        Check.Equal(expectedName, language.Name, "самоназвание для меню");
        Check.Equal(expectedRule, language.PluralRule, "правило множественного числа");
    }

    [Theory]
    [Trait("Purpose", "Флаг — PNG 32×32 в data-URI: 32 храним, 16 показываем, поэтому HiDPI не мылит")]
    [InlineData("en")]
    [InlineData("ru")]
    public void FlagIsA32x32Png(string code)
    {
        var language = Load(code);

        Assert.True(language.HasFlag, $"{code}: флаг должен быть data-URI картинки");

        var payload = language.FlagDataUri!.Substring(language.FlagDataUri.IndexOf(',') + 1);
        var bytes = Convert.FromBase64String(payload);

        // Сигнатура PNG: 89 50 4E 47.
        Assert.True(bytes.Length > 24, $"{code}: слишком короткий файл флага");
        Check.Equal((byte)0x89, bytes[0], "начало сигнатуры PNG");

        // IHDR идёт первым блоком: ширина и высота — big-endian по смещениям 16..23.
        var width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
        var height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];

        Check.Equal(32, width, $"{code}: ширина флага");
        Check.Equal(32, height, $"{code}: высота флага");
    }

    [Fact]
    [Trait("Purpose", "Русский файл — полный: у каждого английского ключа есть русский (иначе строка не переводится)")]
    public void RussianCoversEveryEnglishKey()
    {
        var english = Load("en");
        var russian = Load("ru");

        var missing = english.Strings.Keys
            .Where(key => !IsPluralForm(key) && !russian.TryGet(key, out _))
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToArray();

        Assert.True(missing.Length == 0,
            "в ru.json не хватает ключей из en.json: " + string.Join(", ", missing));
    }

    [Fact]
    [Trait("Purpose", "Лишние ключи в переводе допустимы только как формы числа: опечатка в ключе не должна прятаться")]
    public void RussianExtrasAreOnlyPluralForms()
    {
        var english = Load("en");
        var russian = Load("ru");

        var orphans = russian.Strings.Keys
            .Where(key => !english.TryGet(key, out _) && !IsPluralForm(key))
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToArray();

        Assert.True(orphans.Length == 0,
            "в ru.json есть ключи, которых нет в en.json: " + string.Join(", ", orphans));
    }

    [Fact]
    [Trait("Purpose", "Русское правило числа обеспечено формами: иначе получилось бы «1 пиров»")]
    public void RussianPluralFormsAreComplete()
    {
        var english = Load("en");
        var russian = Load("ru");

        var bases = english.Strings.Keys
            .Where(IsPluralForm)
            .Select(BaseOf)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToArray();

        var problems = new List<string>();

        foreach (var baseKey in bases)
        {
            foreach (var form in new[] { "one", "few", "many", "other" })
            {
                if (!russian.TryGet($"{baseKey}.{form}", out _))
                    problems.Add($"{baseKey}.{form}");
            }
        }

        Assert.True(problems.Count == 0,
            "в ru.json нет форм числа: " + string.Join(", ", problems));
    }

    [Fact]
    [Trait("Purpose", "Плейсхолдеры перевода совпадают с эталоном: {имена} не теряются и не переименовываются")]
    public void PlaceholdersMatchEnglish()
    {
        var english = Load("en");
        var russian = Load("ru");

        var problems = new List<string>();

        foreach (var (key, value) in russian.Strings)
        {
            if (!english.TryGet(key, out var reference))
                continue;

            var expected = PlaceholdersOf(reference);
            var actual = PlaceholdersOf(value);

            if (!expected.SetEquals(actual))
            {
                problems.Add(
                    $"{key}: ожидались {{{string.Join(", ", expected.OrderBy(n => n, StringComparer.Ordinal))}}}, " +
                    $"в переводе {{{string.Join(", ", actual.OrderBy(n => n, StringComparer.Ordinal))}}}");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    [Trait("Purpose", "В английском эталоне нет кириллицы: иначе «эталонный» язык остаётся наполовину русским")]
    public void EnglishReferenceHasNoCyrillic()
    {
        var english = Load("en");

        var russianText = english.Strings
            .Where(pair => pair.Value.Any(ch => ch is >= '\u0400' and <= '\u04FF'))
            .Select(pair => pair.Key)
            .ToArray();

        Assert.True(russianText.Length == 0,
            "в en.json остались русские строки: " + string.Join(", ", russianText));
    }

    [Fact]
    [Trait("Purpose", "Эталон покрывает строки, которые уже использует оболочка приложения")]
    public void EnglishHasKeysUsedByTheShell()
    {
        var english = Load("en");

        Assert.True(english.TryGet("Language.Tooltip", out _), "подсказка кнопки языка");
        Assert.True(english.TryGet("Language.None", out _), "сообщение «файлы языков не найдены»");
    }

    [Fact]
    [Trait("Purpose", "Строки в эталоне плоские: дерево допускается загрузчиком, но поставка держится плоской")]
    public void EnglishStringsAreFlat()
    {
        var path = Path.Combine(LanguagesDirectory, "en.json");
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));

        var nested = document.RootElement.GetProperty("strings")
            .EnumerateObject()
            .Where(property => property.Value.ValueKind == System.Text.Json.JsonValueKind.Object)
            .Select(property => property.Name)
            .ToArray();

        Assert.True(nested.Length == 0,
            "в en.json есть вложенные секции, эталон должен быть плоским: " + string.Join(", ", nested));
    }
}
