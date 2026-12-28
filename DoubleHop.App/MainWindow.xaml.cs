using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DoubleHop.App.Localization;
using DoubleHop.App.ViewModels;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Localization;
using DoubleHop.Core.Storage;
using Microsoft.Win32;
using DoubleHop.App.Interop;


namespace DoubleHop.App;

public partial class MainWindow : Window
{
    /// <summary>«Сохранить» (Ctrl+S).</summary>
    /// <remarks>
    /// Текст команды берётся из файла языка один раз, при инициализации типа. В меню он не
    /// показывается (заголовки пунктов заданы привязками <c>{loc:Tr}</c> и переживают смену
    /// языка), поэтому «застывший» текст команды ни на что не влияет.
    /// </remarks>
    public static readonly RoutedUICommand SaveProjectCommand =
        new(Localizer.T("Main.Command.Save"), nameof(SaveProjectCommand), typeof(MainWindow));

    /// <summary>«Сохранить как…» (Ctrl+Shift+S).</summary>
    public static readonly RoutedUICommand SaveProjectAsCommand =
        new(Localizer.T("Main.Command.SaveAs"), nameof(SaveProjectAsCommand), typeof(MainWindow));

    /// <summary>«Загрузить…» (Ctrl+O).</summary>
    public static readonly RoutedUICommand OpenProjectCommand =
        new(Localizer.T("Main.Command.Open"), nameof(OpenProjectCommand), typeof(MainWindow));

    /// <summary>Индекс, с которого в меню «Файл» начинаются динамические «Недавние».</summary>
    private int _recentAnchor;

    public MainWindow()
    {
        InitializeComponent();


        // Заголовок окна — в тон тёмной теме: системный светлый «отрезает» окно от содержимого.
        this.UseDarkTitleBar();
      
        // Хранилище одно на процесс: язык из него прочитан в App.OnStartup, история — здесь.
        DataContext = new MainViewModel(App.Store);

        // Всё, что идёт после разделителя, — история рабочих элементов.
        _recentAnchor = FileMenu.Items.IndexOf(RecentSeparator) + 1;

        Localizer.LanguageChanged += OnLanguageChanged;
        RefreshLanguageButton();

        // Проект, открытый при старте, мог не сохранить историю: LoadProject в конструкторе
        // модели диалог показать не может, поэтому говорим об этом, когда окно уже на экране.
        // Один раз: Loaded приходит и повторно (например, после скрытия и показа окна),
        // а одно и то же предупреждение дважды — шум.
        void OnLoadedForWorkspace(object sender, RoutedEventArgs e)
        {
            Loaded -= OnLoadedForWorkspace;
            ShowWorkspaceWarning();
        }

        Loaded += OnLoadedForWorkspace;
    }

    private MainViewModel ViewModel => (MainViewModel)DataContext;

    /// <summary>Закрытие окна останавливает фоновый опрос узлов и снимает подписку на язык.</summary>
    protected override void OnClosed(EventArgs e)
    {
        Localizer.LanguageChanged -= OnLanguageChanged;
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
        {
            ShowError(Localizer.T("Dialog.Project.SaveFailed"), ViewModel.StatusText);
            return;
        }

        ShowWorkspaceWarning();
    }

