using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace DoubleHop.Tests.Xaml;

/// <summary>
/// Разбирает XAML как текст: тип DataContext из <c>d:DesignInstance</c> и имена,
/// которые разметка у этого DataContext берёт.
/// </summary>
/// <remarks>
/// <para>
/// Специально без загрузки XAML: WPF-парсер потребовал бы создавать контролы, а нам нужен
/// только контракт «имя в разметке ↔ публичное свойство модели». Текстовый разбор
/// достаточно точен для форм этого проекта и не тянет за собой поток WPF.
/// </para>
/// <para>
/// Привязки с явным источником (<c>Source=</c>, <c>ElementName=</c>, <c>RelativeSource=</c>)
/// пропускаются: они смотрят не на DataContext, и проверять их этим правилом нельзя.
/// </para>
/// </remarks>
public static class XamlScanner
{
    private static readonly Regex DesignInstance = new(
        "d:DataContext=\"\\{d:DesignInstance\\s+Type=([^,}\\s]+)", RegexOptions.Compiled);

    private static readonly Regex NamespaceDeclaration = new(
        "xmlns:([\\w:]+)=\"clr-namespace:([^;\"]+)(?:;assembly=([^\"]+))?\"", RegexOptions.Compiled);

    private static readonly Regex Binding = new(
        "\\{(?:Binding|TemplateBinding)\\b([^}]*)\\}", RegexOptions.Compiled);

    private static readonly Regex PropertyAttribute = new(
        "\\bProperty=\"([^\"]+)\"", RegexOptions.Compiled);

    /// <summary>Читает файл и разбирает его.</summary>
    public static XamlControl Scan(string path)
    {
        var text = File.ReadAllText(path);
        var name = Path.GetFileName(path);
        var references = new List<XamlReference>();

        foreach (Match match in PropertyAttribute.Matches(text))
        {
            var value = match.Groups[1].Value.Trim();

            if (value.Length > 0)
                references.Add(new XamlReference(value, LineOf(text, match.Index), FromPropertyAttribute: true));
        }

        foreach (Match match in Binding.Matches(text))
        {
            if (BindingPath(match.Groups[1].Value) is { Length: > 0 } bindingPath)
            {
                references.Add(new XamlReference(bindingPath, LineOf(text, match.Index),
                    FromPropertyAttribute: false));
            }
        }

        var declared = DesignInstance.Match(text);

        if (!declared.Success)
        {
            return new XamlControl(name, path, null, null, references,
                "нет d:DataContext с d:DesignInstance: тип DataContext неизвестен, привязки нечем проверить");
        }

        var typeName = declared.Groups[1].Value;
        var (type, problem) = ResolveType(text, typeName);

        return new XamlControl(name, path, typeName, type, references, problem);
    }

    /// <summary>Все XAML-контролы каталога вместе с подкаталогами.</summary>
    public static IReadOnlyList<XamlControl> ScanDirectory(string directory) =>
        Directory
            .EnumerateFiles(directory, "*.xaml", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .Select(Scan)
            .ToArray();

    /// <summary>Путь из содержимого привязки; null — привязка не к DataContext.</summary>
    private static string? BindingPath(string content)
    {
        var trimmed = content.Trim();

        if (trimmed.Contains("Source=", StringComparison.Ordinal)
            || trimmed.Contains("ElementName=", StringComparison.Ordinal)
            || trimmed.Contains("RelativeSource=", StringComparison.Ordinal))
            return null;

        var pathPart = trimmed.StartsWith("Path=", StringComparison.Ordinal)
            ? trimmed[5..]
            : trimmed;

        // «Path=Hostname, Mode=OneWay» → «Hostname»; пустое содержимое — привязка к самому DataContext.
        var comma = pathPart.IndexOf(',');
        var path = (comma < 0 ? pathPart : pathPart[..comma]).Trim().Trim('"', '\'');

        return path.Length == 0 || path.StartsWith('{') ? null : path;
    }

    /// <summary>Находит тип по имени из <c>Type=alias:Name</c>, используя объявления xmlns.</summary>
    private static (Type? Type, string? Problem) ResolveType(string text, string qualifiedName)
    {
        var separator = qualifiedName.IndexOf(':');
        var alias = separator < 0 ? "" : qualifiedName[..separator];
        var shortName = separator < 0 ? qualifiedName : qualifiedName[(separator + 1)..];

        var declaration = NamespaceDeclaration.Matches(text)
            .FirstOrDefault(match => match.Groups[1].Value == alias);

        if (declaration is null)
            return (null, $"в файле нет объявления xmlns:{alias} — тип «{qualifiedName}» не найти");

        var space = declaration.Groups[2].Value;
        var assemblyName = declaration.Groups[3].Success ? declaration.Groups[3].Value : null;
        var fullName = $"{space}.{shortName}";

        // Без ;assembly= тип лежит в той же сборке, что и контрол (приложение), а её тесты
        // не грузят: это не ошибка разметки, но проверить привязки нечем.
        if (assemblyName is null)
            return (null, $"тип «{fullName}» объявлен без имени сборки — он в приложении, а не в Core2");

        try
        {
            var assembly = Assembly.Load(assemblyName);
            var type = assembly.GetType(fullName);

            return type is null
                ? (null, $"в сборке {assemblyName} нет типа «{fullName}»")
                : (type, null);
        }
        catch (Exception exception)
        {
            return (null, $"сборка {assemblyName} не загрузилась: {exception.Message}");
        }
    }

    /// <summary>Номер строки по позиции в тексте.</summary>
    private static int LineOf(string text, int index)
    {
        var line = 1;

        for (var position = 0; position < index && position < text.Length; position++)
            if (text[position] == '\n')
                line++;

        return line;
    }
}
