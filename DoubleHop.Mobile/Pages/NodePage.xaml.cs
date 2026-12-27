using DoubleHop.Mobile.ViewModels;

namespace DoubleHop.Mobile.Pages;

/// <summary>
/// Экран узла: его сервисы и их состояние.
/// </summary>
/// <remarks>
/// Узел приходит параметром навигации и запоминается в модели: опрос после возврата с других
/// экранов должен относиться к тому же узлу, а не к первому в проекте.
/// </remarks>
public partial class NodePage : ContentPage
{
    private readonly NodeViewModel _viewModel;
    private Guid? _nodeId;

    public NodePage(NodeViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel;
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

        if (_nodeId is { } id)
            await _viewModel.OpenAsync(id);
    }

    private async void OnRefreshClicked(object? sender, EventArgs e) =>
        await _viewModel.RefreshAsync();
}
