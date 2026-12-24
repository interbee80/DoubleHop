using System;
using System.Linq;
using System.Reflection;

namespace DoubleHop.Tests.Xaml;

/// <summary>
/// Проверяет путь привязки по типу: <c>Tunnel.PeerA.Title</c> → свойства Tunnel, PeerA, Title.
/// </summary>
/// <remarks>
/// Имена путей WPF сопоставляет с CLR-свойствами с учётом регистра, поэтому и здесь
/// сравнение точное. Если сегмента нет, в подсказке перечисляются похожие по имени
/// свойства типа — чаще всего это опечатка или переименование поля в модели.
/// </remarks>
public static class PropertyPath
{
    /// <summary>Первое отсутствующее имя в пути; null — путь разрешается целиком.</summary>
    public static string? FirstMissing(Type type, string path)
    {
        ArgumentNullException.ThrowIfNull(type);

        var current = type;

        foreach (var raw in path.Split('.'))
        {
            var segment = raw.Trim();

            if (segment.Length == 0)
                continue;

            // Индексаторы и вызовы методов в разметке этого проекта не встречаются.
            var indexer = segment.IndexOf('[');

            if (indexer >= 0)
                segment = segment[..indexer];

            var property = current.GetProperty(segment, BindingFlags.Public | BindingFlags.Instance);

            if (property is null)
                return $"у типа {current.Name} нет свойства «{segment}»{Suggestion(current, segment)}";

            current = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        }

        return null;
    }

    /// <summary>Похожие по имени свойства: помогают увидеть опечатку в разметке.</summary>
    private static string Suggestion(Type type, string segment)
    {
        var similar = type
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => string.Equals(property.Name, segment, StringComparison.OrdinalIgnoreCase))
            .Select(property => property.Name)
            .ToArray();

        return similar.Length == 0 ? "" : $" (есть {string.Join(", ", similar)})";
    }
}
