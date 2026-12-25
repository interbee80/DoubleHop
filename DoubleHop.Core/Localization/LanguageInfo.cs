using System;
using System.Collections.Generic;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Localization;

/// <summary>
/// Один загруженный язык: метаданные файла и словарь строк.
/// </summary>
/// <remarks>
/// <para>
/// Снимок неизменяемый: <see cref="Strings"/> — копия, которую никто не правит, поэтому
/// переключение языка можно делать подменой ссылки, и фоновый прогон пайпа вместе с UI-потоком
/// никогда не увидит полуобновлённого состояния.
/// </para>
/// <para>
/// Словарь плоский: ключ — стабильная латинская строка с точками (<c>Main.Menu.File.Save</c>),
/// значение — текст на этом языке. Вложенность JSON разворачивается при загрузке
/// (<see cref="LanguageFileParser"/>), наружу всегда выходит плоско.
/// </para>
/// </remarks>
public sealed record LanguageInfo(
    string Code,
    string Name,
    string? FlagDataUri,
    string PluralRule,
    IReadOnlyDictionary<string, string> Strings)
{
    /// <summary>Заглушка «языков нет»: строки показываются ключами, приложение работает.</summary>
    public static LanguageInfo Empty { get; } = new(
        Localizer.DefaultCode,
        "English",
        null,
        PluralRules.OneOther,
        new Dictionary<string, string>(StringComparer.Ordinal));

    /// <summary>Есть ли ключ в этом языке.</summary>
    public bool TryGet(string key, out string value) => Strings.TryGetValue(key, out value!);

    /// <summary>Флаг есть и выглядит как data-URI картинки.</summary>
    public bool HasFlag =>
        FlagDataUri is { Length: > 0 } flag && flag.StartsWith("data:", StringComparison.OrdinalIgnoreCase);
}
