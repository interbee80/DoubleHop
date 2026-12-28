using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using DoubleHop.App.Services;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Mvvm;
using DoubleHop.Core.Serialization;
using DoubleHop.Core.Services;
using DoubleHop.Core.Storage;
using DoubleHop.Core.Localization;

namespace DoubleHop.App.ViewModels;

/// <summary>Главная ViewModel: проект, узлы, сервисы, карта, журнал и операции.</summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly WorkspaceStore _store;

    /// <summary>Опрос узлов: пишет State и HealthTimeout, пока окно открыто.</summary>
    private readonly HostMonitor _monitor;

    /// <summary>Опрос загрузки узлов: пишет Resources, когда он включён в настройках.</summary>
    private readonly ResourceMonitor _resources;

    public MainViewModel(WorkspaceStore? store = null)
    {
        _store = store ?? new WorkspaceStore();
        _store.Load();

        SeedDemoProject();

        RefreshRecent();
        OpenLastOrDefault();

        // Узлы берём из текущего проекта на каждом круге: загрузка файла заменяет
        // ProjectViewModel целиком, и захваченный список узлов устарел бы.
        _monitor = new HostMonitor(() => ProjectViewModel.Vps, Config);
        _monitor.Start();

        // Загрузка узлов (процессор, память, диск) — отдельный цикл со своим интервалом:
        // это SSH-команда, а не TCP-подключение, и включается она галочкой в настройках.
        _resources = new ResourceMonitor(() => ProjectViewModel.Vps, Config);
        _resources.Start();
    }

    /// <summary>Глобальные настройки (интервал и таймаут опроса живут здесь).</summary>
    public ConfigModel Config => ConfigModel.Instance;

    /// <summary>Останавливает фоновые опросы узлов при закрытии окна.</summary>
    public void Dispose()
    {
        _monitor.Dispose();
        _resources.Dispose();
    }

    public ProjectViewModel ProjectViewModel { get; set => SetProperty(ref field, value); } = new();

    public AbstractProtocolViewModels? SelectedProtocol { get; set => SetProperty(ref field, value); }

    /// <summary>Строка состояния: что произошло последним (сохранение, загрузка, ошибка).</summary>
    public string StatusText { get; set => SetProperty(ref field, value); } = Localizer.T("Main.Status.Ready");

    /// <summary>Каталог состояния приложения — показывается в статус-баре.</summary>
    public string StorePath => _store.Directory;

    /// <summary>
    /// Сохранённый выбор языка; <c>null</c> — пользователь ещё не выбирал.
    /// </summary>
    /// <remarks>
    /// Читается при старте в <c>App.OnStartup</c>, поэтому здесь только запись: сам выбор
    /// делает <see cref="DoubleHop.Core.Localization.Localizer"/>, а окно сообщает о нём сюда.
    /// </remarks>
    public string? SavedLanguage => _store.Settings.Language;

    /// <summary>
    /// Запоминает выбранный язык, чтобы он применился при следующем запуске.
    /// </summary>
    /// <remarks>
    /// Неудачная запись настроек не отменяет уже применённый язык и не показывается ошибкой:
    /// выбор живёт в памяти до конца сеанса, а на диск попадёт при следующем сохранении.
    /// </remarks>
    public void RememberLanguage(string code)
    {
        if (string.Equals(_store.Settings.Language, code, StringComparison.OrdinalIgnoreCase))
            return;

        _store.Settings.Language = code;

        try
        {
            _store.Save();
        }
        catch (Exception)
        {
            // Каталог настроек недоступен — язык всё равно уже применён в этом сеансе.
        }
    }

    /// <summary>Файл, с которым работаем сейчас (null — ещё не сохраняли).</summary>
    public string? CurrentProjectPath { get; private set; }

    /// <summary>История рабочих элементов для меню «Файл».</summary>
    public ObservableCollection<WorkspaceEntry> RecentProjects { get; } = new();

    /// <summary>Имя файла, которое предложим в диалоге сохранения.</summary>
    public string SuggestedFileName => Sanitize(ProjectViewModel.Name) + ".json";

    /// <summary>Путь по умолчанию для нового файла проекта.</summary>
    public string DefaultSavePath => Path.Combine(_store.ProjectsDirectory, SuggestedFileName);

    /// <summary>Каталог для диалогов «открыть/сохранить».</summary>
    public string ProjectsDirectory => _store.ProjectsDirectory;

    #region Добавление узлов

    /// <summary>Пункты меню «Добавить»: ключ и подпись.</summary>
    /// <remarks>
    /// Узлы и туннели перечислены здесь, а сервисы приходят из реестра протоколов
    /// (<c>ServiceKinds</c>): новый протокол появляется в меню без правки этого файла.
    /// Подписи вычисляются при чтении, а не один раз при инициализации типа: иначе после
    /// смены языка список остался бы на прежнем языке. Названия протоколов — бренды
    /// и не переводятся, поэтому берутся из реестра как есть.
    /// </remarks>
    public static IReadOnlyList<(ProtocolType Key, string Title)> AddableNodes =>
    [
        (ProtocolType.Vps, Localizer.T("Enum.ProtocolType.Vps")),
        (ProtocolType.Tunnel, Localizer.T("Enum.ProtocolType.Tunnel")),
        .. ServiceKinds.All.Select(kind => (kind.Protocol, kind.Title)),
    ];

    /// <summary>Создаёт узел по ключу меню, добавляет в схему и выбирает его.</summary>
    public AbstractProtocolViewModels? AddNode(ProtocolType key)
    {
        AbstractProtocolViewModels? node = key switch
        {
            ProtocolType.Vps => new VpsViewModels(),
            ProtocolType.Tunnel => new TunnelViewModels(),
            _ => ServiceKinds.TryGet(key, out var kind) ? kind.Create() : null,
        };

        if (node is null)
        {
            StatusText = Localizer.F("Main.Status.UnknownNodeType", ("key", key));
            return null;
        }

        ProjectViewModel.AllNodes.Add(node);
        SelectedProtocol = node;
        StatusText = Localizer.F("Main.Status.Added", ("title", node.Title));
        return node;
    }

    #endregion

    #region Файлы проекта

    /// <summary>
    /// Почему последняя загрузка или сохранение не попали в историю; пусто — настройки записаны.
    /// </summary>
    /// <remarks>
    /// Отдельно от <see cref="StatusText"/>: окно показывает эту причину диалогом сразу после
    /// операции, а строку состояния перезаписывают следующие действия. Сам файл проекта при этом
    /// в порядке — <see cref="WorkspaceStore.TryRemember"/> не бросает.
    /// </remarks>
    public string WorkspaceProblem { get; private set; } = "";

    /// <summary>Загружает проект из файла (формат текущей схемы).</summary>
    /// <remarks>
    /// Успешная загрузка — это прочитанный файл проекта. Неудачная запись истории идёт отдельно:
    /// проект остаётся открытым, а причина и путь <c>settings.json</c> уходят в
    /// <see cref="WorkspaceProblem"/>. Иначе отказ записи настроек выглядел бы как «не удалось
    /// загрузить проект», и человек искал бы поломку не в том файле.
    /// </remarks>
    public bool LoadProject(string path)
    {
        try
        {
            ProjectViewModel = ProjectFile.Load(path);
            CurrentProjectPath = path;
            SelectedProtocol = ProjectViewModel.AllNodes.FirstOrDefault();
        }
        catch (Exception ex)
        {
            StatusText = Localizer.F("Main.Status.LoadError", ("message", ex.Message));
            return false;
        }

        WorkspaceProblem = _store.TryRemember(path, ProjectViewModel.Name);
        RefreshRecent();

        StatusText = WorkspaceProblem.Length == 0
            ? Localizer.F("Main.Status.Loaded", ("file", Path.GetFileName(path)))
            : Localizer.F("Main.Status.LoadedNoSettings",
                ("file", Path.GetFileName(path)), ("message", WorkspaceProblem));

        return true;
    }

    /// <summary>Сохраняет текущий проект в файл (формат текущей схемы).</summary>
    /// <remarks>
    /// Как и при загрузке: файл проекта записан — значит, сохранение удалось. Неудача записи
    /// истории возвращает <c>true</c> и называет причину в <see cref="WorkspaceProblem"/>,
    /// не выдавая её за ошибку сохранения самого проекта.
    /// </remarks>
    public bool SaveProject(string path)
    {
        try
        {
            ProjectFile.Save(ProjectViewModel, path);
            CurrentProjectPath = path;
        }
        catch (Exception ex)
        {
            StatusText = Localizer.F("Main.Status.SaveError", ("message", ex.Message));
            return false;
        }

        WorkspaceProblem = _store.TryRemember(path, ProjectViewModel.Name);
        RefreshRecent();

        StatusText = WorkspaceProblem.Length == 0
            ? Localizer.F("Main.Status.Saved", ("file", Path.GetFileName(path)))
            : Localizer.F("Main.Status.SavedNoSettings",
                ("file", Path.GetFileName(path)), ("message", WorkspaceProblem));

        return true;
    }

    /// <summary>Сохраняет в текущий файл; false — файла ещё нет (нужен диалог «Сохранить как»).</summary>
    public bool SaveCurrent() => CurrentProjectPath is { } path && SaveProject(path);

    /// <summary>Открывает последний рабочий элемент, если файл существует.</summary>
    public void OpenLastOrDefault()
    {
        if (_store.LastExistingProject is { } last)
        {
            LoadProject(last);
            return;
        }

        StatusText = Localizer.T("Main.Status.NewProject");
    }

    /// <summary>Обновляет список «Недавние» (только существующие файлы).</summary>
    public void RefreshRecent()
    {
        RecentProjects.Clear();
        foreach (var entry in _store.ExistingRecent())
            RecentProjects.Add(entry);
    }

    /// <summary>Убирает отсутствующий файл из истории.</summary>
    public void ForgetProject(string path)
    {
        _store.Forget(path);
        RefreshRecent();
    }

    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(clean) ? "projectViewModel" : clean;
    }

    /// <summary>Демонстрационное содержимое нового проекта.</summary>
    private void SeedDemoProject()
    {
        var awg = new AmneziaAwgServiceViewModels();
        for (var i = 1; i <= 10; i++)
            awg.Peers.Add(new PeerViewModels { Address = $"10.10.10.{i}" });

        var tunnel = new TunnelViewModels
        {
            PeerA = new PeerViewModels(),
            PeerB = new PeerViewModels(),
        };

        // Узлы VPS добавляются в схему отдельно, туннель ссылается на них как на узлы проекта.
        var vpsA = new VpsViewModels();
        var vpsB = new VpsViewModels();
        tunnel.VpsA = vpsA;
        tunnel.VpsB = vpsB;

        ProjectViewModel.AllNodes.Add(vpsA);
        ProjectViewModel.AllNodes.Add(vpsB);
        ProjectViewModel.AllNodes.Add(tunnel);
        ProjectViewModel.AllNodes.Add(awg);
        ProjectViewModel.AllNodes.Add(new TgWebProxyServiceViewModels());

        awg.ServiceRoute = ProjectViewModel.Tunnels.First();
    }

    #endregion
}
