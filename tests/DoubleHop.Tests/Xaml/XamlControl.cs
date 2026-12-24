using System;
using System.Collections.Generic;

namespace DoubleHop.Tests.Xaml;

/// <summary>Разобранный XAML-контрол: тип его DataContext и все имена, которые он у него берёт.</summary>
/// <param name="Name">Имя файла для сообщений.</param>
/// <param name="FullPath">Полный путь к файлу.</param>
/// <param name="ContextTypeName">Тип из <c>d:DesignInstance</c>; null — не объявлен.</param>
/// <param name="ContextType">Найденный тип; null — не удалось загрузить.</param>
/// <param name="References">Имена из <c>Property="..."</c> и <c>{Binding ...}</c>.</param>
/// <param name="Problem">Почему контроль нельзя проверить (нет типа, не грузится сборка).</param>
public sealed record XamlControl(
    string Name,
    string FullPath,
    string? ContextTypeName,
    Type? ContextType,
    IReadOnlyList<XamlReference> References,
    string? Problem);
