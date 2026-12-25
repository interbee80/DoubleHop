using System;
using System.ComponentModel;
using System.Windows;
using DoubleHop.App.ViewModels;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Deployment.Steps;
using DoubleHop.Core.Models;
using DoubleHop.Core.Localization;
using DoubleHop.App.Interop;

namespace DoubleHop.App;

/// <summary>
/// Окно выполнения пайпа: список шагов с их статусами и кнопки запуска/остановки.
/// </summary>
/// <remarks>
/// <para>
/// Окно немодальное: прогон идёт в фоне, и схему проекта можно смотреть параллельно.
/// При закрытии прогон останавливается — иначе он продолжал бы работать на узлах
/// без единого окна, из которого его можно прервать.
/// </para>
/// <para>
/// Перед стартом окно показывает предупреждение: пайп начинается с удаления контейнеров
/// на серверах. Текст собирает модель прогона — она знает и узлы, и что именно попадёт
/// под удаление.
/// </para>
/// </remarks>
public partial class PipeWindow : Window
{
    private readonly PipeRunViewModel _viewModel;

    /// <param name="project">Проект, узлы которого готовим к развёртыванию.</param>
    /// <param name="options">Настройки шагов; null — значения по умолчанию.</param>
    /// <param name="sshOptions">Таймауты SSH; null — подключение по настройкам, команды 2 минуты.</param>
    public PipeWindow(
        ProjectViewModel project,
        DeploymentOptions? options = null,
        SshSessionsOptions? sshOptions = null)
    {
        InitializeComponent();

        // Заголовок окна — в тон тёмной теме: системный светлый «отрезает» окно от содержимого.
        this.UseDarkTitleBar();

        _viewModel = new PipeRunViewModel(project, options, sshOptions)
        {
            Confirm = AskBeforeStart,
        };

        DataContext = _viewModel;
    }

    /// <summary>
    /// Предупреждение перед запуском: удаление контейнеров на узлах необратимо.
    /// </summary>
    /// <remarks>
    /// «Нет» по умолчанию, а не «да»: случайный Enter при прогоне не должен стирать
    /// работающее развёртывание.
    /// </remarks>
    private bool AskBeforeStart(string message) =>
        MessageBox.Show(this, message, Localizer.T("Pipe.Dialog.BeforeStart"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    protected override void OnClosing(CancelEventArgs e)
    {
        // Закрыли окно — гасим прогон: брошенный пайп продолжил бы работу на узлах.
        if (_viewModel.IsRunning)
            _viewModel.Stop();

        base.OnClosing(e);
    }
}
