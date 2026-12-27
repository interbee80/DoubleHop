using DoubleHop.Core.Localization;
using DoubleHop.Mobile.ViewModels;

namespace DoubleHop.Mobile.Pages;

/// <summary>
/// Экран узлов: открывает проект при появлении и останавливает опрос при уходе с экрана.
/// </summary>
/// <remarks>
/// <para>
/// Опрос намеренно живёт только пока экран виден: на телефоне фоновый цикл всё равно
/// засыпает вместе с процессом, а лишние SSH-подключения тратят батарею.
/// </para>
/// <para>
/// <b>Все обработчики обёрнуты в <c>try/catch</c>.</b> Это <c>async void</c>: исключение из
/// такого метода возвращать некуда, оно уходит в <see cref="SynchronizationContext"/> и там
/// завершает процесс. Один недоступный Keystore или сбой навигации ронял бы приложение без
/// сообщения, поэтому причина уходит в модель экрана, а не в никуда.
/// </para>
/// </remarks>
public partial class NodesPage : ContentPage
{
    private readonly NodesViewModel _viewModel;
    private readonly NodePageFactory _nodePageFactory;

    public NodesPage(NodesViewModel viewModel, NodePageFactory nodePageFactory)
    {
        InitializeComponent();

        _viewModel = viewModel;
        _nodePageFactory = nodePageFactory;

        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        try
        {
            await _viewModel.OpenAsync();
        }
        catch (Exception exception)
        {
            _viewModel.Report(exception);
        }
    }

    protected override async void OnDisappearing()
    {
        // base вызывается после остановки: экран уже уходит, обновлять разметку незачем.
        try
        {
            await _viewModel.StopAsync();
        }
        catch (Exception)
        {
            // Остановка опроса при уходе с экрана: показать сообщение уже негде.
        }

        base.OnDisappearing();
    }

    /// <summary>Выбор и открытие файла проекта.</summary>
    private async void OnImportClicked(object? sender, EventArgs e)
    {
        try
        {
            await _viewModel.ImportAsync();
        }
        catch (Exception exception)
        {
            _viewModel.Report(exception);
        }
    }

    /// <summary>
    /// Переход на экран узла.
    /// </summary>
    /// <remarks>
    /// Выделение снимается сразу: иначе строка остаётся подсвеченной после возврата, и
    /// повторный выбор того же узла не поднял бы событие. Страница берётся у фабрики,
    /// а не из <c>Handler.MauiContext</c>: строка вида <c>Handler!.MauiContext!.Services</c>
    /// падала бы с <see cref="NullReferenceException"/> в момент, когда платформенное
    /// представление ещё не подключено.
    /// </remarks>
    private async void OnNodeSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not NodeRow row)
            return;

        if (sender is CollectionView view)
            view.SelectedItem = null;

        try
        {
            var page = _nodePageFactory();
            page.Show(row.Id);

            await Navigation.PushAsync(page);
        }
        catch (Exception exception)
        {
            _viewModel.Report(exception);
        }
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

        try
        {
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
        catch (Exception exception)
        {
            // Сюда попадает и диалог, недоступный в фоне, и сбой записи в сейф.
            _viewModel.Report(exception);
        }
    }
}
