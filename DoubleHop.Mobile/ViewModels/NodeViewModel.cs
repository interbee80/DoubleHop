using System.Collections.ObjectModel;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Localization;
using DoubleHop.Core.Models;
using DoubleHop.Core.Monitoring;
using DoubleHop.Core.Mvvm;
using DoubleHop.Mobile.Services;

namespace DoubleHop.Mobile.ViewModels;

/// <summary>
/// Экран узла: загрузка и сервисы, развёрнутые на нём, с их состоянием.
/// </summary>
/// <remarks>
/// <para>
/// Что именно развёрнуто на узле, решает ядро (<see cref="NodeDeployment"/>), а состояние
/// контейнеров приносит <see cref="NodeProbe"/> одной SSH-командой вместе с загрузкой.
/// Здесь — только показ: экран не знает ни одного протокола и ни одной docker-команды.
/// </para>
/// <para>
/// Опрос идёт по кнопке, а не по таймеру: узел открывают на несколько секунд, чтобы
/// посмотреть состояние, а живой таймер здесь тратил бы батарею и держал SSH-соединение.
/// Список узлов продолжает опрашиваться сам — он и есть «пульт».
/// </para>
/// </remarks>
public sealed class NodeViewModel : ObservableObject
{
    private readonly ProjectSession _session;
    private readonly NodeProbe _probe;

    private VpsViewModels? _node;
    private bool _busy;
    private string _status = "";
    private string _problem = "";

    /// <param name="session">Открытый проект: из него берётся узел.</param>
    /// <param name="probe">
    /// Опрос узла. Приходит из DI как синглтон: база прошлых замеров живёт в нём, и от неё
    /// зависит показ загрузки процессора. Новый экземпляр на каждый переход означал бы,
    /// что CPU не показывается никогда — её считают по приращению счётчиков между замерами.
    /// </param>
    public NodeViewModel(ProjectSession session, NodeProbe probe)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(probe);

