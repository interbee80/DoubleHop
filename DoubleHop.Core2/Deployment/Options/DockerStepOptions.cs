using DoubleHop.Core2.Deployment.Options;
using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>Как вести себя с отсутствующим docker.</summary>
public sealed record DockerStepOptions
{
    /// <summary>Ставить docker, если его нет. false — только проверять.</summary>
    public bool AllowInstall { get; init; } = true;

    /// <summary>
    /// Сколько ждать установки: скачивание пакетов и первый запуск демона идут минутами,
    /// поэтому таймаут команд по умолчанию здесь не подходит.
    /// </summary>
    public TimeSpan InstallTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Официальный скрипт установки Docker (сам определяет apt/dnf/yum).</summary>
    public string InstallScriptUrl { get; init; } = Consts.Endpoints.DockerInstallScript;
}
