using System;
using System.Collections.Generic;
using System.Linq;

namespace DoubleHop.Tests;

/// <summary>
/// Проверки с сообщением на русском: в xUnit стандартные утверждения печатают значения,
/// а для этих тестов важнее контекст — какой именно путь XAML или какая настройка сломались.
/// </summary>
/// <remarks>
/// Тонкая обёртка над <see cref="Assert"/>: сами проверки остаются xUnit-овскими, поэтому
/// падение видно в обозревателе тестов как обычный провал утверждения, с нашим текстом.
/// </remarks>
internal static class Check
{
    /// <summary>Значения должны совпадать; сообщение объясняет, что именно сравнивали.</summary>
    public static void Equal<T>(T expected, T actual, string message) =>
        Assert.True(EqualityComparer<T>.Default.Equals(expected, actual),
            $"{message}: ожидалось «{expected}», получено «{actual}»");

    /// <summary>Объект должен быть не null; сообщение называет проверяемое поле.</summary>
    public static void NotNull(object? value, string message) =>
        Assert.True(value is not null, message);

    /// <summary>Списка проблем быть не должно; иначе печатаются все.</summary>
    public static void NoProblems(IReadOnlyList<string> problems, string subject)
    {
        if (problems.Count == 0)
            return;

        Assert.Fail(
            $"{subject}: проблем {problems.Count}" + Environment.NewLine +
            string.Join(Environment.NewLine, problems.Select(problem => "    • " + problem)));
    }
}