        _session = session;
        _probe = probe;
    }

    /// <summary>Строки сервисов и туннелей узла.</summary>
    public ObservableCollection<WorkloadRow> Workloads { get; } = [];

    /// <summary>Заголовок экрана: имя узла.</summary>
    public string Title
    {
        get => _node is { } node && !string.IsNullOrWhiteSpace(node.Title) ? node.Title : "";
        private set => OnPropertyChanged();
    }

    /// <summary>Адрес узла под заголовком.</summary>
    public string Address => _node?.ClientAddress ?? "";

    /// <summary>Строка загрузки: «CPU 12% · RAM 45% · HDD 61%»; пусто — ещё не замеряли.</summary>
    public string Load
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    /// <summary>Почему узел не опрошен; пусто — всё в порядке.</summary>
    public string Problem
    {
        get => _problem;
        private set
        {
            if (SetProperty(ref _problem, value))
                OnPropertyChanged(nameof(HasProblem));
        }
    }

    /// <summary>Есть ли проблема, которую надо показать.</summary>
    public bool HasProblem => !string.IsNullOrEmpty(Problem);

    /// <summary>Идёт опрос: кнопка обновления на это время недоступна.</summary>
    public bool IsBusy
    {
        get => _busy;
        private set
        {
            if (SetProperty(ref _busy, value))
                OnPropertyChanged(nameof(IsNotBusy));
        }
    }

    /// <summary>Обратное к <see cref="IsBusy"/>: разметка связывается с одним свойством.</summary>
    public bool IsNotBusy => !IsBusy;

    /// <summary>Сервисов и туннелей на узле нет — показывается подсказка.</summary>
    public bool IsEmpty => Workloads.Count == 0;

    /// <summary>Обратное к <see cref="IsEmpty"/>.</summary>
    public bool IsNotEmpty => !IsEmpty;

    /// <summary>Подписи, которые разметка не может вычислить сама.</summary>
    public string RefreshText { get; } = Localizer.T("Mobile.Node.Refresh");

    /// <summary>Что показать, если на узле ничего не развёрнуто.</summary>
    public string EmptyText { get; } = Localizer.T("Mobile.Node.Empty");

    /// <summary>
    /// Открывает узел и сразу его опрашивает.
    /// </summary>
    /// <param name="nodeId">Идентификатор узла из строки списка.</param>
    public async Task OpenAsync(Guid nodeId)
    {
        _node = _session.Find(nodeId);

        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Address));

        // Сервисы показываются сразу, ещё до SSH: список известен из проекта, и ждать
        // соединения, чтобы увидеть «что здесь развёрнуто», незачем.
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            Workloads.Clear();

            foreach (var workload in NodeDeployment.For(_session.Project, _node))
                Workloads.Add(new WorkloadRow(workload));

            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(IsNotEmpty));
        });

        await RefreshAsync();
    }

    /// <summary>Один опрос узла: загрузка и состояние контейнеров.</summary>
    public async Task RefreshAsync()
    {
        if (_node is not { } node || IsBusy)
            return;

        IsBusy = true;

        try
        {
            var workloads = Workloads.Select(row => row.Workload).ToArray();

            // SSH блокирующий: уносим его с потока интерфейса, иначе экран замрёт на время
            // подключения и ожидания команды.
            var snapshot = await Task.Run(() => _probe.Measure(node, workloads)).ConfigureAwait(false);

            await MainThread.InvokeOnMainThreadAsync(() => Apply(snapshot, node));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Показывает причину сбоя, случившегося в обработчике страницы.
    /// </summary>
    /// <remarks>
    /// Обработчики — <c>async void</c>, откуда исключение возвращать некуда. Вместо падения
    /// процесса причина появляется на экране: пользователь хотя бы видит, что произошло.
    /// </remarks>
    public void Report(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        Problem = exception.Message;
    }

    /// <summary>Переносит снимок в строки и в подписи экрана.</summary>
    private void Apply(NodeSnapshot snapshot, VpsViewModels node)
    {
        Problem = snapshot.Problem;

        Load = snapshot.Resources is { } resources
            ? Localizer.F(
                "Mobile.Node.Load",
                ("cpu", resources.CpuPercent is { } cpu ? Percent(cpu) : "—"),
                ("ram", Percent(resources.MemoryUsedPercent)),
                ("disk", Percent(resources.DiskUsedPercent)))
            : "";

        foreach (var row in Workloads)
        {
            row.Apply(snapshot.Containers.TryGetValue(row.Workload.Container, out var report)
                ? report
                : ContainerReport.Unknown(row.Workload.Container));
        }

        // Замер не удался — возможно, узел перезагрузился, и счётчики /proc/stat начались
        // заново. Базу лучше забыть, чтобы не считать приращение через перезагрузку.
        if (!snapshot.Reachable)
            _probe.Forget(node);
    }

    private static string Percent(double value) => NodeResources.Format(value);
}

/// <summary>Сервис или туннель в списке узла: что это и в каком оно состоянии.</summary>
public sealed class WorkloadRow : ObservableObject
{
    private ContainerHealth _health = ContainerHealth.Unknown;
    private string _detail = "";

    public WorkloadRow(NodeWorkload workload) => Workload = workload;

    /// <summary>Что именно развёрнуто: имя, контейнер, порт.</summary>
    public NodeWorkload Workload { get; }

    /// <summary>Название сервиса или интерфейса туннеля.</summary>
    public string Title => Workload.Title;

    /// <summary>Подпись под названием: протокол и порт.</summary>
    /// <remarks>
    /// У туннеля порт есть только на стороне B, поэтому строка собирается из того, что
    /// действительно известно, а не из шаблона с пустыми местами.
    /// </remarks>
    public string Subtitle
    {
        get
        {
            var protocol = Workload.Protocol == ProtocolType.Tunnel
                ? Localizer.T("Mobile.Node.Tunnel")
                : Workload.Protocol.ToString();

            return Workload.EntryPort == 0
                ? protocol
                : Localizer.F("Mobile.Node.Port", ("port", Workload.EntryPort)) + " · " + protocol;
        }
    }

    /// <summary>Состояние контейнера.</summary>
    public ContainerHealth Health => _health;

    /// <summary>Подпись состояния для человека.</summary>
    /// <remarks>
    /// Выключенный в проекте сервис не разворачивают, поэтому «не развёрнут» для него — норма,
    /// а не поломка: подпись говорит об этом прямо, чтобы красный цвет не пугал зря.
    /// </remarks>
    public string StateText
    {
        get
        {
            if (IsDisabled && _health is ContainerHealth.Missing or ContainerHealth.Unknown)
                return Localizer.T("Mobile.Node.Disabled");

            return Localizer.T(_health switch
            {
                ContainerHealth.Running => "Mobile.Service.State.Running",
                ContainerHealth.Stopped => "Mobile.Service.State.Stopped",
                ContainerHealth.Missing => "Mobile.Service.State.Missing",
                _ => "Mobile.Service.State.Unknown",
            });
        }
    }

    /// <summary>Цвет состояния: зелёный, красный, жёлтый, серый.</summary>
    /// <remarks>
    /// Цвет задаётся здесь, а не в разметке: три состояния должны выглядеть одинаково
    /// во всех шаблонах, и одно место проще держать согласованным. Выключенный сервис
    /// рисуется серым: его отсутствие — ожидаемое, а не тревожное.
    /// </remarks>
    public Color StateColor
    {
        get
        {
            if (IsDisabled)
                return Color.FromArgb("#8A93A6");

            return _health switch
            {
                ContainerHealth.Running => Color.FromArgb("#2E9E5B"),
                ContainerHealth.Stopped => Color.FromArgb("#D14343"),
                ContainerHealth.Missing => Color.FromArgb("#C08A2E"),
                _ => Color.FromArgb("#8A93A6"),
            };
        }
    }

    /// <summary>Сервис выключен в проекте: контейнера быть не должно, и это не поломка.</summary>
    public bool IsDisabled => !Workload.IsEnabled;

    /// <summary>Можно открыть карточку: у туннеля карточки сервиса нет.</summary>
    public bool HasCard => Workload.ServiceId is not null;

    /// <summary>Идентификатор сервиса для карточки; <c>null</c> у туннеля.</summary>
    public Guid? ServiceId => Workload.ServiceId;

    /// <summary>Применяет состояние контейнера и обновляет привязки строки.</summary>
    public void Apply(ContainerReport report)
    {
        _health = report.Health;
        _detail = report.Detail;

        OnPropertyChanged(nameof(Health));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(StateColor));
        OnPropertyChanged(nameof(IsDisabled));
    }
}
