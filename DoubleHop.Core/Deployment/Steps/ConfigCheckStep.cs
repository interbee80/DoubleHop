using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Validation;
using DoubleHop.Core.Models;
using DoubleHop.Core.Services;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

/// <summary>
/// Проверяет конфигурацию проекта целиком — до того, как пайп начнёт ходить по узлам.
/// </summary>
/// <remarks>
/// <para>
/// Шаг ничего не делает на серверах и не открывает соединений: он смотрит только модель.
/// Смысл — остановить прогон сразу, если в конфигурации противоречие, а не выяснять это
/// на середине разворачивания, когда часть работы уже сделана.
/// </para>
/// <para>
/// Проблемы не обрывают проверку на первой: шаг собирает все и показывает списком, чтобы
/// не бегать за ними по одной. Набор правил живёт в <see cref="ConfigValidator"/> и
/// пополняется там же.
/// </para>
/// </remarks>
public sealed class ConfigCheckStep : AbstractPipeStep
{
    private readonly ProjectViewModel _project;

    public ConfigCheckStep(ProjectViewModel project)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
    }

    public override string Title => Localizer.T("Steps.ConfigCheck.Title");

    /// <summary>Найденные проблемы; пусто — конфигурация сходится.</summary>
    public IReadOnlyList<ConfigProblem> Problems { get; private set; } = [];

    /// <summary>Что проверено — для карточки шага.</summary>
    public string? Result { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    protected override Task RunStepPipe(CancellationToken cancellationToken)
    {
        Problems = ConfigValidator.Validate(_project).Concat(ServiceProblems()).ToArray();

        var tunnels = _project.Tunnels.Count(tunnel => tunnel.On);
        var services = _project.Services.Count(service => service.On);
        var ports = ConfigValidator.CollectPorts(_project).Count;

        Result = Localizer.F("Steps.ConfigCheck.Result",
            ("tunnels", tunnels), ("services", services), ("ports", ports));

        if (Problems.Count == 0)
            return Task.CompletedTask;

        throw new DeploymentException(
            Localizer.F("Steps.ConfigCheck.NotValid", ("count", Problems.Count)) + Environment.NewLine +
            string.Join(Environment.NewLine, Problems.Select(problem => "• " + problem)));
    }

    /// <summary>
    /// Проблемы, которые видит сборщик конфига конкретного сервиса.
    /// </summary>
    /// <remarks>
    /// Правила сервисов живут в их сборщиках: там же, где из модели собирается конфиг,
    /// поэтому проверка и генерация не могут разойтись. Какой валидатор у протокола,
    /// знает реестр (<see cref="ServiceKinds"/>); этот шаг только переводит результат
    /// в общий вид <see cref="ConfigProblem"/>.
    /// </remarks>
    private IEnumerable<ConfigProblem> ServiceProblems()
    {
        foreach (var service in _project.Services.Where(service => service.On))
        {
            var subject = Localizer.F("Issue.Subject.Service", ("title", service.Title));

            if (!ServiceKinds.TryGet(service.Protocol, out var kind))
            {
                yield return new ConfigProblem(
                    Localizer.F("Steps.ConfigCheck.ProtocolUnregistered", ("protocol", service.Protocol)), subject);
                continue;
            }

            foreach (var problem in kind.Validate(service))
                yield return new ConfigProblem(problem, subject);
        }
    }
}
