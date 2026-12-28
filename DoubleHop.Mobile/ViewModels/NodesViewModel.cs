using System.Collections.ObjectModel;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Localization;
using DoubleHop.Core.Models;
using DoubleHop.Core.Monitoring;
using DoubleHop.Core.Mvvm;
using DoubleHop.Core.Security;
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
/// Публикуется и неудача: иначе недоступный узел выглядит как пустая строка под адресом,
/// неотличимая от «ещё не мерили», и пользователь не узнаёт, что замер не придёт.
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
    private readonly AppLifecycle _lifecycle;

    private string _status = "";
    private string _notice = "";
    private bool _busy;

    /// <summary>Экран списка сейчас на виду: с него уходит и на него же возвращается опрос.</summary>
    private bool _visible;

    /// <param name="session">Открытый проект: из него берутся узлы.</param>
    /// <param name="monitor">Опрос узлов; приходит из DI, чтобы база замеров была одна на приложение.</param>
    /// <param name="importer">Выбор файла проекта; тоже из DI.</param>
    /// <param name="lifecycle">Состояние приложения: опрос замирает, когда оно свёрнуто.</param>
    public NodesViewModel(
        ProjectSession session,
        NodeMonitor monitor,
        ProjectImporter importer,
        AppLifecycle lifecycle)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(importer);
        ArgumentNullException.ThrowIfNull(lifecycle);

        _session = session;
        _monitor = monitor;
        _importer = importer;
        _lifecycle = lifecycle;

        _lifecycle.ForegroundChanged += OnForegroundChanged;

        Title = Localizer.T("Mobile.Nodes.Title");
        EmptyText = Localizer.T("Mobile.Nodes.Empty");
        NoDataText = Localizer.T("Mobile.Nodes.NoData");
        ImportText = Localizer.T("Mobile.Nodes.Import");
        UnreachableText = Localizer.T("Mobile.Node.Unreachable");
    }

    /// <summary>Заголовок экрана.</summary>
    public string Title { get; }

    /// <summary>Что показать, если проекта нет.</summary>
    public string EmptyText { get; }

    /// <summary>Подпись вместо метрик, пока замер не сделан.</summary>
    public string NoDataText { get; }

    /// <summary>Подпись кнопки импорта проекта.</summary>
    public string ImportText { get; }

    /// <summary>Подпись узла, который не ответил.</summary>
    public string UnreachableText { get; }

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
    /// при следующем импорте, видны без перезапуска приложения. Запуск опроса возвращает
    /// управление сразу — цикл работает на пуле потоков.
    /// </remarks>
    public async Task OpenAsync()
    {
        _visible = true;
        Notice = "";

        await LoadProjectAsync().ConfigureAwait(false);

        _monitor.Start(() => Nodes.Select(row => row.Node).ToArray(), PublishAsync);

        // Приложение могло вернуться на экран, не присылая события окна (типичный путь
        // «свернули и вернулись»): опрос должен идти, пока экран виден.
        _monitor.Resume();
    }

    /// <summary>Останавливает опрос — экран закрыли или приложение свернули.</summary>
    public async Task StopAsync()
    {
        _visible = false;

        await _monitor.StopAsync().ConfigureAwait(false);
        await RefreshStatusAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Свёрнуто ли приложение: пришёл переход в фон и возврата ещё не было.
    /// </summary>
    /// <remarks>
    /// Обработчик приходит из потока Android, поэтому работа с опросом уводится с него:
    /// <see cref="NodeMonitor.PauseAsync"/> ждёт текущий круг, и делать это на потоке
    /// системы незачем.
    /// </remarks>
    private void OnForegroundChanged(bool foreground)
    {
        if (foreground)
        {
            // Экран узла сверху — опрос списка всё равно должен ждать своего появления.
            if (_visible)
                _monitor.Resume();

            return;
        }

        _ = Task.Run(() => _monitor.PauseAsync());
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

            // Прошлые замеры относились к узлам прежнего проекта: приращение счётчиков
            // между разными узлами дало бы неверную загрузку процессора.
            _monitor.ForgetAll();

            await LoadProjectAsync();
            _monitor.Start(() => Nodes.Select(row => row.Node).ToArray(), PublishAsync);
        }
        catch (Exception exception)
        {
            // Ошибка на любом шаге импорта — сообщение на экране, а не падение приложения.
            Notice = exception.Message;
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
    /// <remarks>
    /// Состояние приходит и при неудаче, поэтому строка всегда знает, чего ей не хватает.
    /// Счётчик в <see cref="Status"/> пересчитывается здесь же — иначе он застывает на числе,
    /// посчитанном до первого замера.
    /// </remarks>
    private Task PublishAsync(NodeMeasure measure)
    {
        var row = Nodes.FirstOrDefault(item => ReferenceEquals(item.Node, measure.Node));
        if (row is null)
            return Task.CompletedTask;

        return MainThread.InvokeOnMainThreadAsync(() =>
        {
            row.Apply(measure.Resources, measure.Problem);
            UpdateStatus();
        });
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

        // Проект прочитан, но история не записалась (settings.json недоступен): это не ошибка
        // открытия — узлы уже на месте, — но и молчать нельзя: история перестала бы пополняться.
        if (string.IsNullOrEmpty(_session.Problem) && !string.IsNullOrEmpty(_session.WorkspaceProblem))
            Notice = _session.WorkspaceProblem;

        var project = _session.Project;

        var rows = new List<NodeRow>();
        var credentials = new List<CredentialRow>();

        if (project is not null)
        {
            // Пароли, закрытые другим устройством: без них узел не опросить.
            var gaps = ProjectCredentials.Gaps(project);
            var withoutPassword = gaps.Select(gap => gap.Node.Id).ToHashSet();

            foreach (var node in project.Vps)
                rows.Add(new NodeRow(node, NoDataText, withoutPassword.Contains(node.Id)));

            foreach (var gap in gaps)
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

            UpdateStatus();
        });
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
        Notice = exception.Message;
    }

    /// <summary>
    /// Сохраняет введённый пароль и снимает предупреждение.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Пароль уходит в защищённое хранилище устройства, а пейлоад-чужой платформы заменяется
    /// своим: после этого узел опрашивается. Правится только копия проекта в рабочем каталоге
    /// приложения — исходный файл пользователя не трогается.
    /// </para>
    /// <para>
    /// <b>Не бросает.</b> Запись в сейф может не удаться (Keystore заблокирован, разрешение
    /// отозвано), и <see cref="VaultSecretBox"/> намеренно бросает
    /// <see cref="SecretStorageException"/>. Этот метод вызывается из <c>async void</c>-обработчика,
    /// откуда исключение некуда вернуть: оно уронило бы процесс. Поэтому причина уходит
    /// в <see cref="Notice"/>, а строка остаётся на месте — иначе пользователь потерял бы
    /// возможность повторить ввод.
    /// </para>
    /// </remarks>
    public void ApplyCredential(CredentialRow row, string password)
    {
        ArgumentNullException.ThrowIfNull(row);

        if (string.IsNullOrEmpty(password))
        {
            Notice = Localizer.T("Mobile.Password.Wrong");
            return;
        }

        try
        {
            if (row.Gap.MissingRootPassword)
                row.Gap.Node.Ssh.RootPassword = password;
            else
                row.Gap.Node.Ssh.Password = password;
        }
        catch (SecretStorageException exception)
        {
            // Сейф недоступен: говорим об этом и оставляем строку, чтобы пароль можно было ввести снова.
            Notice = exception.Message;
            return;
        }

        Credentials.Remove(row);

        OnPropertyChanged(nameof(NeedsCredentials));
        Notice = "";

        // Пейлоад сменился в памяти — сохраняем копию проекта, чтобы после перезапуска
        // приложение не просило пароль заново.
        var saved = _session.Save();
        if (!saved)
            Notice = Localizer.T("Mobile.Password.NotSaved");
    }

    private Task RefreshStatusAsync() => MainThread.InvokeOnMainThreadAsync(UpdateStatus);

    /// <summary>
    /// Пересчитывает подпись «измерено N из M».
    /// </summary>
    /// <remarks>
    /// Вызывается после каждой публикации замера и при загрузке проекта. До первого замера
    /// подпись — «ждём первого замера»; если ни один узел не ответил, но попытки были,
    /// подпись говорит об этом отдельно, а не молчит.
    /// </remarks>
    private void UpdateStatus()
    {
        if (Nodes.Count == 0)
        {
            Status = NoDataText;
            return;
        }

        var measured = Nodes.Count(row => row.HasResources);
        var failed = Nodes.Count(row => row.HasProblem);

        Status = (measured, failed) switch
        {
            (0, 0) => NoDataText,
            (0, _) => Localizer.F("Mobile.Nodes.StatusFailed", ("failed", failed), ("total", Nodes.Count)),
            _ => Localizer.F("Mobile.Nodes.Status", ("measured", measured), ("total", Nodes.Count)),
        };
    }
}

