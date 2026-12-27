using System;
using System.Collections.Generic;
using System.IO;
using DoubleHop.Core.Localization;

namespace DoubleHop.Tests;

/// <summary>
/// Загрузка языков из текстов, а не из каталога: так их читает .NET MAUI из пакета приложения.
/// </summary>
/// <remarks>
/// На мобильных платформах папки <c>Languages</c> на диске нет — файлы лежат внутри пакета
/// и доступны только потоком. Проверяется, что этот путь даёт ровно то же поведение,
/// что и обычная загрузка: те же правила отката и тот же выбор языка.
/// </remarks>
public sealed class LocalizerFromTextTests : IDisposable
{
    private const string EnglishJson = """
        {
          "schema": 1, "code": "en", "name": "English", "pluralRule": "one-other",
          "strings": { "Main.Menu.File": "File", "Only.English": "english only" }
        }
        """;

    private const string RussianJson = """
        {
          "schema": 1, "code": "ru", "name": "Russian", "pluralRule": "ru",
          "strings": { "Main.Menu.File": "Файл" }
        }
        """;

    public void Dispose()
    {
        // Возвращаем эталонный английский, а не пустое состояние: соседние тесты читают
        // переведённый текст и не должны зависеть от того, что этот класс закончил работу.
        Localizer.Reset();
        TestLanguage.EnsureEnglish();
    }

    public LocalizerFromTextTests() => Localizer.Reset();

    private static List<(string Code, string Json)> Pack(string? without = null)
    {
        var pack = new List<(string, string)>
        {
            ("en", EnglishJson),
            ("ru", RussianJson),
        };

        pack.RemoveAll(item => item.Item1 == without);
        return pack;
    }

    [Fact]
    [Trait("Purpose", "Языки из текстов загружаются так же, как из каталога: en первым, выбор по коду")]
    public void LoadsLanguagesFromTexts()
    {
        Localizer.LoadFrom(Pack(), preferredCode: "ru");

        Check.Equal(2, Localizer.Available.Count, "оба языка загружены");
        Check.Equal("en", Localizer.Available[0].Code, "эталон первым");
        Check.Equal("ru", Localizer.Current.Code, "выбран русский");
        Check.Equal("Файл", Localizer.T("Main.Menu.File"), "перевод выбранного языка");
        Check.Equal("english only", Localizer.T("Only.English"), "пропуск падает в эталон");
    }

    [Fact]
    [Trait("Purpose", "Переключение языка после загрузки из текстов работает как обычно")]
    public void SwitchingWorksAfterTextLoad()
    {
        Localizer.LoadFrom(Pack(), preferredCode: "en");
        Check.Equal("File", Localizer.T("Main.Menu.File"), "сначала английский");

        Assert.True(Localizer.SetLanguage("ru"), "русский найден");
        Check.Equal("Файл", Localizer.T("Main.Menu.File"), "перевод сменился");
    }

    [Fact]
    [Trait("Purpose", "Битый файл в наборе пропускается, остальные грузятся, причина в диагностике")]
    public void BrokenContentIsSkipped()
    {
        var pack = Pack();
        pack.Add(("de", "{ это не json"));

        Localizer.LoadFrom(pack, preferredCode: "en");

        Check.Equal(2, Localizer.Available.Count, "битый язык не загружен");
        Assert.Contains(Localizer.Diagnostics, line => line.StartsWith("de:", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Purpose", "Пустой набор не роняет старт: строки показываются ключами, причина в диагностике")]
    public void EmptySetFallsBackToKeys()
    {
        Localizer.LoadFrom([], preferredCode: "en");

        Check.Equal(0, Localizer.Available.Count, "языков нет");
        Check.Equal("Main.Menu.File", Localizer.T("Main.Menu.File"), "ключ возвращается как есть");
        Assert.NotEmpty(Localizer.Diagnostics);
    }

    [Fact]
    [Trait("Purpose", "Запись без кода языка пропускается с замечанием")]
    public void EntryWithoutCodeIsSkipped()
    {
        Localizer.LoadFrom([(string.Empty, EnglishJson)], preferredCode: "en");

        Check.Equal(0, Localizer.Available.Count, "язык без кода не загружен");
        Assert.Contains(Localizer.Diagnostics, line => line.Contains("without a code", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Purpose", "Пустое содержимое файла пропускается с замечанием")]
    public void EmptyContentIsSkipped()
    {
        Localizer.LoadFrom([("en", "   ")], preferredCode: "en");

        Check.Equal(0, Localizer.Available.Count, "пустой файл не загружен");
        Assert.Contains(Localizer.Diagnostics, line => line.Contains("empty content", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Purpose", "Без английского в наборе эталоном становится первый загруженный язык")]
    public void WithoutEnglishFirstLanguageBecomesReference()
    {
        Localizer.LoadFrom(Pack(without: "en"), preferredCode: "ru");

        Check.Equal("ru", Localizer.Current.Code, "загруженный язык выбран");
        Check.Equal("Файл", Localizer.T("Main.Menu.File"), "строки читаются из него");
    }

    [Fact]
    [Trait("Purpose", "Настоящая поставка разбирается и этим путём: файлы из репозитория читаются как тексты")]
    public void ShippedFilesLoadAsTexts()
    {
        var directory = Path.Combine(RepositoryLayout.Root, "DoubleHop.App", Localizer.DirectoryName);
        var pack = new List<(string Code, string Json)>();

        foreach (var file in Directory.GetFiles(directory, "*.json"))
            pack.Add((Path.GetFileNameWithoutExtension(file), File.ReadAllText(file)));

        Localizer.LoadFrom(pack, preferredCode: "ru");

        Assert.Equal(2, Localizer.Available.Count);
        Assert.Empty(Localizer.Diagnostics);
        Check.Equal("Файл", Localizer.T("Main.Menu.File"), "русский перевод на месте");
        Check.Equal("Сохранить", Localizer.T("Main.Menu.File.Save"), "строка выбранного языка");

        Assert.True(Localizer.SetLanguage("en"), "английский тоже загрузился");
        Check.Equal("Save", Localizer.T("Main.Menu.File.Save"), "английский эталон на месте");
    }
}
