using System;

namespace DoubleHop.Core2.Deployment.Format;

/// <summary>Строка YAML в двойных кавычках — единственное место, где это правило записано.</summary>
/// <remarks>
/// Значения в compose-файлах мы пишем всегда в кавычках: без них YAML толкует числа, «да/нет»
/// и двоеточия по-своему, а пути вида <c>/opt/doublehop/awg/awg0:/etc/amnezia</c> ломаются
/// молча. Экранирование одинаковое для всех файлов, поэтому живёт здесь, а не в каждом
/// сборщике конфигов.
/// </remarks>
internal static class YamlText
{
    /// <summary>Значение в двойных кавычках с экранированием кавычек и обратных слэшей.</summary>
    public static string Quote(string? value) =>
        "\"" + (value ?? "").Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
