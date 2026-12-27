using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DoubleHop.Core.Localization;

/// <summary>
/// Каталог языков и текущий перевод: единственная точка получения текста для всего приложения.
/// </summary>
/// <remarks>
/// <para>
/// Источник правды — <c>Languages/en.json</c>: в нём есть все ключи, остальные языки могут
/// отставать. Перевод ищется по цепочке «выбранный язык → английский → сам ключ», поэтому
/// недопереведённый файл не ломает интерфейс: пропущенная строка показывается по-английски,
/// а совсем отсутствующая — своим ключом, что сразу заметно при разработке.
/// </para>
/// <para>
/// Снимок языка (<see cref="LanguageInfo"/>) неизменяемый, а поле <c>_current</c> —
/// <c>volatile</c>: переключение языка — одна атомарная подмена ссылки. Пайп крутится
/// в пуле потоков, и он не должен увидеть полуобновлённое состояние, пока UI уже
/// перерисовался. Событие <see cref="LanguageChanged"/> поднимается один раз на смену;
/// маршалить его в UI-диспетчер — забота слоя представления, Core про WPF не знает.
/// </para>
/// <para>
/// Ни один метод не бросает исключений из-за отсутствующего ключа или битого файла:
/// локализация не имеет права уронить разворачивание (требование F8).
/// </para>
/// </remarks>
public static class Localizer
{
    /// <summary>Код языка-эталона: он обязан быть в поставке и он же — последний резерв.</summary>
    public const string DefaultCode = "en";

    /// <summary>Имя папки с файлами языков рядом с исполняемым файлом.</summary>
    public const string DirectoryName = "Languages";

    /// <summary>Сколько отсутствующих ключей запоминаем: диагностика не должна расти бесконечно.</summary>
    private const int MissingKeysLimit = 512;

    /// <summary>Текущий язык. Подменяется одной ссылкой, поэтому <c>volatile</c>.</summary>
    private static volatile LanguageInfo _current = LanguageInfo.Empty;

    /// <summary>Язык-эталон для запасного поиска (<c>en</c>, иначе первый загруженный).</summary>
    private static volatile LanguageInfo _fallback = LanguageInfo.Empty;

    /// <summary>Загруженные языки: <c>en</c> первым, дальше по коду.</summary>
    private static volatile LanguageInfo[] _available = [];

    private static volatile string[] _diagnostics = [];

    private static volatile bool _loaded;

    /// <summary>Ключи, которых нет ни в одном загруженном языке: то, что забыли добавить.</summary>
    private static readonly ConcurrentDictionary<string, byte> Missing = new(StringComparer.Ordinal);

    /// <summary>Плейсхолдеры, которых не было среди аргументов вызова.</summary>
    private static readonly ConcurrentDictionary<string, byte> MissingPlaceholders = new(StringComparer.Ordinal);

    /// <summary>Выбранный язык (при пустом каталоге — заглушка, отдающая ключи).</summary>
    public static LanguageInfo Current => _current;

    /// <summary>Все загруженные языки: <c>en</c> первым, дальше по коду.</summary>
    public static IReadOnlyList<LanguageInfo> Available => _available;

    /// <summary>Замечания последней загрузки каталога: битые файлы, расхождения, пропуски.</summary>
    public static IReadOnlyList<string> Diagnostics => _diagnostics;

    /// <summary>Каталог загруженных языков уже был прочитан.</summary>
    public static bool IsLoaded => _loaded;

    /// <summary>Ключи, которые запрашивались, но не нашлись ни в выбранном языке, ни в эталоне.</summary>
    public static IReadOnlyCollection<string> MissingKeys => new List<string>(Missing.Keys);

    /// <summary>Плейсхолдеры вида <c>{name}</c>, для которых вызов не передал значение.</summary>
    public static IReadOnlyCollection<string> MissingPlaceholderNames => new List<string>(MissingPlaceholders.Keys);

    /// <summary>Смена языка: поднимается один раз на переключение, в потоке вызывающего.</summary>
    public static event EventHandler? LanguageChanged;

