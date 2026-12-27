using System.Collections.ObjectModel;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Localization;
using DoubleHop.Core.Models;
using DoubleHop.Core.Monitoring;
using DoubleHop.Core.Mvvm;
using DoubleHop.Mobile.Services;

namespace DoubleHop.Mobile.ViewModels;

/// <summary>
/// Экран узлов: список с загрузкой, обновляемой по таймеру.
/// </summary>
/// <remarks>
/// <para>
/// Проект берётся из того же хранилища, что у настольного приложения, только каталог другой —
/// <see cref="FileSystem.AppDataDirectory"/>. Готового проекта на телефоне нет: его присылают
/// файлом и открывают через <see cref="ProjectImporter"/>, после чего он живёт в рабочем
/// каталоге приложения. На телефоне проект не редактируется — это пульт наблюдения.
/// </para>
/// <para>
/// Список опрашивает только загрузку (<see cref="NodeMonitor"/> → <see cref="ResourcePoller"/>):
/// состояние контейнеров здесь не показывается, а <c>docker inspect</c> на каждом круге был бы
/// лишней работой на узле и лишним расходом батареи. Подробности — на экране узла, где опрос
/// идёт по кнопке.
/// </para>
/// <para>
/// Пароли, закрытые настольной машиной, здесь не раскрываются: <see cref="ProjectCredentials"/>
/// называет такие узлы, а экран просит пароль и перезакрывает его Keystore-ом устройства.
/// </para>
/// </remarks>
public sealed class NodesViewModel : ObservableObject, IAsyncDisposable
{
    private readonly NodeMonitor _monitor;
    private readonly ProjectSession _session;
    private readonly ProjectImporter _importer;

    private string _status = "";
    private string _notice = "";
    private bool _busy;

    public NodesViewModel(
        ProjectSession session,
        NodeMonitor? monitor = null,
        ProjectImporter? importer = null)
    {
        _session = session;
        _importer = importer ?? new ProjectImporter(session);
        _monitor = monitor ?? new NodeMonitor();

        Title = Localizer.T("Mobile.Nodes.Title");
        EmptyText = Localizer.T("Mobile.Nodes.Empty");
        NoDataText = Localizer.T("Mobile.Nodes.NoData");
        ImportText = Localizer.T("Mobile.Nodes.Import");
    }

    /// <summary>Заголовок экрана.</summary>
    public string Title { get; }

    /// <summary>Что показать, если проекта нет.</summary>
    public string EmptyText { get; }

    /// <summary>Подпись вместо метрик, пока замер не сделан.</summary>
    public string NoDataText { get; }

    /// <summary>Подпись кнопки импорта проекта.</summary>
    public string ImportText { get; }

    /// <summary>Строки списка узлов.</summary>
    public ObservableCollection<NodeRow> Nodes { get; } = [];

    /// <summary>Узлы, которым нужен ввод пароля на этом устройстве.</summary>
    public ObservableCollection<CredentialRow> Credentials { get; } = [];

    /// <summary>Есть ли что показывать: без узлов экран показывает подсказку.</summary>
    public bool HasNodes => Nodes.Count > 0;

    /// <summary>Обратное к <see cref="HasNodes"/>: разметке проще привязаться к одному свойству.</summary>
    public bool HasNoNodes => !HasNodes;

    /// <summary>Нужен ли ввод пароля хотя бы одному узлу.</summary>
    public bool NeedsCredentials => Credentials.Count > 0;

    /// <summary>Строка состояния: сколько узлов, когда был последний замер.</summary>
    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    /// <summary>Сообщение о последней неудаче импорта или ввода пароля; пусто — всё хорошо.</summary>
    public string Notice
    {
        get => _notice;
        private set
        {
            if (SetProperty(ref _notice, value))
                OnPropertyChanged(nameof(HasNotice));
        }
    }

    /// <summary>Есть ли что показать из <see cref="Notice"/>.</summary>
    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    /// <summary>Идёт работа с файлом: кнопка импорта на это время недоступна.</summary>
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

    /// <summary>Читает проект и запускает опрос.</summary>
    /// <remarks>
    /// Проект перечитывается с диска при каждом появлении экрана: так правки, сделанные
    /// при следующем импорте, видны без перезапуска приложения.
    /// </remarks>
    public async Task OpenAsync()
    {
        Notice = "";

        await LoadProjectAsync().ConfigureAwait(false);

        _monitor.Start(() => Nodes.Select(row => row.Node).ToArray(), PublishAsync);
    }

