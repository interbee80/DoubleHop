using System;
using System.ComponentModel;
using System.Text.Json.Serialization;
using DoubleHop.Core.Mvvm;

namespace DoubleHop.App.ViewModels;

/// <summary>
/// Глобальные настройки приложения: значения, которые не принадлежат проекту.
/// </summary>
/// <remarks>
/// <para>
/// Класс один на процесс (<see cref="Instance"/>) и он же — модель окна «Настройки»:
/// окно биндится прямо в него, отдельного черновика нет. Хранятся значения в тех единицах,
/// в которых их вводит человек (секунды и миллисекунды), а потребители — опрос узлов
/// (<see cref="Services.HostMonitor"/>) — берут готовые <see cref="TimeSpan"/> из свойств
/// <see cref="PingInterval"/>, <see cref="PingTimeout"/> и <see cref="PingDegradedThreshold"/>.
/// </para>
/// <para>
/// Так как правки попадают сюда сразу (биндинг строк формы), «Отмена» в окне настроек
/// восстанавливает значения из <see cref="Capture"/> — снимка, снятого при открытии.
/// </para>
/// </remarks>
public sealed class ConfigModel : ObservableObject
{
    /// <summary>Значение по умолчанию: как часто проверяются узлы.</summary>
    public const double DefaultPingIntervalSeconds = 10;

    /// <summary>Значение по умолчанию: сколько ждём ответа узла.</summary>
    public const double DefaultPingTimeoutSeconds = 3;

    /// <summary>Значение по умолчанию: с какого отклика узел считается «медленным».</summary>
    public const double DefaultPingDegradedThresholdMs = 200;

    /// <summary>Значение по умолчанию: как часто опрашивать загрузку узлов.</summary>
    /// <remarks>
    /// Двадцать секунд — компромисс: загрузка меняется медленнее отклика, а каждое измерение
    /// это SSH-команда на узел, и частить незачем.
    /// </remarks>
    public const double DefaultResourceIntervalSeconds = 20;

    /// <summary>Единственный экземпляр настроек.</summary>
    public static ConfigModel Instance { get; } = new();

    private ConfigModel()
    {
    }

    /// <summary>Как часто проверяются узлы.</summary>
    /// <remarks>
    /// В атрибутах лежат ключи файлов языка, а не текст: конвертеры формы переводят их
    /// при отрисовке, поэтому смена языка обновляет подписи без перезапуска.
    /// </remarks>
    [DisplayName("Config.Ping.Interval.Title")]
    [Description("Config.Ping.Interval.Description")]
    public double PingIntervalSeconds
    {
        get;
        set => SetProperty(ref field, value);
    } = DefaultPingIntervalSeconds;

    /// <summary>Сколько ждём ответа, прежде чем считать узел недоступным.</summary>
    [DisplayName("Config.Ping.Timeout.Title")]
    [Description("Config.Ping.Timeout.Description")]
    public double PingTimeoutSeconds
    {
        get;
        set => SetProperty(ref field, value);
    } = DefaultPingTimeoutSeconds;

    /// <summary>
    /// Отклик медленнее этого значения считается <c>Degraded</c>: узел жив, но линия плохая.
    /// </summary>
    [DisplayName("Config.Ping.Degraded.Title")]
    [Description("Config.Ping.Degraded.Description")]
    public double PingDegradedThresholdMs
    {
        get;
        set => SetProperty(ref field, value);
    } = DefaultPingDegradedThresholdMs;

    /// <summary>
    /// Собирать ли загрузку узлов: процессор, память и диск.
    /// </summary>
    /// <remarks>
    /// По умолчанию выключено: замер ходит на узел по SSH, а это заметно дороже простого
    /// TCP-отклика, и нужно оно не всем. Включается галочкой в настройках.
    /// </remarks>
    [DisplayName("Config.Resource.Enabled.Title")]
    [Description("Config.Resource.Enabled.Description")]
    public bool ResourceMonitoringEnabled
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>Как часто опрашивать загрузку узлов.</summary>
    [DisplayName("Config.Resource.Interval.Title")]
    [Description("Config.Resource.Interval.Description")]
    public double ResourceIntervalSeconds
    {
        get;
        set => SetProperty(ref field, value);
    } = DefaultResourceIntervalSeconds;

    /// <summary>Интервал опроса как время — то, чем пользуется опрос узлов.</summary>
    /// <remarks>
    /// Производное от <see cref="PingIntervalSeconds"/>: вводят секунды, а код работает
    /// с <see cref="TimeSpan"/>. Отдельного поля нет, поэтому рассинхрона быть не может.
    /// </remarks>
    [JsonIgnore]
    public TimeSpan PingInterval => TimeSpan.FromSeconds(PingIntervalSeconds);

    /// <summary>Таймаут ответа как время.</summary>
    [JsonIgnore]
    public TimeSpan PingTimeout => TimeSpan.FromSeconds(PingTimeoutSeconds);

    /// <summary>Порог медленного ответа как время.</summary>
    [JsonIgnore]
    public TimeSpan PingDegradedThreshold => TimeSpan.FromMilliseconds(PingDegradedThresholdMs);

    /// <summary>Интервал опроса загрузки как время.</summary>
    [JsonIgnore]
    public TimeSpan ResourceInterval => TimeSpan.FromSeconds(ResourceIntervalSeconds);

    /// <summary>
    /// Снимок значений — им «Отмена» в окне настроек возвращает всё как было.
    /// </summary>
    public Snapshot Capture() => new(
        PingIntervalSeconds,
        PingTimeoutSeconds,
        PingDegradedThresholdMs,
        ResourceMonitoringEnabled,
        ResourceIntervalSeconds);

    /// <summary>Возвращает значения из снимка.</summary>
    public void Restore(Snapshot snapshot)
    {
        PingIntervalSeconds = snapshot.PingIntervalSeconds;
        PingTimeoutSeconds = snapshot.PingTimeoutSeconds;
        PingDegradedThresholdMs = snapshot.PingDegradedThresholdMs;
        ResourceMonitoringEnabled = snapshot.ResourceMonitoringEnabled;
        ResourceIntervalSeconds = snapshot.ResourceIntervalSeconds;
    }

    /// <summary>Значения настроек в том виде, в котором их вводит человек.</summary>
    public readonly record struct Snapshot(
        double PingIntervalSeconds,
        double PingTimeoutSeconds,
        double PingDegradedThresholdMs,
        bool ResourceMonitoringEnabled,
        double ResourceIntervalSeconds);
}
