using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DoubleHop.Core.Localization;

namespace DoubleHop.Tests;

/// <summary>
/// Каталог языков, подстановка значений и множественное число.
/// </summary>
/// <remarks>
/// <see cref="Localizer"/> — статическое состояние на процесс, поэтому каждый тест начинает
/// с <see cref="Localizer.Reset"/> и своего временного каталога: иначе порядок тестов влиял бы
/// на результат. Языки в фикстурах латиницей, чтобы тест не зависел от кодировки исходников.
/// </remarks>
[Collection(LocalizationCollection.Name)]
public sealed class LocalizationTests : IDisposable
{
    private readonly string _directory;

    public LocalizationTests()
    {
        Localizer.Reset();
        _directory = Path.Combine(Path.GetTempPath(), "dh-loc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        // Возвращаем эталонный английский, а не пустое состояние: соседние тесты читают
        // переведённый текст и не должны зависеть от того, что этот класс закончил работу.
        Localizer.Reset();
        TestLanguage.EnsureEnglish();

        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // Временный каталог мог остаться заблокированным — на результат теста это не влияет.
        }
    }

    private string Write(string code, string json)
    {
        var path = Path.Combine(_directory, code + ".json");
        File.WriteAllText(path, json);
        return path;
    }

    /// <summary>Эталон: два пира и одна общая форма для остального.</summary>
    private const string EnglishJson = """
        {
          "schema": 1,
          "code": "en",
          "name": "English",
          "pluralRule": "one-other",
          "strings": {
            "Main.Menu.File": "File",
            "Main.Menu.File.Save": "Save",
            "Peers.one": "{count} peer",
            "Peers.other": "{count} peers",
            "Only.English": "english only",
            "Steps.Awg.Title": "Service {service}: {node}",
            "Literal": "braces {{like this}}"
          }
        }
        """;

    /// <summary>Русский: три формы, ключ <c>Main.Menu.File</c> намеренно отсутствует.</summary>
    private const string RussianJson = """
        {
          "schema": 1,
          "code": "ru",
          "name": "Russian",
          "pluralRule": "ru",
          "strings": {
            "Main.Menu.File.Save": "Sohranit",
            "Peers.one": "{count} pir",
            "Peers.few": "{count} pira",
            "Peers.many": "{count} pirov",
            "Steps.Awg.Title": "Servis {service}: {node}"
          }
        }
        """;

    private void WriteCatalog()
    {
        Write("en", EnglishJson);
        Write("ru", RussianJson);
    }

    [Fact]
    [Trait("Purpose", "Каталог читается целиком: en первым, метаданные и строки на месте")]
    public void LoadReadsEveryLanguage()
    {
        WriteCatalog();
        Localizer.Load(_directory, "en");

        Check.Equal(2, Localizer.Available.Count, "оба языка загружены");
        Check.Equal("en", Localizer.Available[0].Code, "эталон идёт первым");
        Check.Equal("ru", Localizer.Available[1].Code, "остальные — по коду");
        Check.Equal("English", Localizer.Available[0].Name, "самоназвание для меню");
        Check.Equal("ru", Localizer.Available[1].PluralRule, "правило числа из файла");
        Check.Equal(0, Localizer.Diagnostics.Count, "чистый каталог без замечаний");
    }

    [Fact]
    [Trait("Purpose", "Перевод: строка берётся из выбранного языка, пропуск падает в английский, потом в ключ")]
    public void TranslationFallsBackToEnglishThenKey()
    {
        WriteCatalog();
        Localizer.Load(_directory, "ru");

        Check.Equal("Sohranit", Localizer.T("Main.Menu.File.Save"), "строка выбранного языка");

        Check.Equal("File", Localizer.T("Main.Menu.File"),
            "ключа нет по-русски — берётся английский эталон");

        Check.Equal("Nope.Missing", Localizer.T("Nope.Missing"),
            "нет нигде — возвращается сам ключ, чтобы пропуск был виден");
    }