    /// <summary>Каталог по умолчанию: <c>Languages</c> рядом с исполняемым файлом.</summary>
    public static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, DirectoryName);

    /// <summary>
    /// Читает каталог языков и выбирает текущий.
    /// </summary>
    /// <param name="directory">
    /// Каталог с <c>*.json</c>; <c>null</c> — <see cref="DefaultDirectory"/>. Явный путь нужен тестам.
    /// </param>
    /// <param name="preferredCode">
    /// Сохранённый выбор пользователя. <c>null</c> — выбора ещё не было: тогда берётся язык
    /// системы, если он есть в каталоге, иначе <see cref="DefaultCode"/>.
    /// </param>
    /// <remarks>
    /// Файлы перечитываются при каждом вызове: их мало, а предсказуемость важнее кэша —
    /// подменённый на диске перевод подхватывается после перезапуска без пересборки.
    /// </remarks>
    public static void Load(string? directory = null, string? preferredCode = null)
    {
        var root = string.IsNullOrWhiteSpace(directory) ? DefaultDirectory : directory;
        var diagnostics = new List<string>();
        var loaded = new List<LanguageInfo>();

        if (!Directory.Exists(root))
        {
            diagnostics.Add($"language directory not found: \"{root}\" — every string will show its key");
        }
        else
        {
            LoadFiles(root, loaded, diagnostics);
        }

        Publish(loaded, diagnostics, preferredCode);
    }

    /// <summary>
    /// Загружает языки из готовых текстов JSON — для платформ, где файлы лежат в пакете приложения.
    /// </summary>
    /// <param name="files">Пары «код языка — содержимое файла»; код равен имени файла без <c>.json</c>.</param>
    /// <param name="preferredCode">Сохранённый выбор пользователя; <c>null</c> — как в <see cref="Load"/>.</param>
    /// <remarks>
    /// <para>
    /// В .NET MAUI файлы языков — это <c>MauiAsset</c> внутри пакета приложения: каталога на диске
    /// у них нет, читать их можно только потоком через <c>FileSystem.OpenAppPackageFileAsync</c>.
    /// Поэтому платформе нужен вход, принимающий уже прочитанный текст, а не путь.
    /// </para>
    /// <para>
    /// Разбор и выбор языка те же, что и при загрузке из каталога: правило отката
    /// «выбранный → английский → ключ» и язык системы на первом запуске работают одинаково.
    /// </para>
    /// </remarks>
    public static void LoadFrom(IEnumerable<(string Code, string Json)> files, string? preferredCode = null)
    {
        ArgumentNullException.ThrowIfNull(files);

        var diagnostics = new List<string>();
        var loaded = new List<LanguageInfo>();

        foreach (var (code, json) in files)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                diagnostics.Add("a language was provided without a code and was skipped");
                continue;
            }

            if (string.IsNullOrWhiteSpace(json))
            {
                diagnostics.Add($"{code}: empty content, skipped");
                continue;
            }

            if (LanguageFileParser.Parse(json, code.Trim(), diagnostics) is { } language)
                loaded.Add(language);
        }

        if (loaded.Count == 0)
            diagnostics.Add("no usable language content provided — every string will show its key");

        Publish(loaded, diagnostics, preferredCode);
    }

    /// <summary>
    /// Публикует разобранный набор языков: сортировка, эталон, выбор текущего и событие смены.
    /// </summary>
    /// <remarks>
    /// Общая часть загрузки из каталога и из текстов: правила выбора языка должны быть одни,
    /// иначе две точки входа разойдутся в поведении.
    /// </remarks>
    private static void Publish(List<LanguageInfo> loaded, List<string> diagnostics, string? preferredCode)
    {
        loaded.Sort(CompareLanguages);

        _available = loaded.ToArray();
        _fallback = PickFallback(loaded);

        var previous = _loaded ? _current : null;
        _current = Choose(loaded, preferredCode, diagnostics);
        _loaded = true;
        _diagnostics = diagnostics.ToArray();

        if (previous is not null && !string.Equals(previous.Code, _current.Code, StringComparison.OrdinalIgnoreCase))
            LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Переключает язык по коду; <c>false</c> — такого языка нет в каталоге.</summary>
    public static bool SetLanguage(string code)
    {
        foreach (var language in _available)
        {
            if (!string.Equals(language.Code, code, StringComparison.OrdinalIgnoreCase))
                continue;

            if (ReferenceEquals(language, _current))
                return true;

            _current = language;
            LanguageChanged?.Invoke(null, EventArgs.Empty);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Перевод по ключу с откатом на эталон. Неизвестный ключ возвращается как есть —
    /// так пропуск виден сразу, и приложение не падает.
    /// </summary>
    /// <remarks>
    /// Подстановка значений — забота <see cref="F"/>; здесь только снимается экранирование
    /// скобок, чтобы одиночная подпись с фигурными скобками не показывала их удвоенными.
    /// </remarks>
    public static string T(string key)
    {
        if (string.IsNullOrEmpty(key))
            return string.Empty;

        if (TryTemplate(key, out var template))
            return Unescape(template);

        RecordMissing(key);
        return key;
    }

    /// <summary>
    /// Перевод с именованными плейсхолдерами: <c>F("Steps.Awg.Title", ("service", name), ("node", host))</c>.
    /// </summary>
    /// <remarks>
    /// Плейсхолдеры именно именованные, а не позиционные: порядок слов в переводе не должен
    /// зависеть от порядка аргументов. Неизвестный плейсхолдер остаётся в тексте как <c>{name}</c>
    /// и попадает в <see cref="MissingPlaceholderNames"/>; литеральные скобки — <c>{{</c> и <c>}}</c>.
    /// </remarks>
    public static string F(string key, params (string Name, object? Value)[] args)
    {
        if (string.IsNullOrEmpty(key))
            return string.Empty;

        if (!TryTemplate(key, out var template))
        {
            RecordMissing(key);
            return key;
        }

        return Format(template, key, args ?? []);
    }

    /// <summary>
    /// Перевод по ключу, а если ключа нет — исходный текст как есть.
    /// </summary>
    /// <remarks>
    /// Нужен там, где текст приходит из атрибута модели (<c>[DisplayName]</c>, <c>[Description]</c>,
    /// <c>[EnumMember]</c>): пока атрибут хранит текст, он возвращается без изменений, а после
    /// замены на ключ тот же вызов начинает переводить. Технические подписи вроде <c>VPS</c>
    /// или <c>MTU</c> остаются нетронутыми просто потому, что для них нет ключа.
    /// </remarks>
    public static string TOr(string? key, string? fallback)
    {
        if (!string.IsNullOrEmpty(key) && TryTemplate(key, out var template))
            return Unescape(template);

        return !string.IsNullOrEmpty(fallback) ? fallback : key ?? string.Empty;
    }

    /// <summary>
    /// Перевод с выбором формы множественного числа по правилу языка.
    /// </summary>
    /// <remarks>
    /// Берётся под-ключ <c>key.one|few|many|other</c> по <see cref="Current"/>; если такой формы
    /// нет — <c>key.other</c>, затем сам <c>key</c>. Значение <c>count</c> доступно
    /// в тексте как <c>{count}</c> без отдельной передачи.
    /// </remarks>
    public static string Plural(string key, int count, params (string Name, object? Value)[] args)
    {
        if (string.IsNullOrEmpty(key))
            return string.Empty;

        var category = PluralRules.Category(_current.PluralRule, count);
        var callArgs = WithCount(args ?? [], count);

        if (TryTemplate(key + "." + category, out var template) ||
            TryTemplate(key + ".other", out template) ||
            TryTemplate(key, out template))
        {
            return Format(template, key, callArgs);
        }

        RecordMissing(key);
        return key;
    }

    /// <summary>
    /// Код загруженного языка, подходящего культуре (<c>ru-RU</c> → <c>ru</c>), или <c>null</c>.
    /// </summary>
    /// <remarks>
    /// Нужен первому запуску: сохранённого выбора ещё нет, и если система на русском,
    /// логично открыть русский интерфейс. После первого явного выбора это больше не применяется.
    /// </remarks>
    public static string? MatchCulture(CultureInfo? culture)
    {
        var name = culture?.Name;
        if (string.IsNullOrEmpty(name) || name == CultureInfo.InvariantCulture.Name)
            return null;

        foreach (var language in _available)
        {
            if (string.Equals(language.Code, name, StringComparison.OrdinalIgnoreCase))
                return language.Code;
        }

        var prefix = name.Length >= 2 ? name[..2] : name;

        foreach (var language in _available)
        {
            if (string.Equals(language.Code, prefix, StringComparison.OrdinalIgnoreCase))
                return language.Code;
        }

        foreach (var language in _available)
        {
            if (language.Code.StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase))
                return language.Code;
        }

        return null;
    }

    /// <summary>Забывает всё загруженное: изоляция тестов.</summary>
    internal static void Reset()
    {
        Missing.Clear();
        MissingPlaceholders.Clear();
        _available = [];
        _current = LanguageInfo.Empty;
        _fallback = LanguageInfo.Empty;
        _diagnostics = [];
        _loaded = false;
    }

    /// <summary>Читает все <c>*.json</c> каталога; непригодные файлы только комментируются.</summary>
    private static void LoadFiles(string root, List<LanguageInfo> loaded, List<string> diagnostics)
    {
        string[] files;

        try
        {
            files = Directory.GetFiles(root, "*" + LanguageFileParser.Extension);
        }
        catch (Exception exception)
        {
            diagnostics.Add($"language directory \"{root}\" could not be listed: {exception.Message}");
            return;
        }

        foreach (var file in files)
        {
            var code = Path.GetFileNameWithoutExtension(file);
            string json;

            try
            {
                json = File.ReadAllText(file);
            }
            catch (Exception exception)
            {
                diagnostics.Add($"{code}: cannot read \"{file}\": {exception.Message}");
                continue;
            }

            if (LanguageFileParser.Parse(json, code, diagnostics) is { } language)
                loaded.Add(language);
        }

        if (loaded.Count > 0)
            return;

        diagnostics.Add($"no usable language files in \"{root}\" — every string will show its key");
    }

    /// <summary>Язык-эталон: <c>en</c>, а если его нет — первый загруженный.</summary>
    private static LanguageInfo PickFallback(List<LanguageInfo> loaded)
    {
        foreach (var language in loaded)
        {
            if (string.Equals(language.Code, DefaultCode, StringComparison.OrdinalIgnoreCase))
                return language;
        }

        return loaded.Count > 0 ? loaded[0] : LanguageInfo.Empty;
    }

    /// <summary>Выбор языка на старте: сохранённый → язык системы → <c>en</c> → первый.</summary>
    private static LanguageInfo Choose(List<LanguageInfo> loaded, string? preferredCode, List<string> diagnostics)
    {
        if (!string.IsNullOrWhiteSpace(preferredCode))
        {
            foreach (var language in loaded)
            {
                if (string.Equals(language.Code, preferredCode, StringComparison.OrdinalIgnoreCase))
                    return language;
            }

            diagnostics.Add(
                $"saved language \"{preferredCode}\" is not available — falling back to the system language");
        }

        if (MatchCulture(CultureInfo.CurrentUICulture) is { } match)
        {
            foreach (var language in loaded)
            {
                if (string.Equals(language.Code, match, StringComparison.OrdinalIgnoreCase))
                    return language;
            }
        }

        foreach (var language in loaded)
        {
            if (string.Equals(language.Code, DefaultCode, StringComparison.OrdinalIgnoreCase))
                return language;
        }

        return loaded.Count > 0 ? loaded[0] : LanguageInfo.Empty;
    }

    /// <summary>Порядок каталога: <c>en</c> первым (эталон), остальные по коду.</summary>
    private static int CompareLanguages(LanguageInfo left, LanguageInfo right)
    {
        var leftDefault = string.Equals(left.Code, DefaultCode, StringComparison.OrdinalIgnoreCase);
        var rightDefault = string.Equals(right.Code, DefaultCode, StringComparison.OrdinalIgnoreCase);

        if (leftDefault != rightDefault)
            return leftDefault ? -1 : 1;

        return string.Compare(left.Code, right.Code, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Ищет текст по цепочке «выбранный → эталон».</summary>
    private static bool TryTemplate(string key, out string template)
    {
        var current = _current;
        if (current.TryGet(key, out template))
            return true;

        var fallback = _fallback;
        if (!ReferenceEquals(fallback, current) && fallback.TryGet(key, out template))
            return true;

        template = string.Empty;
        return false;
    }

    /// <summary>
    /// Подставляет именованные значения в текст.
    /// </summary>
    /// <remarks>
    /// Разбор ручной, а не <c>string.Format</c>: тот требует позиционные <c>{0}</c>, и перевод
    /// не смог бы переставить слова. Неизвестный плейсхолдер остаётся на месте — строка
    /// не портится, а пропуск видно глазами и в диагностике.
    /// </remarks>
    private static string Format(string template, string key, (string Name, object? Value)[] args)
    {
        if (template.IndexOf('{') < 0 && template.IndexOf('}') < 0)
            return template;

        var builder = new StringBuilder(template.Length + 16);

        for (var index = 0; index < template.Length; ++index)
        {
            var symbol = template[index];

            if (symbol == '{')
            {
                if (index + 1 < template.Length && template[index + 1] == '{')
                {
                    builder.Append('{');
                    ++index;
                    continue;
                }

                var end = template.IndexOf('}', index + 1);
                if (end < 0)
                {
                    builder.Append(symbol);
                    continue;
                }

                var name = template.Substring(index + 1, end - index - 1);
                if (TryFind(args, name, out var value))
                    builder.Append(Stringify(value));
                else
                {
                    RecordMissingPlaceholder(key, name);
                    builder.Append(template, index, end - index + 1);
                }

                index = end;
                continue;
            }

            if (symbol == '}' && index + 1 < template.Length && template[index + 1] == '}')
            {
                builder.Append('}');
                ++index;
                continue;
            }

            builder.Append(symbol);
        }

        return builder.ToString();
    }

    /// <summary>Снимает экранирование литеральных скобок: <c>{{</c> → <c>{</c>, <c>}}</c> → <c>}</c>.</summary>
    private static string Unescape(string template)
    {
        if (template.IndexOf("{{", StringComparison.Ordinal) < 0 &&
            template.IndexOf("}}", StringComparison.Ordinal) < 0)
        {
            return template;
        }

        return template.Replace("{{", "{", StringComparison.Ordinal)
                       .Replace("}}", "}", StringComparison.Ordinal);
    }

    private static bool TryFind((string Name, object? Value)[] args, string name, out object? value)
    {
        foreach (var (argName, argValue) in args)
        {
            if (string.Equals(argName, name, StringComparison.Ordinal))
            {
                value = argValue;
                return true;
            }
        }

        value = null;
        return false;
    }

    /// <summary>Значение в тексте: числа — по текущей культуре, чтобы «1 000» выглядело привычно.</summary>
    private static string Stringify(object? value) => value switch
    {
        null => string.Empty,
        IFormattable formattable => formattable.ToString(null, CultureInfo.CurrentCulture),
        _ => value.ToString() ?? string.Empty,
    };

    /// <summary>Добавляет <c>count</c> в аргументы, если вызывающий его не передал.</summary>
    private static (string Name, object? Value)[] WithCount((string Name, object? Value)[] args, int count)
    {
        if (TryFind(args, "count", out _))
            return args;

        var extended = new (string Name, object? Value)[args.Length + 1];
        extended[0] = ("count", count);
        Array.Copy(args, 0, extended, 1, args.Length);
        return extended;
    }

    private static void RecordMissing(string key)
    {
        if (Missing.Count < MissingKeysLimit)
            Missing.TryAdd(key, 0);
    }

    private static void RecordMissingPlaceholder(string key, string name)
    {
        if (MissingPlaceholders.Count < MissingKeysLimit)
            MissingPlaceholders.TryAdd($"{key}:{{{name}}}", 0);
    }
}