/// <summary>Один узел в списке: имя, адрес и последняя измеренная загрузка.</summary>
public sealed class NodeRow : ObservableObject
{
    private readonly string _noDataText;

    private NodeResources? _resources;
    private string _problem = "";

    /// <param name="node">Узел проекта.</param>
    /// <param name="noDataText">Подпись «ждём первого замера» — что показать, пока данных нет.</param>
    /// <param name="needsPassword">
    /// Узлу нужен пароль, которого на этом устройстве нет. Такой узел нельзя опросить вовсе,
    /// и сказать об этом надо сразу в строке, а не оставлять пустые метрики до первого замера.
    /// </param>
    public NodeRow(VpsViewModels node, string noDataText, bool needsPassword = false)
    {
        Node = node;
        _noDataText = noDataText;

        if (needsPassword)
            _problem = Localizer.T("Mobile.Password.Missing");
    }

    /// <summary>Модель узла: из неё берутся имя, адрес и доступ по SSH.</summary>
    public VpsViewModels Node { get; }

    /// <summary>Идентификатор узла: по нему открывается экран узла.</summary>
    public Guid Id => Node.Id;

    public string Title => string.IsNullOrWhiteSpace(Node.Title) ? Node.ClientAddress : Node.Title;

    public string Address => Node.ClientAddress;

