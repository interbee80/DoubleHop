using System;
using System.Text;

namespace DoubleHop.Core2.Heplers;

/// <summary>
/// Превращает человеческое название в имя, которое принимает docker.
/// </summary>
/// <remarks>
/// <para>
/// Docker разрешает в имени контейнера только латиницу, цифры и «-», «_», «.», причём первый
/// символ — буква или цифра. Названия сервисов пишутся по-русски, поэтому кириллица
/// транслитерируется, а всё остальное превращается в дефисы: «Телеграм прокси» →
/// <c>telegram-proksi</c>.
/// </para>
/// <para>
/// Пустая строка — сигнал «названия нет»: вызывающий сам решает, что подставить.
/// Хеши и идентификаторы сюда не подмешиваются: имя должно быть предсказуемым и читаемым.
/// </para>
/// </remarks>
public static class Slug
{
    /// <summary>Предел длины: docker принимает до 255, но в именах файлов и логах длинное мешает.</summary>
    private const int MaxLength = 40;

    private static readonly (char From, string To)[] Transliteration =
    [
        ('а', "a"), ('б', "b"), ('в', "v"), ('г', "g"), ('д', "d"), ('е', "e"), ('ё', "e"),
        ('ж', "zh"), ('з', "z"), ('и', "i"), ('й', "y"), ('к', "k"), ('л', "l"), ('м', "m"),
        ('н', "n"), ('о', "o"), ('п', "p"), ('р', "r"), ('с', "s"), ('т', "t"), ('у', "u"),
        ('ф', "f"), ('х', "h"), ('ц', "c"), ('ч', "ch"), ('ш', "sh"), ('щ', "sch"), ('ъ', ""),
        ('ы', "y"), ('ь', ""), ('э', "e"), ('ю', "yu"), ('я', "ya"),
        (' ', "-"), ('_', "-"), ('.', "-"), ('/', "-"), ('\\', "-"), ('"', ""), ('\'', ""),
    ];

    /// <summary>Имя для docker из произвольного текста; пустая строка — если ничего не осталось.</summary>
    public static string From(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";

        var lowered = text.Trim().ToLowerInvariant();
        var builder = new StringBuilder(lowered.Length);

        foreach (var symbol in lowered)
        {
            if (symbol is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                builder.Append(symbol);
                continue;
            }

            if (TryTransliterate(symbol, out var latin))
            {
                builder.Append(latin);
                continue;
            }

            // Всё непечатное и непонятное — разделитель, но без повторов.
            if (builder.Length > 0 && builder[^1] != '-')
                builder.Append('-');
        }

        var result = builder.ToString().Trim('-');

        if (result.Length > MaxLength)
            result = result[..MaxLength].Trim('-');

        return result;
    }

    private static bool TryTransliterate(char symbol, out string latin)
    {
        foreach (var (from, to) in Transliteration)
        {
            if (from != symbol)
                continue;

            latin = to;
            return true;
        }

        latin = "";
        return false;
    }
}
