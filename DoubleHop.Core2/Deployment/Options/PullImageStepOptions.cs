using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>
/// Готовый образ, который нужно только скачать на узел.
/// </summary>
/// <remarks>
/// Базовый образ <c>amneziawg-go</c> публикуется в Docker Hub, и собирать его на узле
/// незачем: Dockerfile тянет <c>golang</c> на гигабайт, собирает демон и утилиты на
/// закреплённом коммите amneziawg-tools — это минуты времени и пара гигабайт диска ради
/// того, что уже собрано и опубликовано. Скачивание того же образа — сотни мегабайт
/// и секунды.
/// </remarks>
public sealed record PullImageStepOptions
{
    /// <summary>Тег образа на узле и в реестре.</summary>
    public string Image { get; init; } = Consts.Images.AmneziaAwgGo;

    /// <summary>Таймаут скачивания: на медленном канале образ идёт долго.</summary>
    public TimeSpan PullTimeout { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>Таймаут мелких docker-команд (проверки).</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromMinutes(2);
}
