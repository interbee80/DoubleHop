using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DoubleHop.App2.ViewModels;
using DoubleHop.Core2.Deployment.Ssh;
using DoubleHop.Core2.Enums;
using DoubleHop.Core2.Storage;
using Microsoft.Win32;

namespace DoubleHop.App2;

public partial class MainWindow : Window
{
    /// <summary>«Сохранить» (Ctrl+S).</summary>
    public static readonly RoutedUICommand SaveProjectCommand =
        new("Сохранить", nameof(SaveProjectCommand), typeof(MainWindow));

    /// <summary>«Сохранить как…» (Ctrl+Shift+S).</summary>
    public static readonly RoutedUICommand SaveProjectAsCommand =
        new("Сохранить как", nameof(SaveProjectAsCommand), typeof(MainWindow));

    /// <summary>«Загрузить…» (Ctrl+O).</summary>
    public static readonly RoutedUICommand OpenProjectCommand =
        new("Загрузить", nameof(OpenProjectCommand), typeof(MainWindow));

    /// <summary>Индекс, с которого в меню «Файл» начинаются динамические «Недавние».</summary>
    private int _recentAnchor;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();

        // Всё, что идёт после разделителя, — история рабочих элементов.
        _recentAnchor = FileMenu.Items.IndexOf(RecentSeparator) + 1;
    }

    private MainViewModel ViewModel => (MainViewModel)DataContext;

    /// <summary>Закрытие окна останавливает фоновый опрос узлов.</summary>
    protected override void OnClosed(EventArgs e)
    {
        ViewModel.Dispose();
        base.OnClosed(e);
    }

    #region Файловые команды

    private void OnSaveProjectExecuted(object sender, ExecutedRoutedEventArgs e) => SaveProject(saveAs: false);

    private void OnSaveProjectAsExecuted(object sender, ExecutedRoutedEventArgs e) => SaveProject(saveAs: true);

    private void OnOpenProjectExecuted(object sender, ExecutedRoutedEventArgs e) => OpenProject();

    private void SaveProject(bool saveAs)
    {
        var path = !saveAs && ViewModel.CurrentProjectPath is { } current ? current : AskSavePath();
        if (path is null)
            return;

        if (!ViewModel.SaveProject(path))
            ShowError("Не удалось сохранить проект", ViewModel.StatusText);
    }

    private void OpenProject()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Загрузить рабочий элемент",
            Filter = "Проект DoubleHop (*.json)|*.json|Все файлы (*.*)|*.*",
            InitialDirectory = EnsureProjectsDirectory(),
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) == true)
            LoadProject(dialog.FileName);
    }

    private void LoadProject(string path)
    {
        if (!ViewModel.LoadProject(path))
            ShowError("Не удалось загрузить проект", ViewModel.StatusText);
    }

    private string? AskSavePath()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Сохранить рабочий элемент",
            Filter = "Проект DoubleHop (*.json)|*.json|Все файлы (*.*)|*.*",
            DefaultExt = ".json",
            AddExtension = true,
            InitialDirectory = EnsureProjectsDirectory(),
            FileName = ViewModel.SuggestedFileName,
        };

        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private string EnsureProjectsDirectory()
    {
        try
        {
            Directory.CreateDirectory(ViewModel.ProjectsDirectory);
        }
        catch (Exception)
        {
            // Каталог недоступен — пусть диалог откроется в последней использованной папке.
        }

        return ViewModel.ProjectsDirectory;
    }

    private void ShowError(string title, string message) =>
        MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    #endregion

    #region Меню

    /// <summary>Перед открытием «Файл» перечитываем историю рабочих элементов.</summary>
    private void OnFileMenuOpened(object sender, RoutedEventArgs e)
    {
        ViewModel.RefreshRecent();

        while (FileMenu.Items.Count > _recentAnchor)
            FileMenu.Items.RemoveAt(FileMenu.Items.Count - 1);

        if (ViewModel.RecentProjects.Count == 0)
        {
            FileMenu.Items.Add(RecentPlaceholder);
            return;
        }

        foreach (var entry in ViewModel.RecentProjects)
        {
            var item = new MenuItem
            {
                Header = entry.DisplayName + "   ·   " + Path.GetFileName(entry.Path),
                ToolTip = entry.Path,
                Tag = entry.Path,
            };

            item.Click += OnRecentProjectClick;
            FileMenu.Items.Add(item);
        }
    }

    private void OnRecentProjectClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string path })
            LoadProject(path);
    }

    private void OnAddNodeClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: ProtocolType key })
            ViewModel.AddNode(key);
    }

    /// <summary>«Файл → Настройки…»: диалог правит глобальные настройки (<see cref="ConfigModel"/>).</summary>
    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(ViewModel.Config) { Owner = this };

        if (window.ShowDialog() == true)
            ViewModel.StatusText = "настройки сохранены";
    }

    /// <summary>«Пайп → Проверка узлов…»: подготовка узлов (SSH, docker) с показом графа.</summary>
    private void OnPipeCheckClick(object sender, RoutedEventArgs e)
    {
        // Таймауты подбирает модель окна: подключение — как на полотне, команды — минутами,
        // иначе установка docker обрывалась бы по таймауту.
        var window = new PipeWindow(ViewModel.ProjectViewModel) { Owner = this };

        window.Show();
    }

    #endregion
}
