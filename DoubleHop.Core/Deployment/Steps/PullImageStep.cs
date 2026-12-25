using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Models;
using DoubleHop.Core.Ssh;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

/// <summary>
/// Скачивает готовый образ на узел, если его там ещё нет.
/// </summary>
/// <remarks>
/// <para>
/// Шаг для образов, которые публикуются в реестре и не собираются на узле. Сейчас это
/// <c>amneziavpn/amneziawg-go</c>: в нём и демон, и утилиты <c>awg-quick</c>, поэтому
/// туннель поднимается прямо на нём, без репозиториев и сборки.
/// </para>
/// <para>
/// Идемпотентность простая и намеренно грубая: образ уже на узле — ничего не делаем.
/// Сверять digest с реестром перед каждым прогоном дороже самой задачи, а обновление образа
/// делается удалением его на узле (или отдельным шагом, когда понадобится).
/// </para>
/// </remarks>
public sealed class PullImageStep : AbstractPipeStep
{
    private readonly VpsViewModels _node;
    private readonly ISshSessions _sessions;
    private readonly PullImageStepOptions _options;

    public PullImageStep(VpsViewModels node, ISshSessions sessions, PullImageStepOptions? options = null)
    {
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new PullImageStepOptions();
    }

    public override string Title => Localizer.F("Steps.PullImage.Title", ("node", _node.Title));

    /// <summary>Тег, который нужен на узле.</summary>
    public string Image => _options.Image;

    /// <summary>Скачивали ли образ сейчас (false — уже был).</summary>
    public bool Pulled { get; private set; }

    public string? Result { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var session = await Task.Run(() => _sessions.Session(_node), cancellationToken).ConfigureAwait(false);

        if (await ExistsAsync(session, cancellationToken).ConfigureAwait(false))
        {
            Result = Localizer.F("Steps.PullImage.AlreadyPresent", ("image", _options.Image));
            return;
        }

        // Скачивание идёт с реестра: ошибки сети и «pull access denied» отдаём как есть,
        // с подсказкой из RemoteProblem.
        await RunAsync(session, PullCommand, _options.PullTimeout,
            Localizer.F("Steps.PullImage.PullFailed", ("image", _options.Image)), cancellationToken).ConfigureAwait(false);

        Pulled = true;

        // Проверяем факт, а не код возврата: docker pull может «успешно» ничего не привезти.
        if (!await ExistsAsync(session, cancellationToken).ConfigureAwait(false))
        {
            throw new DeploymentException(
                Localizer.F("Steps.PullImage.MissingAfterPull",
                    ("node", _node.Title), ("image", _options.Image)));
        }

        Result = Localizer.F("Steps.PullImage.Pulled", ("image", _options.Image));
    }

    /// <summary>Команда скачивания.</summary>
    private string PullCommand => $"docker pull {RemotePath.Quote(_options.Image)}";

    /// <summary>Есть ли образ на узле.</summary>
    private async Task<bool> ExistsAsync(IRemoteSession session, CancellationToken cancellationToken)
    {
        var command = $"docker image inspect -f '{{{{.Id}}}}' {RemotePath.Quote(_options.Image)} 2>/dev/null";

        var result = await Task
            .Run(() => session.Run(command, _options.CommandTimeout), cancellationToken)
            .ConfigureAwait(false);

        return !string.IsNullOrWhiteSpace(result.TrimmedOutput);
    }

    private async Task RunAsync(
        IRemoteSession session,
        string command,
        TimeSpan timeout,
        string failure,
        CancellationToken cancellationToken)
    {
        var result = await Task.Run(() => session.Run(command, timeout), cancellationToken).ConfigureAwait(false);

        if (result.Success)
            return;

        throw new DeploymentException(RemoteProblem.Describe(failure, _node.Title, result));
    }
}