    [Fact]
    [Trait("Purpose", "Отсутствующий ключ попадает в диагностику: пропуски перевода находятся тестами, а не глазами")]
    public void MissingKeyIsRecorded()
    {
        WriteCatalog();
        Localizer.Load(_directory, "ru");

        _ = Localizer.T("Nope.Missing");

        Assert.Contains("Nope.Missing", Localizer.MissingKeys);
        Assert.DoesNotContain("Main.Menu.File.Save", Localizer.MissingKeys);
    }

    [Fact]
    [Trait("Purpose", "Именованные плейсхолдеры подставляются независимо от порядка аргументов и порядка слов")]
    public void NamedPlaceholdersFollowNamesNotPositions()
    {
        WriteCatalog();
        Localizer.Load(_directory, "en");

        Check.Equal("Service proxy: node-a",
            Localizer.F("Steps.Awg.Title", ("service", "proxy"), ("node", "node-a")),
            "порядок аргументов как в ключе");

        Check.Equal("Service proxy: node-a",
            Localizer.F("Steps.Awg.Title", ("node", "node-a"), ("service", "proxy")),
            "перестановка аргументов не меняет результат");
    }

    [Fact]
    [Trait("Purpose", "Литеральные скобки пишутся как {{ и }} и не считаются плейсхолдером")]
    public void DoubleBracesAreLiteral()
    {
        WriteCatalog();
        Localizer.Load(_directory, "en");

        Check.Equal("braces {like this}", Localizer.T("Literal"), "экранированные скобки становятся обычными");
    }

    [Fact]
    [Trait("Purpose", "В одной строке уживаются экранированные скобки и подстановка значения")]
    public void FormattingHandlesBracesAndPlaceholdersTogether()
    {
        Write("en", """
            {
              "schema": 1, "code": "en", "name": "English",
              "strings": { "Mix": "{{x}} = {value} {{y}}" }
            }
            """);
        Localizer.Load(_directory, "en");

        Check.Equal("{x} = 5 {y}", Localizer.F("Mix", ("value", 5)),
            "скобки снимаются, значение подставлено");
    }

