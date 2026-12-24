using System;
using System.Collections.Generic;
using System.Linq;

namespace DoubleHop.Core2.Ssh;

/// <summary>
/// Пути на удалённом узле — всегда POSIX, независимо от того, что стоит на машине оператора.
/// </summary>
/// <remarks>
/// Собирать пути через <see cref="System.IO.Path"/> нельзя: на Windows он даст обратные слэши,
/// и sshd получит «/opt\doublehop\config.json». Здесь только прямой слэш и только
/// нормализация вида «лишние //» и «хвостовой /»; «..» и «~» намеренно не раскрываются —
/// такие пути вызывающий не должен строить, а молчаливое раскрытие прячет ошибку.
/// </remarks>
public static class RemotePath
{
    /// <summary>Корень файловой системы.</summary>
    public const string Root = "/";

    /// <summary>Склеивает части пути: «/opt», «doublehop» → «/opt/doublehop».</summary>
    public static string Combine(params string[] parts)
    {
        ArgumentNullException.ThrowIfNull(parts);

        var segments = parts
            .Where(part => !string.IsNullOrWhiteSpace(part))
            .SelectMany(part => part.Split('/', StringSplitOptions.RemoveEmptyEntries));

        var joined = string.Join('/', segments);
        return joined.Length == 0 ? Root : Root + joined;
    }

    /// <summary>Приводит путь к абсолютному виду: ведущий «/», без «//» и хвостового «/».</summary>
    public static string Normalize(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return Combine(path);
    }

    /// <summary>Каталог файла: «/opt/a/b.conf» → «/opt/a»; у «/a» → «/».</summary>
    public static string DirectoryOf(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var normalized = Normalize(path);
        var slash = normalized.LastIndexOf('/');

        return slash <= 0 ? Root : normalized[..slash];
    }

    /// <summary>Имя файла в пути: «/opt/a/b.conf» → «b.conf».</summary>
    public static string FileNameOf(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var normalized = Normalize(path);
        var slash = normalized.LastIndexOf('/');

        return normalized[(slash + 1)..];
    }

    /// <summary>Части абсолютного пути без корня: «/opt/a/b.conf» → ["opt", "a", "b.conf"].</summary>
    public static IReadOnlyList<string> Segments(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return Normalize(path)[1..].Split('/', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// Обёрнуть аргумент для shell: одинарные кавычки, внутренняя кавычка — через «'\''».
    /// </summary>
    /// <remarks>
    /// Такой аргумент shell понимает буквально: пробелы, «$», «;», «&amp;» и кавычки
    /// внутри остаются частью значения и не превращаются в новую команду.
    /// </remarks>
    public static string Quote(string argument)
    {
        ArgumentNullException.ThrowIfNull(argument);

        return "'" + argument.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
    }
}
