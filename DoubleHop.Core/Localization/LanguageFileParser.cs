using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace DoubleHop.Core.Localization;

/// <summary>
/// Разбор одного файла языка (<c>Languages/xx.json</c>) в <see cref="LanguageInfo"/>.
/// </summary>
/// <remarks>
/// <para>
/// Разбор намеренно не бросает исключений: битый файл — это пропуск языка с сообщением
/// в журнал, а не падение приложения (требование F8). Все замечания складываются
/// в <paramref name="diagnostics"/> строками на английском — это техническая диагностика,
/// а не текст для пользователя.
/// </para>
/// <para>
/// Вложенные объекты внутри <c>strings</c> разворачиваются в плоские ключи через точку:
/// <c>{"Main": {"Menu": {"File": "File"}}}</c> даёт ключ <c>Main.Menu.File</c>. Эталон
/// в поставке плоский, но редактору бывает удобнее дерево.
/// </para>
/// </remarks>
internal static class LanguageFileParser
{
    /// <summary>Расширение файлов языка; имя файла без него — код языка.</summary>
    internal const string Extension = ".json";

    /// <summary>Версия формата, которую понимает этот код.</summary>
    internal const int SupportedSchema = 1;

    /// <summary>Разбирает файл; <c>null</c> — файл непригоден, причина уже в диагностике.</summary>
    internal static LanguageInfo? Parse(string json, string expectedCode, IList<string> diagnostics)
    {
        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
        }
        catch (JsonException exception)
        {
            diagnostics.Add($"{expectedCode}: invalid JSON ({exception.Message})");
            return null;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                diagnostics.Add($"{expectedCode}: root is not a JSON object");
                return null;
            }

            CheckSchema(root, expectedCode, diagnostics);

            var code = ReadCode(root, expectedCode, diagnostics);
            var name = ReadString(root, "name");
            if (string.IsNullOrWhiteSpace(name))
            {
                name = code;
                diagnostics.Add($"{expectedCode}: \"name\" is missing, using the code as the name");
            }

            var flag = ReadFlag(root, expectedCode, diagnostics);
            var pluralRule = ReadPluralRule(root, expectedCode, diagnostics);
            var strings = new Dictionary<string, string>(StringComparer.Ordinal);

            if (!root.TryGetProperty("strings", out var section) || section.ValueKind != JsonValueKind.Object)
            {
                diagnostics.Add($"{expectedCode}: \"strings\" is missing or not an object");
                return null;
            }

            Flatten(section, prefix: null, strings, expectedCode, diagnostics);

            if (strings.Count == 0)
                diagnostics.Add($"{expectedCode}: no strings loaded");

            return new LanguageInfo(code, name, flag, pluralRule, strings);
        }
    }

    /// <summary>Читает код языка: имя файла главнее поля, расхождение — в диагностику.</summary>
    private static string ReadCode(JsonElement root, string expectedCode, IList<string> diagnostics)
    {
        var declared = ReadString(root, "code");

        if (string.IsNullOrWhiteSpace(declared))
            return expectedCode;

        if (!string.Equals(declared, expectedCode, StringComparison.OrdinalIgnoreCase))
        {
            diagnostics.Add(
                $"{expectedCode}: \"code\" says \"{declared}\" — the file name wins, language registered as \"{expectedCode}\"");
            return expectedCode;
        }

        return expectedCode;
    }

    private static void CheckSchema(JsonElement root, string code, IList<string> diagnostics)
    {
        if (!root.TryGetProperty("schema", out var schema))
            return;

        if (schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version))
        {
            diagnostics.Add($"{code}: \"schema\" is not a number, assuming {SupportedSchema}");
            return;
        }

        if (version != SupportedSchema)
        {
            diagnostics.Add(
                $"{code}: format schema {version} is newer than {SupportedSchema} — loading anyway, unknown fields are ignored");
        }
    }

    private static string? ReadFlag(JsonElement root, string code, IList<string> diagnostics)
    {
        var flag = ReadString(root, "flag");
        if (string.IsNullOrWhiteSpace(flag))
            return null;

        if (!flag.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            diagnostics.Add($"{code}: \"flag\" is not a data: URI, falling back to the letter placeholder");
            return null;
        }

        return flag;
    }

    private static string ReadPluralRule(JsonElement root, string code, IList<string> diagnostics)
    {
        var rule = ReadString(root, "pluralRule");
        if (string.IsNullOrWhiteSpace(rule))
            return PluralRules.OneOther;

        if (!PluralRules.IsKnown(rule))
        {
            diagnostics.Add($"{code}: unknown pluralRule \"{rule}\", using {PluralRules.OneOther}");
            return PluralRules.OneOther;
        }

        return rule.ToLowerInvariant();
    }

    /// <summary>Разворачивает дерево строк в плоские ключи через точку.</summary>
    private static void Flatten(
        JsonElement section,
        string? prefix,
        Dictionary<string, string> strings,
        string code,
        IList<string> diagnostics)
    {
        foreach (var property in section.EnumerateObject())
        {
            var key = prefix is null ? property.Name : prefix + "." + property.Name;

            switch (property.Value.ValueKind)
            {
                case JsonValueKind.Object:
                    Flatten(property.Value, key, strings, code, diagnostics);
                    break;

                case JsonValueKind.String:
                    if (strings.ContainsKey(key))
                        diagnostics.Add($"{code}: duplicate key \"{key}\", the last value wins");

                    strings[key] = property.Value.GetString() ?? string.Empty;
                    break;

                case JsonValueKind.Null:
                    diagnostics.Add($"{code}: key \"{key}\" is null, skipped");
                    break;

                default:
                    diagnostics.Add($"{code}: key \"{key}\" is not a string, skipped");
                    break;
            }
        }
    }

    private static string? ReadString(JsonElement root, string name)
    {
        if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
            return value.GetString();

        return null;
    }
}
