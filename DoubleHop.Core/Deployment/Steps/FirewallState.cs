using System;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

/// <summary>Состояние брандмауэра узла.</summary>
/// <param name="Ufw">Путь к ufw; null — не установлен.</param>
/// <param name="Status">Первая строка <c>ufw status</c>: «Status: active» / «inactive».</param>
/// <param name="Version">Первая строка <c>ufw version</c>.</param>
internal sealed record FirewallState(string? Ufw, string? Status, string? Version)
{
    /// <summary>Установлен и работает.</summary>
    /// <remarks>
    /// Сравнение именно с «Status: active»: подстрока «active» есть и в «inactive», из-за чего
    /// выключенный брандмауэр выглядел бы включённым и не включался никогда.
    /// </remarks>
    public bool IsActive => Status?.Contains("Status: active", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Короткое описание для карточки: «ufw 0.36.2, активно».</summary>
    public string Describe()
    {
        var version = Version is { Length: > 0 } text ? text : "ufw";
        // Слова состояния видит пользователь в результате шага, поэтому они из файла языка.
        var state = IsActive
            ? Localizer.T("Steps.Firewall.State.Active")
            : Status is { Length: > 0 }
                ? Localizer.T("Steps.Firewall.State.Inactive")
                : Localizer.T("Steps.Firewall.State.Unknown");

        return $"{version}, {state}";
    }
}
