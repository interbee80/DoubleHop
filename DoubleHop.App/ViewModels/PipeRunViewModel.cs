using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;
using DoubleHop.Core.Deployment;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Deployment.Steps;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Models;
using DoubleHop.Core.Mvvm;
using DoubleHop.Core.Localization;

namespace DoubleHop.App.ViewModels;

/// <summary>
/// Прогон пайпа из окна: держит граф шагов, кнопки «Запустить»/«Остановить» и сводку.
/// </summary>
/// <remarks>
/// <para>
/// Граф проверок собирается <see cref="PipeBuilder.BuildCheckPipe"/> из узлов проекта.
/// Шаги создаются в конструкторе, то есть на UI-потоке: так они захватывают контекст
/// диспетчера и их статусы приходят в привязки на правильном потоке.
/// </para>
/// <para>
/// Своё состояние (идёт ли прогон, итог, ошибка) модель меняет только через диспетчер:
/// прогон идёт в фоне, а кнопки читают команды из своих привязок, и запись из чужого
/// потока роняет их с «владельцем объекта является другой поток».
/// </para>
/// <para>
/// «Остановить» не только отменяет токен, но и рвёт SSH-соединения: блокирующая команда
/// SSH.NET иначе доработает до своего таймаута, и окно будет выглядеть зависшим.
/// </para>
/// </remarks>
public sealed class PipeRunViewModel : ObservableObject
{
    private readonly ProjectViewModel _project;
    private readonly SshSessions _sessions;
    private readonly StartPipe _root;
    private readonly RelayCommand _startCommand;
    private readonly RelayCommand _stopCommand;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    private CancellationTokenSource? _cancellation;
    private PipeStepStatus _result = PipeStepStatus.Wait;
    private string? _error;
    private string? _failureText;

    public PipeRunViewModel(
        ProjectViewModel project,
        DeploymentOptions? options = null,
        SshSessionsOptions? sshOptions = null)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _options = options ?? new DeploymentOptions();
        _containerResetOptions = _options.ContainerReset;

        // Подключение меряем тем же таймаутом, что и «жив ли узел» на полотне, а командам
        // даём минуты: установка docker идёт через apt/dnf и не укладывается в секунды.
        _sessions = new SshSessions(sshOptions ?? new SshSessionsOptions(
            ConfigModel.Instance.PingTimeout,
            TimeSpan.FromMinutes(2)));

        _root = new PipeBuilder().BuildDeploymentPipe(project, _sessions, _options);
        Steps = Flatten(_root);

        _startCommand = new RelayCommand(Start, () => !IsRunning);
        _stopCommand = new RelayCommand(Stop, () => IsRunning);

