using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows.Data;
using DoubleHop.Core.Localization;

namespace DoubleHop.App.WpfConverters;

/// <summary>
/// Разворачивает исключение вместе со всеми вложенными в текст для показа пользователю:
/// дерево сообщений, затем стек-трейсы. Причина ошибки обычно лежит не в первом
/// исключении, а во вложенном, поэтому дерево важнее текста верхнего уровня.
/// </summary>
public class ExceptionConverter : IValueConverter
{
    private const string Branch = "╠═ ";
    private const string LastBranch = "╚═ ";
    private const string ChildIndent = "║  ";
    private const string LastChildIndent = "   ";
    private const char Rule = '─';
    private const int RuleLength = 80;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not Exception exception)
            return null;

        var text = new StringBuilder();
        AppendMessage(text, exception, string.Empty, true, true);
        AppendStackTrace(text, exception);
        return text.ToString();
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    /// <summary>Пишет дерево сообщений: корень без отступа, вложенные — с ветками.</summary>
    private static void AppendMessage(StringBuilder text, Exception exception, string prefix, bool isLast, bool isRoot)
    {
        if (isRoot)
            text.AppendLine(Describe(exception));
        else
            text.Append(prefix).Append(isLast ? LastBranch : Branch).AppendLine(Describe(exception));

        // Отступ детей растёт только у вложенных уровней: у корня ветки начинаются с нуля.
        var childPrefix = isRoot ? prefix : prefix + (isLast ? LastChildIndent : ChildIndent);
        var innerExceptions = InnerOf(exception);
        for (var i = 0; i < innerExceptions.Count; ++i)
            AppendMessage(text, innerExceptions[i], childPrefix, i == innerExceptions.Count - 1, false);
    }

    /// <summary>Пишет стек-трейсы всех исключений цепочки под общим разделителем.</summary>
    private static void AppendStackTrace(StringBuilder text, Exception exception)
    {
        var traces = new List<(string Type, string Trace)>();
        CollectTraces(exception, traces);
        if (traces.Count == 0)
            return;

        text.AppendLine();
        foreach (var (type, trace) in traces)
        {
            text.AppendLine(new string(Rule, RuleLength));
            text.AppendLine(type);
            text.AppendLine(trace);
        }
    }

    private static void CollectTraces(Exception exception, List<(string Type, string Trace)> traces)
    {
        if (!string.IsNullOrWhiteSpace(exception.StackTrace))
            traces.Add((exception.GetType().Name, exception.StackTrace.TrimEnd()));

        foreach (var innerException in InnerOf(exception))
            CollectTraces(innerException, traces);
    }

    /// <summary>
    /// Вложенные исключения: у <see cref="AggregateException"/> их несколько,
    /// у остальных — не больше одного.
    /// </summary>
    private static IReadOnlyList<Exception> InnerOf(Exception exception)
        => exception is AggregateException { InnerExceptions.Count: > 0 } aggregate
            ? aggregate.InnerExceptions
            : exception.InnerException is { } innerException ? [innerException] : [];

    private static string Describe(Exception exception)
    {
        if (exception is AggregateException { InnerExceptions.Count: > 0 } aggregate)
        {
            // «3 исключения» / «3 exceptions»: форма выбирается правилом текущего языка,
            // самодельного склонения здесь больше нет. Имя типа не переводится.
            return "AggregateException: " + Localizer.Plural("Exception.Count", aggregate.InnerExceptions.Count);
        }

        var message = string.IsNullOrWhiteSpace(exception.Message)
            ? Localizer.T("Exception.NoDescription")
            : exception.Message.ReplaceLineEndings(" ");

        return $"{exception.GetType().Name}: {message}";
    }
}
