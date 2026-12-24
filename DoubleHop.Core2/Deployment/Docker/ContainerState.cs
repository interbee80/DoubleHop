using System;

namespace DoubleHop.Core2.Deployment.Docker;

/// <summary>Состояние контейнера сервиса на узле: чем он занят и совпадает ли описание.</summary>
/// <param name="SpecHash">Хеш файла compose на узле; null — файла нет.</param>
/// <param name="Running">Контейнер запущен.</param>
/// <param name="Exists">Контейнер существует в любом состоянии.</param>
/// <param name="ComposeProject">Проект compose, которым он создан; null — создан не нами.</param>
internal sealed record ContainerState(
    string? SpecHash,
    bool Running,
    bool Exists,
    string? ComposeProject)
{
    /// <summary>Контейнер живёт по актуальному описанию: пересоздавать нечего.</summary>
    public bool MatchesSpec(string specHash) =>
        string.Equals(SpecHash, specHash, StringComparison.OrdinalIgnoreCase);

    /// <summary>Всё уже так, как надо: запущен и описание не менялось.</summary>
    public bool IsReady(string specHash) => Running && MatchesSpec(specHash);
}