    [Fact]
    [Trait("Purpose", "Неизвестный плейсхолдер остаётся в тексте и попадает в диагностику")]
    public void UnknownPlaceholderIsKeptAndRecorded()
    {
        WriteCatalog();
        Localizer.Load(_directory, "en");

        Check.Equal("Service proxy: {node}", Localizer.F("Steps.Awg.Title", ("service", "proxy")),
            "неизвестный плейсхолдер не портит строку");
        Assert.Contains(Localizer.MissingPlaceholderNames, name => name.Contains("node", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Purpose", "Русское правило: 1 → one, 2–4 → few, 5+ и 11–14 → many, 21 снова one")]
    [InlineData(1, "1 pir")]
    [InlineData(2, "2 pira")]
    [InlineData(4, "4 pira")]
    [InlineData(5, "5 pirov")]
    [InlineData(11, "11 pirov")]
    [InlineData(12, "12 pirov")]
    [InlineData(21, "21 pir")]
    [InlineData(22, "22 pira")]
    [InlineData(25, "25 pirov")]
    public void RussianPluralForms(int count, string expected)
    {
        WriteCatalog();
        Localizer.Load(_directory, "ru");

        Check.Equal(expected, Localizer.Plural("Peers", count), $"форма для {count}");
    }

    [Theory]
    [Trait("Purpose", "Английское правило: одна форма для 1, общая для остального")]
    [InlineData(1, "1 peer")]
    [InlineData(0, "0 peers")]
    [InlineData(2, "2 peers")]
    [InlineData(21, "21 peers")]
    public void EnglishPluralForms(int count, string expected)
    {
        WriteCatalog();
        Localizer.Load(_directory, "en");

        Check.Equal(expected, Localizer.Plural("Peers", count), $"форма для {count}");
    }

    [Fact]
    [Trait("Purpose", "Форма, которой нет в языке, падает на other, затем на сам ключ")]
    public void MissingPluralFormFallsBack()
    {
        Write("en", """
            {
              "schema": 1, "code": "en", "name": "English", "pluralRule": "one-other",
              "strings": { "Peers.other": "{count} peers", "Solo": "solo" }
            }
            """);
        Localizer.Load(_directory, "en");

        Check.Equal("1 peers", Localizer.Plural("Peers", 1), "нет формы one — берётся other");

        Check.Equal("solo", Localizer.Plural("Solo", 5), "форм нет вовсе — берётся сам ключ");

        Check.Equal("Nope", Localizer.Plural("Nope", 5), "ключа нет нигде — возвращается его имя");
    }

    [Fact]
    [Trait("Purpose", "Переключение языка возвращает признак успеха и поднимает событие один раз")]
    public void SetLanguageSwitchesAndNotifiesOnce()
    {
        WriteCatalog();
        Localizer.Load(_directory, "en");

        var notifications = 0;
        EventHandler handler = (_, _) => ++notifications;
        Localizer.LanguageChanged += handler;

        try
        {
            Assert.True(Localizer.SetLanguage("ru"), "известный язык применяется");
            Check.Equal("ru", Localizer.Current.Code, "текущий язык сменился");
            Check.Equal(1, notifications, "событие поднято один раз");

            Assert.True(Localizer.SetLanguage("ru"), "повторный выбор того же языка — успех");
            Check.Equal(1, notifications, "второго события нет: язык не изменился");

            Assert.False(Localizer.SetLanguage("zz"), "неизвестный код отвергается");
            Check.Equal("ru", Localizer.Current.Code, "язык остался прежним");
        }
        finally
        {
            Localizer.LanguageChanged -= handler;
        }
    }

    [Fact]
    [Trait("Purpose", "Сохранённый выбор главнее языка системы, а неизвестный сохранённый код не ломает запуск")]
    public void SavedChoiceWinsAndUnknownChoiceFallsBack()
    {
        WriteCatalog();

        Localizer.Load(_directory, "ru");
        Check.Equal("ru", Localizer.Current.Code, "сохранённый выбор применён");

        Localizer.Reset();
        Localizer.Load(_directory, "zz");

        // Неизвестный код — не повод падать: выбирается язык системы, если он есть в каталоге,
        // иначе эталон. Язык системы в тесте не контролируется, поэтому проверяем, что выбран
        // именно загруженный язык, а сам неизвестный код попал в диагностику.
        Assert.Contains(Localizer.Diagnostics, line => line.Contains("zz", StringComparison.Ordinal));
        Assert.NotEqual("zz", Localizer.Current.Code);
        Assert.Contains(Localizer.Available, language => language.Code == Localizer.Current.Code);
    }

    [Fact]
    [Trait("Purpose", "Когда выбирать не из чего, кроме эталона, старт всё равно даёт английский")]
    public void UnknownChoiceFallsBackToEnglishWhenItIsTheOnlyLanguage()
    {
        Write("en", EnglishJson);

        Localizer.Load(_directory, "zz");

        Check.Equal("en", Localizer.Current.Code, "единственный язык каталога — эталон");
        Assert.Contains(Localizer.Diagnostics, line => line.Contains("zz", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Purpose", "Язык системы подхватывается по коду: ru-RU находит ru")]
    public void CultureMatchesLanguageByPrefix()
    {
        WriteCatalog();
        Localizer.Load(_directory, "en");

        Check.Equal("ru", Localizer.MatchCulture(new System.Globalization.CultureInfo("ru-RU")),
            "регион отбрасывается, язык находится");

        Check.Equal("en", Localizer.MatchCulture(new System.Globalization.CultureInfo("en-US")),
            "английский регион тоже находится");

        Assert.Null(Localizer.MatchCulture(new System.Globalization.CultureInfo("ja-JP")));
    }

    [Fact]
    [Trait("Purpose", "Битый JSON не роняет приложение: файл пропускается, причина в диагностике")]
    public void BrokenJsonIsSkippedNotThrown()
    {
        Write("en", EnglishJson);
        Write("ru", "{ this is not json");

        Localizer.Load(_directory, "en");

        Check.Equal(1, Localizer.Available.Count, "битый файл не загружен");
        Check.Equal("en", Localizer.Current.Code, "приложение работает на эталоне");
        Assert.Contains(Localizer.Diagnostics, line => line.StartsWith("ru:", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Purpose", "Без папки языков строки показываются ключами, а не пустотой")]
    public void MissingDirectoryFallsBackToKeys()
    {
        Localizer.Load(Path.Combine(_directory, "nope"), "en");

        Check.Equal(0, Localizer.Available.Count, "языков нет");
        Check.Equal("Main.Menu.File", Localizer.T("Main.Menu.File"), "ключ возвращается как есть");
        Assert.NotEmpty(Localizer.Diagnostics);
    }

    [Fact]
    [Trait("Purpose", "Вложенные строки разворачиваются в плоские ключи через точку")]
    public void NestedStringsFlattenToDottedKeys()
    {
        Write("en", """
            {
              "schema": 1, "code": "en", "name": "English",
              "strings": { "Main": { "Menu": { "File": "File" } } }
            }
            """);
        Localizer.Load(_directory, "en");

        Check.Equal("File", Localizer.T("Main.Menu.File"), "дерево стало плоским ключом");
    }

    [Fact]
    [Trait("Purpose", "Незнакомое правило числа не ломает файл: работает правило по умолчанию и пишется замечание")]
    public void UnknownPluralRuleFallsBackToDefault()
    {
        Write("en", """
            {
              "schema": 1, "code": "en", "name": "English", "pluralRule": "klingon",
              "strings": { "Peers.one": "{count} peer", "Peers.other": "{count} peers" }
            }
            """);
        Localizer.Load(_directory, "en");

        Check.Equal(PluralRules.OneOther, Localizer.Available[0].PluralRule, "правило заменено на стандартное");
        Check.Equal("1 peer", Localizer.Plural("Peers", 1), "формы выбираются по стандартному правилу");
        Assert.Contains(Localizer.Diagnostics, line => line.Contains("klingon", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Purpose", "Код в поле и имя файла расходятся — побеждает имя файла, чтобы меню не врало")]
    public void FileNameWinsOverDeclaredCode()
    {
        Write("de", """
            {
              "schema": 1, "code": "xx", "name": "Deutsch",
              "strings": { "A": "a" }
            }
            """);
        Localizer.Load(_directory, "de");

        Check.Equal("de", Localizer.Available[0].Code, "язык зарегистрирован по имени файла");
        Assert.Contains(Localizer.Diagnostics, line => line.Contains("xx", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Purpose", "Кириллица в файле языка доходит до строки без искажений (UTF-8 и \\u-экранирование)")]
    public void CyrillicSurvivesParsing()
    {
        Write("ru", """
            {
              "schema": 1, "code": "ru", "name": "\u0420\u0443\u0441\u0441\u043a\u0438\u0439",
              "pluralRule": "ru",
              "strings": { "Peers.one": "{count} \u043f\u0438\u0440" }
            }
            """);
        Localizer.Load(_directory, "ru");

        Check.Equal("\u0420\u0443\u0441\u0441\u043a\u0438\u0439", Localizer.Available[0].Name, "самоназвание");
        Check.Equal("1 \u043f\u0438\u0440", Localizer.Plural("Peers", 1), "текст строки");
    }

    [Fact]
    [Trait("Purpose", "Флаг, который не data-URI, отбрасывается: остаётся буквенная заглушка, а не исключение")]
    public void NonDataUriFlagIsDropped()
    {
        Write("en", """
            {
              "schema": 1, "code": "en", "name": "English", "flag": "flag.png",
              "strings": { "A": "a" }
            }
            """);
        Localizer.Load(_directory, "en");

        Assert.Null(Localizer.Available[0].FlagDataUri);
        Assert.Contains(Localizer.Diagnostics, line => line.Contains("flag", StringComparison.OrdinalIgnoreCase));
    }
}
