using System.Collections.ObjectModel;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Localization;
using DoubleHop.Core.Models;
using DoubleHop.Core.Mvvm;
using DoubleHop.Mobile.Services;

namespace DoubleHop.Mobile.ViewModels;

/// <summary>
/// Карточка сервиса: маршрут, порты, настройки и готовые ссылки для клиента.
/// </summary>
/// <remarks>
/// <para>
/// Всё содержимое собирает ядро (<see cref="ServiceCard"/>): экран не знает ни одного
/// протокола и ни одного правила формирования ссылки. Здесь — только копирование строки
/// в буфер обмена и раскладка по разметке.
/// </para>
/// <para>
/// Экран открывается с экрана узла по выбранному сервису; сам проект не перечитывается,
/// чтобы карточка показывала ровно тот объект, который был в списке.
/// </para>
/// </remarks>
public sealed class ServiceViewModel : ObservableObject
{
    private readonly ProjectSession _session;
    private ServiceCard? _card;
    private string _notice = "";

    public ServiceViewModel(ProjectSession session) => _session = session;

    /// <summary>Строки настроек: имя контейнера, интерфейс, домен и прочее.</summary>
    public ObservableCollection<ServiceDetailRow> Details { get; } = [];

    /// <summary>Готовые подключения: ссылки и конфиги.</summary>
    public ObservableCollection<ConnectionRow> Connections { get; } = [];

    /// <summary>Что мешает подключению.</summary>
    public ObservableCollection<string> Warnings { get; } = [];

    /// <summary>Название сервиса в заголовке.</summary>
    public string Title => _card?.Title ?? "";

    /// <summary>Протокол и размещение под заголовком.</summary>
    public string Subtitle => _card?.Subtitle ?? "";

    /// <summary>Маршрут словами: «A → B» или «на ‹узел›».</summary>
    public string RouteText => _card?.RouteText ?? "";

    /// <summary>Адрес для клиента; пусто — маршрут не задан.</summary>
    public string AddressText => _card?.AddressText ?? "";

    /// <summary>Порт для клиента; пусто — не задан.</summary>
    public string PortText => _card?.PortText ?? "";

    /// <summary>Есть готовое подключение, которое можно скопировать.</summary>
    public bool HasConnections => _card?.HasConnections ?? false;

    /// <summary>Есть предупреждения.</summary>
    public bool HasWarnings => _card?.HasWarnings ?? false;

    /// <summary>Сервис включён в проекте.</summary>
    public bool IsEnabled => _card?.IsEnabled ?? false;

    /// <summary>Сообщение о последнем действии: «ссылка скопирована» или причина сбоя.</summary>
    public string Notice
    {
        get => _notice;
        private set
        {
            if (SetProperty(ref _notice, value))
                OnPropertyChanged(nameof(HasNotice));
        }
    }

    /// <summary>Есть что показать из <see cref="Notice"/>.</summary>
    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    /// <summary>Подписи, которые разметка не может вычислить сама.</summary>
    public string RouteLabel { get; } = Localizer.T("Model.Service.ServiceRoute.Title");

    /// <summary>Подпись «порт».</summary>
    public string PortLabel { get; } = Localizer.T("Model.Service.EntryPort.Title");

    /// <summary>Подпись кнопки копирования.</summary>
    public string CopyText { get; } = Localizer.T("Mobile.Service.Copy");

    /// <summary>Подпись раздела предупреждений.</summary>
    public string WarningsText { get; } = Localizer.T("Mobile.Service.Warnings");