    /// <summary>Загрузка уже измерялась хотя бы раз.</summary>
    public bool HasResources => _resources is not null;

    /// <summary>Последний замер не удался: причина известна.</summary>
    public bool HasProblem => _problem.Length > 0;

    /// <summary>
    /// Строка метрик: «CPU 12% · RAM 45% · HDD 61%».
    /// </summary>
    /// <remarks>
    /// Пустой результат не показывается пустотой: пока замера не было, видно «ждём первого
    /// замера», а при известной ошибке — её причину. Иначе недоступный узел неотличим
    /// от ещё не опрошенного.
    /// </remarks>
    public string Metrics
    {
        get
        {
            if (_resources is not { } resources)
                return _problem.Length > 0 ? _problem : _noDataText;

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

    /// <summary>Цвет строки: зелёный — данные есть, красный — ошибка, серый — ещё не мерили.</summary>
    public Color StateColor
    {
        get
        {
            if (HasProblem)
                return Color.FromArgb("#D14343");

            return HasResources ? Color.FromArgb("#2E9E5B") : Color.FromArgb("#8A93A6");
        }
    }

    /// <summary>Применяет результат замера: успешный — метрики, неудачный — причину.</summary>
    /// <param name="resources">Загрузка; <c>null</c> — замер не удался.</param>
    /// <param name="problem">Причина неудачи; пусто при успехе.</param>
    public void Apply(NodeResources? resources, string problem)
    {
        // Успех снимает прошлую ошибку: узел снова отвечает.
        _resources = resources;
        _problem = resources is null ? problem : "";

        OnPropertyChanged(nameof(Metrics));
        OnPropertyChanged(nameof(HasResources));
        OnPropertyChanged(nameof(HasProblem));
        OnPropertyChanged(nameof(StateColor));
    }

    private static string Percent(double value) => NodeResources.Format(value);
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
