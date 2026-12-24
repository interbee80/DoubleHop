using System.Collections.Generic;

namespace DoubleHop.Core2.Deployment.Docker;

/// <summary>
/// Состояние контейнера вместе с дополнительными значениями пробы.
/// </summary>
/// <param name="State">Что известно про контейнер и файл compose.</param>
/// <param name="Values">
/// Ответы на собственные вопросы шага: хеш конфига, время handshake, версия compose.
/// У каждой такой проверки свой ключ, и она приходит тем же вызовом — лишний круг SSH
/// на каждом ожидании handshake был бы заметен.
/// </param>
internal sealed record ContainerProbe(ContainerState State, IReadOnlyDictionary<string, string> Values)
{
    /// <summary>Значение пробы; null — такого ключа не было или он пуст.</summary>
    public string? Value(string key) =>
        Values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
}