    /// <summary>Открывает карточку сервиса по его идентификатору.</summary>
    /// <param name="serviceId">Идентификатор сервиса из строки экрана узла.</param>
    public void Open(Guid serviceId)
    {
        var service = _session.Project?.Services.FirstOrDefault(item => item.Id == serviceId);

        if (service is null)
        {
            Notice = Localizer.T("Mobile.Service.NotFound");
            return;
        }

        _card = ServiceCard.For(service);
        Notice = "";

        Details.Clear();
        foreach (var detail in _card.Details)
            Details.Add(new ServiceDetailRow(detail));

        Connections.Clear();
        foreach (var connection in _card.Connections)
            Connections.Add(new ConnectionRow(connection));

        Warnings.Clear();
        foreach (var warning in _card.Warnings)
            Warnings.Add(warning);

        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(RouteText));
        OnPropertyChanged(nameof(AddressText));
        OnPropertyChanged(nameof(PortText));
        OnPropertyChanged(nameof(HasConnections));
        OnPropertyChanged(nameof(HasWarnings));
        OnPropertyChanged(nameof(IsEnabled));
    }

    /// <summary>
    /// Копирует подключение в буфер обмена.
    /// </summary>
    /// <remarks>
    /// Не бросает: буфер может быть недоступен (нет разрешения, приложение в фоне), и
    /// падать из-за этого незачем — причина показывается на экране.
    /// </remarks>
    public async Task CopyAsync(ConnectionRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        try
        {
            await Clipboard.Default.SetTextAsync(row.Payload);
            Notice = Localizer.F("Mobile.Service.Copied", ("title", row.Title));
        }
        catch (Exception)
        {
            Notice = Localizer.T("Mobile.Service.CopyFailed");
        }
    }

    /// <summary>Показывает причину сбоя, случившегося в обработчике страницы.</summary>
    public void Report(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        Notice = exception.Message;
    }
}

/// <summary>Строка настроек: подпись и значение из ядра.</summary>
/// <remarks>
/// Обёртка нужна ради разметки: <c>x:DataType</c> должен указывать на тип внутри мобильного
/// проекта, а <see cref="ServiceDetail"/> объявлен в ядре.
/// </remarks>
public sealed class ServiceDetailRow
{
    public ServiceDetailRow(ServiceDetail detail) => Detail = detail;

    /// <summary>Строка из ядра: подпись и значение.</summary>
    public ServiceDetail Detail { get; }

    /// <summary>Подпись строки, уже переведённая.</summary>
    public string Label => Detail.Label;

    /// <summary>Значение; пустым не приходит — такие строки отбрасывает ядро.</summary>
    public string Value => Detail.Value;
}

/// <summary>Готовое подключение в карточке: что это и что копируют.</summary>
public sealed class ConnectionRow
{
    public ConnectionRow(ServiceConnection connection) => Connection = connection;

    /// <summary>Подключение из ядра: заголовок, содержимое и вид.</summary>
    public ServiceConnection Connection { get; }

    /// <summary>Заголовок варианта: «Ссылка», имя клиента AmneziaWG.</summary>
    public string Title => Connection.Title;

    /// <summary>Содержимое для копирования.</summary>
    public string Payload => Connection.Payload;

    /// <summary>Это ссылка, а не файл конфигурации.</summary>
    public bool IsLink => Connection.IsLink;

    /// <summary>
    /// Подпись кнопки копирования.
    /// </summary>
    /// <remarks>
    /// Живёт в строке, а не берётся у модели экрана через <c>RelativeSource</c>: привязка
    /// к предку внутри <c>DataTemplate</c> в MAUI хрупкая и молча даёт пустую кнопку.
    /// </remarks>
    public string CopyText { get; } = Localizer.T("Mobile.Service.Copy");

    /// <summary>
    /// Что показать в строке.
    /// </summary>
    /// <remarks>
    /// Конфиг AmneziaWG — многострочный текст, и целиком в списке он не читается. Показываем
    /// первую строку, а полный текст уходит в буфер при копировании.
    /// </remarks>
    public string Preview
    {
        get
        {
            if (IsLink)
                return Payload;

            var firstLine = Payload.Split('\n').FirstOrDefault()?.Trim() ?? "";

            return firstLine.Length == 0
                ? Localizer.T("Mobile.Service.Config")
                : firstLine + " …";
        }
    }
}
