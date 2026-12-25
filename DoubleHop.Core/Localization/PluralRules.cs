using System;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Localization;

/// <summary>
/// Выбор формы множественного числа по правилу языка.
/// </summary>
/// <remarks>
/// <para>
/// Формы хранятся под-ключами <c>Key.one</c>, <c>Key.few</c>, <c>Key.many</c>, <c>Key.other</c>.
/// Языку не нужно иметь все четыре: правило возвращает категорию, а <see cref="Localizer.Plural"/>
/// падает на <c>Key.other</c>, затем на сам <c>Key</c>.
/// </para>
/// <para>
/// Набор правил расширяемый: новое правило — новая ветка в <see cref="Category"/> и строка
/// в <see cref="Known"/>. Незнакомое правило считается <see cref="OneOther"/>, чтобы чужой
/// файл языка всё равно работал.
/// </para>
/// </remarks>
public static class PluralRules
{
    /// <summary>Правило по умолчанию: одна форма для 1, общая для остального.</summary>
    public const string OneOther = "one-other";

    /// <summary>Славянское правило: 1 / 2–4 / 5–20 и далее по кругу.</summary>
    public const string Slavic = "ru";

    /// <summary>Украинское правило совпадает со славянским по категориям.</summary>
    public const string Ukrainian = "uk";

    /// <summary>Правила, которые умеет выбирать этот код.</summary>
    public static readonly string[] Known = [OneOther, Slavic, Ukrainian];

    /// <summary>Категория формы для числа: <c>one</c>, <c>few</c>, <c>many</c> или <c>other</c>.</summary>
    public static string Category(string? rule, int count)
    {
        var magnitude = count < 0 ? -count : count;

        return Normalize(rule) switch
        {
            Slavic or Ukrainian => SlavicCategory(magnitude),
            _ => magnitude == 1 ? "one" : "other",
        };
    }

    /// <summary>
    /// Приводит идентификатор правила к известному: незнакомое правило — <see cref="OneOther"/>.
    /// </summary>
    public static string Normalize(string? rule) =>
        rule is { Length: > 0 } value && IsKnown(value) ? value.ToLowerInvariant() : OneOther;

    /// <summary>Правило известно этому коду.</summary>
    public static bool IsKnown(string rule)
    {
        foreach (var known in Known)
            if (string.Equals(known, rule, StringComparison.OrdinalIgnoreCase))
                return true;

        return false;
    }

    /// <summary>
    /// Славянское правило: 1 → <c>one</c>, 2–4 → <c>few</c>, 5–20 и 0 → <c>many</c>;
    /// исключение — 11–14 всегда <c>many</c> (11 «пиров», но 21 «пир»).
    /// </summary>
    private static string SlavicCategory(int magnitude)
    {
        var lastTwo = magnitude % 100;
        if (lastTwo is >= 11 and <= 14)
            return "many";

        return (magnitude % 10) switch
        {
            1 => "one",
            2 or 3 or 4 => "few",
            _ => "many",
        };
    }
}
