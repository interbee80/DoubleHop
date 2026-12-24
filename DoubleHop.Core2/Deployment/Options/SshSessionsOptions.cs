using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>Настройки подключения, которые шаги не должны задавать по отдельности.</summary>
/// <param name="ConnectTimeout">Сколько ждать установления SSH-соединения.</param>
/// <param name="CommandTimeout">Таймаут одной команды по умолчанию.</param>
public sealed record SshSessionsOptions(TimeSpan ConnectTimeout, TimeSpan CommandTimeout)
{
    /// <summary>Разумные значения по умолчанию: 15 с на подключение, 2 мин на команду.</summary>
    public static SshSessionsOptions Default { get; } =
        new(TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(2));
}