        // Статусы шагов меняются в фоне, поэтому сводку пересчитываем на UI-потоке.
        foreach (var step in Steps)
            step.PropertyChanged += (_, _) => OnUi(() => OnPropertyChanged(nameof(Summary)));
    }

    /// <summary>Настройки развёртывания: из них строится граф шагов.</summary>
    private readonly DeploymentOptions _options;

    /// <summary>Настройки сброса контейнеров: из них берётся, что именно будет удалено.</summary>
    private readonly ContainerResetStepOptions _containerResetOptions;

    /// <summary>
    /// Подтверждение запуска. null — спросить не у кого (тесты, автоматический прогон).
    /// </summary>
    /// <remarks>
    /// Пайп начинается с удаления контейнеров на серверах, и это единственный шаг, который
    /// сносит уже работающее. Спрашиваем до старта, а не после: отменить удалённое нельзя.
    /// </remarks>
    public Func<string, bool>? Confirm { get; set; }

    /// <summary>Текст предупреждения: что и на каких узлах будет удалено.</summary>
    public string ConfirmText
    {
        get
        {
            var nodes = string.Join(Environment.NewLine,
                _project.Vps.Select(node => "  • " + node.Title));

            var scope = string.IsNullOrWhiteSpace(_containerResetOptions.Prefix)
                ? Localizer.T("Pipe.Reset.AllContainers")
                : Localizer.F("Pipe.Reset.Prefix", ("prefix", _containerResetOptions.Prefix));

            return Localizer.F("Pipe.Confirm.Message", ("scope", scope), ("nodes", nodes));
        }
    }

    /// <summary>Шаги в порядке обхода графа от корня — ровно то, что показываем в списке.</summary>
    public IReadOnlyList<AbstractPipeStep> Steps { get; }

    /// <summary>Заголовок окна: с чем работаем.</summary>
    public string Header => Localizer.F("Pipe.Header",
        ("project", _project.Name), ("nodes", _project.Vps.Length), ("checks", Steps.Count));

    public ICommand StartCommand => _startCommand;

    public ICommand StopCommand => _stopCommand;

    /// <summary>Идёт ли прогон прямо сейчас.</summary>
    public bool IsRunning
    {
        get;
        private set
        {
            if (!SetProperty(ref field, value))
                return;

            _startCommand.RaiseCanExecuteChanged();
            _stopCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(Summary));
        }
    }

    /// <summary>Итог последнего прогона: худший статус графа.</summary>
    public PipeStepStatus Result
    {
        get => _result;

        private set
        {
            if (SetProperty(ref _result, value))
                OnPropertyChanged(nameof(Summary));
        }
    }

    /// <summary>Ошибка самого прогона (не шага): например «пайп уже выполняется».</summary>
    public string? Error
    {
        get => _error;

        private set
        {
            if (SetProperty(ref _error, value))
                OnPropertyChanged(nameof(Summary));
        }
    }

    /// <summary>
    /// Описание падения: что именно не получилось и на каком шаге.
    /// </summary>
    /// <remarks>
    /// Сводка показывает только счётчики, а разбираться приходится по причинам: здесь они
    /// собраны в одном месте — по одной строке на шаг, который не дошёл до успеха.
    /// null — прогон прошёл целиком (или ещё не запускался).
    /// </remarks>
    public string? FailureText
    {
        get => _failureText;

        private set
        {
            if (SetProperty(ref _failureText, value))
            {
                OnPropertyChanged(nameof(HasFailure));
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    /// <summary>Есть ли о чём сообщить: окно показывает блок падения только при true.</summary>
    public bool HasFailure => !string.IsNullOrWhiteSpace(FailureText);

    /// <summary>Строка состояния под списком шагов.</summary>
    public string Summary
    {
        get
        {
            if (IsRunning)
            {
                var running = Steps.Count(step => step.Status == PipeStepStatus.Running);
                var done = Steps.Count(step => IsTerminal(step.Status));
                return Localizer.F("Pipe.State.Running",
                    ("done", done), ("total", Steps.Count), ("running", running));
            }

            if (Error is { Length: > 0 } error)
                return Localizer.F("Pipe.State.NotStarted", ("error", error));

            if (Steps.All(step => step.Status == PipeStepStatus.Wait))
            {
                return Steps.Count == 0
                    ? Localizer.T("Pipe.State.NoNodes")
                    : Localizer.F("Pipe.State.Ready", ("steps", Steps.Count));
            }

            var failed = Steps.Count(step => step.Status == PipeStepStatus.Error);
            var skipped = Steps.Count(step => step.Status == PipeStepStatus.Lorn);
            var complete = Steps.Count(step => step.Status == PipeStepStatus.Complete);

            var parts = new List<string>
            {
                Localizer.F("Pipe.Result.Done", ("complete", complete), ("total", Steps.Count)),
            };

            if (failed > 0)
                parts.Add(Localizer.F("Pipe.Result.Errors", ("failed", failed)));

            if (skipped > 0)
                parts.Add(Localizer.F("Pipe.Result.Skipped", ("skipped", skipped)));

            return string.Join(", ", parts);
        }
    }

    /// <summary>Запускает граф и ждёт его конца.</summary>
    /// <remarks>
    /// Перед стартом спрашиваем подтверждение: первым же шагом пайп удаляет контейнеры
    /// на узлах, и вернуть их обратно нельзя — только развернуть заново.
    /// </remarks>
    public async void Start()
    {
        if (IsRunning)
            return;

        if (Confirm is { } confirm && !confirm(ConfirmText))
            return;

        SetUiState(() =>
        {
            Error = null;
            FailureText = null;
            Result = PipeStepStatus.Wait;
            IsRunning = true;
        });

        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;

        try
        {
            // ConfigureAwait(false): сам прогон живёт в фоне, а состояние окна обновляем
            // через диспетчер — иначе кнопки уронили бы «обращением из другого потока».
            var result = await _root.RunPipe(cancellation.Token).ConfigureAwait(false);
            SetUiState(() => Result = result);
        }
        catch (Exception exception)
        {
            SetUiState(() => Error = exception.Message);
        }
        finally
        {
            cancellation.Dispose();

            if (ReferenceEquals(_cancellation, cancellation))
                _cancellation = null;

            SetUiState(() =>
            {
                IsRunning = false;
                FailureText = DescribeFailure();
            });
        }
    }

    /// <summary>
    /// Собирает описание падения: по строке на каждый шаг, который не дошёл до успеха.
    /// </summary>
    /// <remarks>
    /// Причины берутся из <see cref="AbstractPipeStep.Detail"/>: там уже лежит либо текст
    /// исключения шага, либо пояснение «не выполнено: предыдущий шаг завершился ошибкой».
    /// Слишком длинные сообщения обрезаются — это подсказка для человека, а не лог.
    /// </remarks>
    private string? DescribeFailure()
    {
        if (Error is { Length: > 0 } error)
            return Shorten(error, DetailLimit);

        var broken = Steps
            .Where(step => step.Status is PipeStepStatus.Error or PipeStepStatus.Canceled or PipeStepStatus.Lorn)
            .ToArray();

        if (broken.Length == 0)
            return null;

        var lines = broken
            .Select(step => $"{step.Title}: {Shorten(step.Detail ?? step.Status.ToString(), DetailLimit)}")
            .ToList();

        var errors = broken.Count(step => step.Status == PipeStepStatus.Error);
        var skipped = broken.Count(step => step.Status == PipeStepStatus.Lorn);
        var cancelled = broken.Count(step => step.Status == PipeStepStatus.Canceled);

        var header = new List<string>();

        if (errors > 0)
            header.Add(Localizer.F("Pipe.Result.Errors", ("failed", errors)));

        if (skipped > 0)
            header.Add(Localizer.F("Pipe.Result.Skipped", ("skipped", skipped)));

        if (cancelled > 0)
            header.Add(Localizer.F("Pipe.Result.Cancelled", ("cancelled", cancelled)));

        return Localizer.F("Pipe.Result.Failed", ("reasons", string.Join(", ", header))) +
               Environment.NewLine + string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// Обрезает длинный текст, оставляя начало: по нему обычно и понятно, что случилось.
    /// </summary>
    /// <remarks>
    /// Предел щедрый: описание падения выделяют и копируют целиком, поэтому режем только
    /// заведомо аномальные сообщения (многострочный вывод ssh внутри исключения), а не
    /// обычные ошибки ssh и docker.
    /// </remarks>
    private static string Shorten(string text, int limit)
    {
        var single = text.Replace(Environment.NewLine, " ").Trim();
        return single.Length <= limit ? single : single[..limit] + "…";
    }

    /// <summary>Предел длины одной причины в описании падения.</summary>
    private const int DetailLimit = 1500;

    /// <summary>Останавливает прогон: отмена токена и разрыв соединений.</summary>
    public void Stop()
    {
        try
        {
            _cancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Прогон уже закончился — отменять нечего.
        }

        _sessions.AbortAll();
    }

    /// <summary>Выполняет действие на UI-потоке: состояние окна читают привязки.</summary>
    private void SetUiState(Action action) => OnUi(action);

    private void OnUi(Action action)
    {
        if (_dispatcher.CheckAccess())
            action();
        else
            _dispatcher.InvokeAsync(action);
    }

    /// <summary>Шаги графа в порядке обхода от корня.</summary>
    private static AbstractPipeStep[] Flatten(AbstractPipeStep root)
    {
        var ordered = new List<AbstractPipeStep>();
        var visited = new HashSet<AbstractPipeStep>();
        var queue = new Queue<AbstractPipeStep>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var step = queue.Dequeue();
            if (!visited.Add(step))
                continue;

            ordered.Add(step);

            foreach (var child in step.GetDependentSteps())
                queue.Enqueue(child);
        }

        return ordered.ToArray();
    }

    private static bool IsTerminal(PipeStepStatus status) =>
        status is PipeStepStatus.Complete or PipeStepStatus.Canceled
            or PipeStepStatus.Error or PipeStepStatus.Lorn;
}