    private void OpenProject()
    {
        var dialog = new OpenFileDialog
        {
            Title = Localizer.T("Dialog.Project.Open.Title"),
            Filter = Localizer.T("Dialog.Project.Filter"),
            InitialDirectory = EnsureProjectsDirectory(),
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) == true)
            LoadProject(dialog.FileName);
    }

    private void LoadProject(string path)
    {
        if (!ViewModel.LoadProject(path))
        {
            ShowError(Localizer.T("Dialog.Project.LoadFailed"), ViewModel.StatusText);
            return;
        }

        ShowWorkspaceWarning();
    }

    /// <summary>
    /// Показывает, что проект в порядке, а настройки не записались.
    /// </summary>
    /// <remarks>
    /// Отдельный заголовок и отдельный повод: файл проекта уже загружен или сохранён, и
    /// заголовок «Не удалось загрузить проект» отправлял бы чинить не тот файл. Молчаливая
    /// неудача тоже не годится: без неё история тихо перестаёт пополняться.
    /// </remarks>
    private void ShowWorkspaceWarning()
    {
        if (ViewModel.WorkspaceProblem.Length > 0)
            ShowError(Localizer.T("Dialog.Workspace.NotSaved"), ViewModel.WorkspaceProblem);
    }

    private string? AskSavePath()
    {
        var dialog = new SaveFileDialog
        {
            Title = Localizer.T("Dialog.Project.Save.Title"),
            Filter = Localizer.T("Dialog.Project.Filter"),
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
            ViewModel.StatusText = Localizer.T("Main.Status.SettingsSaved");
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

    #region Язык

    /// <summary>
    /// Клик по флагу: список всех загруженных языков, текущий отмечен.
    /// </summary>
    /// <remarks>
    /// Список, а не переключение «по кругу»: языков может быть сколько угодно, и при трёх
    /// и более клик наугад перестаёт работать. Пункты строятся из
    /// <see cref="Localizer.Available"/>, поэтому новый <c>de.json</c> в папке <c>Languages</c>
    /// появляется здесь сам, без правки кода.
    /// </remarks>
    private void OnLanguageButtonClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = LanguageButton,
            Placement = PlacementMode.Bottom,
        };

        foreach (var language in Localizer.Available)
        {
            var item = new MenuItem
            {
                Header = BuildLanguageHeader(language),
                Tag = language.Code,
                IsCheckable = true,
                IsChecked = string.Equals(language.Code, Localizer.Current.Code, StringComparison.OrdinalIgnoreCase),
            };

            item.Click += OnLanguageItemClick;
            menu.Items.Add(item);
        }

        if (menu.Items.Count == 0)
            menu.Items.Add(new MenuItem { Header = Localizer.T("Language.None"), IsEnabled = false });

        LanguageButton.ContextMenu = menu;
        menu.IsOpen = true;
    }

    /// <summary>Строка списка: флаг 16×16 и самоназвание языка (<c>English</c>, <c>Русский</c>).</summary>
    private static StackPanel BuildLanguageHeader(LanguageInfo language)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };

        var slot = new Border
        {
            Width = 16,
            Height = 16,
            CornerRadius = new CornerRadius(2),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ClipToBounds = true,
        };

        // Флаг хранится 32×32, а показывается в слоте 16×16: HighQuality нужен, иначе
        // на масштабе 150–200 % уменьшенная картинка мылится.
        RenderOptions.SetBitmapScalingMode(slot, BitmapScalingMode.HighQuality);

        if (FlagImage.FromDataUri(language.FlagDataUri) is { } image)
        {
            slot.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        }
        else
        {
            slot.Background = LanguageLettersFallbackBackground();
            slot.Child = new TextBlock
            {
                Text = ShortCode(language.Code),
                FontSize = 8,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        row.Children.Add(slot);
        row.Children.Add(new TextBlock
        {
            Text = language.Name,
            VerticalAlignment = VerticalAlignment.Center,
        });

        return row;
    }

    /// <summary>Выбор языка: применяется сразу ко всем окнам, затем сохраняется на будущий запуск.</summary>
    private void OnLanguageItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string code } && Localizer.SetLanguage(code))
            ViewModel.RememberLanguage(code);
    }

    /// <summary>
    /// Флаг на кнопке: картинка из файла языка, а если её нет или она битая — буквы кода.
    /// </summary>
    private void RefreshLanguageButton()
    {
        var language = Localizer.Current;
        RenderOptions.SetBitmapScalingMode(LanguageFlag, BitmapScalingMode.HighQuality);

        if (FlagImage.FromDataUri(language.FlagDataUri) is { } image)
        {
            LanguageFlag.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            LanguageLetters.Visibility = Visibility.Collapsed;
            return;
        }

        LanguageFlag.Background = LanguageLettersFallbackBackground();
        LanguageLetters.Text = ShortCode(language.Code);
        LanguageLetters.Visibility = Visibility.Visible;
    }

    /// <summary>Фон заглушки: нейтральная плашка вместо флага.</summary>
    private static Brush LanguageLettersFallbackBackground() =>
        new SolidColorBrush(Color.FromRgb(0x3A, 0x40, 0x4B));

    /// <summary>Две буквы кода для заглушки: <c>ru</c> → <c>RU</c>.</summary>
    private static string ShortCode(string code) =>
        code.Length <= 2 ? code.ToUpperInvariant() : code[..2].ToUpperInvariant();

    /// <summary>
    /// Смена языка: подписи в разметке обновляет сам <see cref="Loc"/>, здесь — только флаг.
    /// </summary>
    /// <remarks>
    /// Флаг не привязан к разметке: он приходит картинкой из файла языка, а не строкой перевода.
    /// Уведомление может прийти из фонового потока, поэтому обновление маршалится в диспетчер.
    /// </remarks>
    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess())
            RefreshLanguageButton();
        else
            Dispatcher.Invoke(RefreshLanguageButton);
    }

    #endregion

    #region Донаты

    /// <summary>
    /// Платформы для донатов: название для меню и адрес, который откроется в браузере.
    /// </summary>
    /// <remarks>
    /// Список намеренно вшит в код: платформ единицы, меняются они редко, и держать их
    /// в файле проекта незачем — реквизиты не относятся к данным схемы. Порядок значим:
    /// первый пункт в меню — основной. Названия платформ — бренды, поэтому не переводятся.
    /// </remarks>
    private static readonly (string Name, string Url)[] DonatePlatforms =
    [
        ("Donatty", "https://donatty.com/theinterv"),
        ("Lava", "https://app.lava.top/2956021710"),
    ];

    /// <summary>
    /// Клик по кнопке донатов: список платформ, как у кнопки языка.
    /// </summary>
    /// <remarks>
    /// Список собирается из <see cref="DonatePlatforms"/> и пересобирается при каждом открытии:
    /// пунктов мало, а так не нужно следить за актуальностью однажды построенного меню.
    /// </remarks>
    private void OnDonateButtonClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = DonateButton,
            Placement = PlacementMode.Bottom,
        };

        foreach (var (name, url) in DonatePlatforms)
        {
            var item = new MenuItem
            {
                Header = name,
                ToolTip = url,
                Tag = url,
            };

            item.Click += OnDonatePlatformClick;
            menu.Items.Add(item);
        }

        DonateButton.ContextMenu = menu;
        menu.IsOpen = true;
    }

    /// <summary>Выбор платформы: адрес открывается системным браузером.</summary>
    /// <remarks>
    /// <c>UseShellExecute</c> обязателен: без него <see cref="Process.Start(string)"/> пытается
    /// запустить файл как программу и падает на https-адресе. Неудачу показываем тем же текстом,
    /// что и шаринг ссылок, — отдельный ключ здесь ничего не добавит.
    /// </remarks>
    private void OnDonatePlatformClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string url })
            return;

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                Localizer.F("Share.Link.OpenFailed", ("message", exception.Message)),
                Localizer.T("Share.Link.Title"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    #endregion
}
