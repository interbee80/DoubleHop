using DoubleHop.Mobile.ViewModels;

namespace DoubleHop.Mobile.Pages;

/// <summary>
/// Карточка сервиса: маршрут, адрес с портом, настройки и готовые ссылки.
/// </summary>
/// <remarks>
/// Обработчики — <c>async void</c>, поэтому обёрнуты в <c>try/catch</c>: исключение из такого
/// метода возвращать некуда, оно уходит в <see cref="SynchronizationContext"/> и завершает
/// процесс. Сюда приходит и отказ буфера обмена, и сбой разметки при отрисовке.
/// </remarks>
public partial class ServicePage : ContentPage
{
    private readonly ServiceViewModel _viewModel;
    private Guid? _serviceId;

    public ServicePage(ServiceViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    /// <summary>Запоминает, какой сервис открыт: карточка заполняется при появлении.</summary>
    public void Show(Guid serviceId) => _serviceId = serviceId;

    protected override void OnAppearing()
    {
        base.OnAppearing();

        if (_serviceId is not { } id)
            return;

        try
        {
            _viewModel.Open(id);
        }
        catch (Exception exception)
        {
            _viewModel.Report(exception);
        }
    }

    /// <summary>Копирует подключение в буфер обмена.</summary>
    private async void OnCopyClicked(object? sender, EventArgs e)
    {
        if ((sender as Button)?.CommandParameter is not ConnectionRow row)
            return;

        try
        {
            await _viewModel.CopyAsync(row);
        }
        catch (Exception exception)
        {
            _viewModel.Report(exception);
        }
    }
}