    /// <summary>Останавливает опрос — экран закрыли или приложение свернули.</summary>
    public async Task StopAsync()
    {
        await _monitor.StopAsync().ConfigureAwait(false);
        await RefreshStatusAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Просит пользователя выбрать файл проекта и открывает его.
    /// </summary>
    /// <remarks>
    /// Опрос на время импорта останавливается: список узлов будет заменён целиком, и старый
    /// цикл иначе продолжал бы замерять узлы прошлого проекта.
    /// </remarks>
    public async Task ImportAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;

        try
        {
            // Диалог и чтение файла — на потоке интерфейса: FilePicker этого требует,
            // а копирование мелкое (десятки КБ) и не заметно пользователю.
            var result = await _importer.PickAsync();

            // null — диалог закрыли: это не ошибка, ничего не сообщаем.
            if (result is null)
                return;

            if (!result.Success)
            {
                Notice = result.Problem;
                return;
            }

            await _monitor.StopAsync();
            await LoadProjectAsync();

            Notice = "";
            _monitor.Start(() => Nodes.Select(row => row.Node).ToArray(), PublishAsync);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async ValueTask DisposeAsync() => await _monitor.DisposeAsync().ConfigureAwait(false);

    /// <summary>
    /// Публикует замер в поток интерфейса: свойства строк привязаны к разметке.
    /// </summary>
    private Task PublishAsync(VpsViewModels node, NodeResources resources)
    {
        var row = Nodes.FirstOrDefault(item => ReferenceEquals(item.Node, node));
        if (row is null)
            return Task.CompletedTask;

        return MainThread.InvokeOnMainThreadAsync(() => row.Apply(resources));
    }

    /// <summary>
    /// Читает последний открытый проект и наполняет строки узлов.
    /// </summary>
    /// <remarks>
    /// Битый или чужой файл не должен ронять экран: причина уходит в <see cref="Notice"/>,
    /// а список просто остаётся пустым — тогда виден текст <see cref="EmptyText"/>.
    /// </remarks>
    private async Task LoadProjectAsync()
    {
        _session.Refresh();

        if (!string.IsNullOrEmpty(_session.Problem))
            Notice = _session.Problem;

        var project = _session.Project;

        var rows = new List<NodeRow>();
        var credentials = new List<CredentialRow>();

        if (project is not null)
        {
            foreach (var node in project.Vps)
                rows.Add(new NodeRow(node));

            // Пароли, закрытые другим устройством: без них узел не опросить.
            foreach (var gap in ProjectCredentials.Gaps(project))
                credentials.Add(new CredentialRow(gap));
        }

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            Nodes.Clear();
            foreach (var row in rows)
                Nodes.Add(row);

            Credentials.Clear();
            foreach (var row in credentials)
                Credentials.Add(row);

            OnPropertyChanged(nameof(HasNodes));
            OnPropertyChanged(nameof(HasNoNodes));
            OnPropertyChanged(nameof(NeedsCredentials));
        });

        await RefreshStatusAsync();
    }

    /// <summary>
    /// Сохраняет введённый пароль и снимает предупреждение.
    /// </summary>
    /// <remarks>
    /// Пароль уходит в защищённое хранилище устройства, а пейлоад-заглушка чужой платформы
    /// заменяется своим: после этого узел опрашивается. Файл проекта при этом правится
    /// только в памяти — мобильное приложение проект не сохраняет, поэтому закрытый
    /// на компьютере секрет никуда не денется.
    /// </remarks>
    public void ApplyCredential(CredentialRow row, string password)
    {
        ArgumentNullException.ThrowIfNull(row);

        if (string.IsNullOrEmpty(password))
        {
            Notice = Localizer.T("Mobile.Password.Wrong");
            return;
        }

        if (row.Gap.MissingRootPassword)
            row.Gap.Node.Ssh.RootPassword = password;
        else
            row.Gap.Node.Ssh.Password = password;

        Credentials.Remove(row);

        OnPropertyChanged(nameof(NeedsCredentials));
        Notice = "";
    }

    private Task RefreshStatusAsync() => MainThread.InvokeOnMainThreadAsync(() =>
    {
        var measured = Nodes.Count(row => row.HasResources);
        Status = measured == 0
            ? NoDataText
            : Localizer.F("Mobile.Nodes.Status", ("measured", measured), ("total", Nodes.Count));
    });
}

/// <summary>Один узел в списке: имя, адрес и последняя измеренная загрузка.</summary>
public sealed class NodeRow : ObservableObject
{
    private NodeResources? _resources;

    public NodeRow(VpsViewModels node) => Node = node;

    /// <summary>Модель узла: из неё берутся имя, адрес и доступ по SSH.</summary>
    public VpsViewModels Node { get; }

    /// <summary>Идентификатор узла: по нему открывается экран узла.</summary>
    public Guid Id => Node.Id;

    public string Title => string.IsNullOrWhiteSpace(Node.Title) ? Node.ClientAddress : Node.Title;

    public string Address => Node.ClientAddress;

    /// <summary>Загрузка уже измерялась хотя бы раз.</summary>
    public bool HasResources => _resources is not null;

    /// <summary>Строка метрик: «CPU 12% · RAM 45% · HDD 61%».</summary>
    public string Metrics
    {
        get
        {
            if (_resources is not { } resources)
                return "";

            var parts = new List<string>(3);

            // Загрузки процессора нет на первом замере — тогда её просто не показываем:
            // «0 %» значило бы «процессор свободен», и это была бы неправда.
            if (resources.CpuPercent is { } cpu)
                parts.Add("CPU " + Percent(cpu));

            parts.Add("RAM " + Percent(resources.MemoryUsedPercent));
            parts.Add("HDD " + Percent(resources.DiskUsedPercent));

            return string.Join("  ·  ", parts);
        }
    }

    /// <summary>Применяет замер и обновляет привязки строки.</summary>
    public void Apply(NodeResources resources)
    {
        _resources = resources;
        OnPropertyChanged(nameof(Metrics));
        OnPropertyChanged(nameof(HasResources));
    }

    private static string Percent(double value) =>
        value.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) + "%";
}

/// <summary>Узел, которому нужен пароль на этом устройстве.</summary>
public sealed class CredentialRow
{
    public CredentialRow(NodeCredentialGap gap) => Gap = gap;

    /// <summary>Что именно не хватает: пароля SSH или пароля root для sudo.</summary>
    public NodeCredentialGap Gap { get; }

    /// <summary>Подпись строки: имя узла, иначе адрес.</summary>
    public string Title => string.IsNullOrWhiteSpace(Gap.Node.Title)
        ? Gap.Node.ClientAddress
        : Gap.Node.Title;

    /// <summary>Какой именно пароль просят.</summary>
    public string Kind => Localizer.T(Gap.MissingRootPassword
        ? "Mobile.Password.RootTitle"
        : "Model.Ssh.Password.Title");
}
