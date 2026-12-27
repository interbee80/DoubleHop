using DoubleHop.Core.Localization;
using DoubleHop.Mobile.ViewModels;

namespace DoubleHop.Mobile.Pages;
/// <summary>
/// Экран узлов: открывает проект при появлении и останавливает опрос при уходе с экрана.
/// </summary>
/// <remarks>
/// Опрос намеренно живёт только пока экран виден: на телефоне фоновый цикл всё равно
/// засыпает вместе с процессом, а лишние SSH-подключения тратят батарею.
/// </remarks>
public partial class NodesPage : ContentPage
{
    private readonly NodesViewModel _viewModel;

    public NodesPage(NodesViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.OpenAsync();
    }

    protected override async void OnDisappearing()
    {
        // base вызывается после остановки: экран уже уходит, обновлять разметку незачем.
        await _viewModel.StopAsync();
        base.OnDisappearing();
    }

    /// <summary>Выбор и открытие файла проекта.</summary>
    private async void OnImportClicked(object? sender, EventArgs e) =>
        await _viewModel.ImportAsync();

    /// <summary>
    /// Переход на экран узла.
    /// </summary>
    /// <remarks>
    /// Выделение снимается сразу: иначе строка остаётся подсвеченной после возврата, и
    /// повторный выбор того же узла не поднял бы событие.
    /// </remarks>
    private async void OnNodeSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not NodeRow row)
            return;

        if (sender is CollectionView view)
            view.SelectedItem = null;

        var page = (NodePage)Handler!.MauiContext!.Services.GetRequiredService<NodePage>();
        page.Show(row.Id);

        await Navigation.PushAsync(page);
    }

    /// <summary>
    /// Ввод пароля, недоступного на этом устройстве.
    /// </summary>
    /// <remarks>
    /// Пароль спрашивается модальным окном; отмена — обычный исход, а не ошибка, поэтому
    /// пустой ответ просто ничего не меняет.
    /// </remarks>
    private async void OnCredentialClicked(object? sender, EventArgs e)
    {
        if ((sender as Button)?.CommandParameter is not CredentialRow row)
            return;

        var password = await DisplayPromptAsync(
            Localizer.F("Mobile.Password.Title", ("node", row.Title)),
            Localizer.T("Mobile.Password.Message"),
            accept: Localizer.T("Mobile.Password.Save"),
            cancel: Localizer.T("Mobile.Password.Cancel"),
            placeholder: row.Kind,
            maxLength: 256);

        // Диалог закрыли — ничего не меняем.
        if (password is null)
            return;

        _viewModel.ApplyCredential(row, password);
    }
}
