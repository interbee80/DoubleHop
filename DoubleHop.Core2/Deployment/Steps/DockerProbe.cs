namespace DoubleHop.Core2.Deployment.Steps;

/// <summary>Снимок состояния docker на узле, снятый одной командой.</summary>
/// <param name="Binary">Путь к бинарю docker; null — docker не установлен.</param>
/// <param name="ServerVersion">Версия демона; null — демон не отвечает.</param>
/// <param name="ComposeVersion">Версия плагина compose; null — плагина нет.</param>
/// <param name="Active">Состояние службы (<c>systemctl is-active</c>).</param>
/// <param name="Enabled">Автозапуск службы (<c>systemctl is-enabled</c>).</param>
internal sealed record DockerProbe(
    string? Binary,
    string? ServerVersion,
    string? ComposeVersion,
    string? Active,
    string? Enabled);
