using DoubleHop.Mobile.ViewModels;

namespace DoubleHop.Mobile.Pages;

/// <summary>
/// Экран узла: его сервисы и их состояние.
/// </summary>
/// <remarks>
/// <para>
/// Узел приходит параметром навигации и запоминается в модели: опрос после возврата с других
/// экранов должен относиться к тому же узлу, а не к первому в проекте.
/// </para>
/// <para>
/// Обработчики — <c>async void</c>, поэтому каждый обёрнут в <c>try/catch</c>: исключение
/// из такого метода возвращать некуда, оно уходит в <see cref="SynchronizationContext"/>
/// и завершает процесс. Сюда приходит и отказ SSH, и сбой разметки при отрисовке —
/// пользователь должен увидеть причину, а не закрывшееся приложение.
/// </para>
/// </remarks>
public partial class NodePage : ContentPage
{
    private readonly NodeViewModel _viewModel;
    private readonly ServicePageFactory _servicePageFactory;
    private Guid? _nodeId;

    public NodePage(NodeViewModel viewModel, ServicePageFactory servicePageFactory)
    {
        InitializeComponent();

        _viewModel = viewModel;
        _servicePageFactory = servicePageFactory;

        BindingContext = viewModel;
    }

    /// <summary>
    /// Запоминает, какой узел открыт.
    /// </summary>
    /// <remarks>
    /// Вызывается из списка перед переходом: параметры навигации MAUI передаёт объектом
    /// запроса, но экран создаётся один и тот же, и свойство проще держать здесь.
    /// </remarks>
    public void Show(Guid nodeId) => _nodeId = nodeId;

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (_nodeId is not { } id)
            return;

        try
        {
            await _viewModel.OpenAsync(id);
        }
        catch (Exception exception)
        {
            _viewModel.Report(exception);
        }
    }

    private async void OnRefreshClicked(object? sender, EventArgs e)
    {
        try
        {
            await _viewModel.RefreshAsync();
        }
        catch (Exception exception)
        {
            _viewModel.Report(exception);
        }
    }

    /// <summary>
    /// Переход на карточку сервиса.
    /// </summary>
    /// <remarks>
    /// У туннеля карточки нет: это не сервис, у него нет ни ссылки, ни порта для клиента.
    /// Выделение снимается сразу, иначе строка остаётся подсвеченной после возврата
    /// и повторный выбор того же сервиса не поднял бы событие.
    /// </remarks>
    private async void OnWorkloadSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not WorkloadRow { ServiceId: { } serviceId })
            return;

        if (sender is CollectionView view)
            view.SelectedItem = null;

        try
        {
            var page = _servicePageFactory();
            page.Show(serviceId);

            await Navigation.PushAsync(page);
        }
        catch (Exception exception)
        {
            _viewModel.Report(exception);
        }
    }
}
