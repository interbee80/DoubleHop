using System;

namespace DoubleHop.Tests.Xaml;

/// <summary>
/// Одно имя, которое XAML берёт у DataContext: путь из <c>Property="X"</c> или <c>{Binding X}</c>.
/// </summary>
/// <param name="Path">Путь через точку, как он написан в разметке.</param>
/// <param name="Line">Строка файла — чтобы сообщение о падении вело прямо туда.</param>
/// <param name="FromPropertyAttribute">
/// true — имя взято из <c>Property="..."</c> (строковые контролы свойств), false — из привязки.
/// </param>
public sealed record XamlReference(string Path, int Line, bool FromPropertyAttribute)
{
    /// <summary>Как ссылка выглядит в сообщении.</summary>
    public string Describe() => FromPropertyAttribute ? $"Property=\"{Path}\"" : $"{{Binding {Path}}}";
}
