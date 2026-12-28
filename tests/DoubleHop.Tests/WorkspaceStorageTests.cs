using System;
using System.IO;
using System.Linq;
using DoubleHop.Core.Storage;

namespace DoubleHop.Tests;

/// <summary>
/// Файл настроек недоступен: проект при этом в порядке, а сообщение должно называть
/// именно тот файл, который не записался.
/// </summary>
/// <remarks>
/// <para>
/// Разбор исходного дефекта: <c>settings.json</c> оказался доступен только для чтения,
/// загрузка проекта прочитала файл проекта и показала его, а <see cref="WorkspaceStore.Remember"/>
/// бросил <see cref="UnauthorizedAccessException"/>. Верхний обработчик принял это за ошибку
/// загрузки проекта и написал «не удалось загрузить проект», хотя дело было в истории.
/// </para>
/// <para>
/// Проверяется поведение на настоящем файле: атрибут «только чтение» — тот самый отказ
/// доступа, который не зависит от прав пользователя (ACL) и воспроизводится в любом профиле.
/// </para>
/// </remarks>
public sealed class WorkspaceStorageTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "doublehop-workspace-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (!Directory.Exists(_root))
                return;

            // Атрибут «только чтение» не даст удалить файл: снимаем его со всего, что создали.
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);

            Directory.Delete(_root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Временный каталог: не убрали — не повод ронять набор.
        }
    }

    private WorkspaceStore Store() => new(Path.Combine(_root, "workspace"));

    /// <summary>Делает settings.json недоступным для записи и возвращает путь к нему.</summary>
    private static string LockSettings(WorkspaceStore store)
    {
        Directory.CreateDirectory(store.Directory);
        File.WriteAllText(store.SettingsPath, "{}");
        File.SetAttributes(store.SettingsPath, FileAttributes.ReadOnly);

        return store.SettingsPath;
    }

    private static void UnlockSettings(string path) => File.SetAttributes(path, FileAttributes.Normal);

    [Fact]
    [Trait("Purpose", "Отказ записи настроек называет файл настроек, а не проект, и хранит исходную причину")]
    public void FailedSaveNamesTheSettingsFile()
    {
        var store = Store();
        var settings = LockSettings(store);

        try
        {
            var exception = Assert.Throws<WorkspaceStorageException>(
                () => store.Remember(Path.Combine(store.ProjectsDirectory, "DOUBLE_HOP.json"), "DoubleHop"));

            Check.Equal(settings, exception.Path, "путь из исключения");
            Assert.Contains(settings, exception.Message, StringComparison.Ordinal);
            Assert.Contains("settings.json", exception.Message, StringComparison.Ordinal);
            Assert.NotNull(exception.InnerException);

            // Причина остаётся внутри: по ней человеку и надо объяснять, что чинить.
            Assert.True(exception.InnerException is UnauthorizedAccessException or IOException,
                "исходная причина сохранена: " + exception.InnerException);
        }
        finally
        {
            UnlockSettings(settings);
        }
    }

    [Fact]
    [Trait("Purpose", "Каталог настроек, занятый файлом, — та же ошибка с путём, а не сырое исключение")]
    public void DirectoryFailureIsWrappedToo()
    {
        Directory.CreateDirectory(_root);

        // На месте каталога настроек лежит файл: CreateDirectory не сможет его создать.
        var blocked = Path.Combine(_root, "workspace");
        File.WriteAllText(blocked, "not a directory");

        var store = new WorkspaceStore(blocked);
        var exception = Assert.Throws<WorkspaceStorageException>(() => store.Save());

        Check.Equal(store.SettingsPath, exception.Path, "путь из исключения");
        Assert.NotNull(exception.InnerException);

        var inner = exception.InnerException!;
        Assert.True(inner is IOException or UnauthorizedAccessException,
            "исходная причина — ошибка ввода-вывода: " + inner);
    }

    [Fact]
    [Trait("Purpose", "TryRemember не бросает: проект уже открыт, причина отказа возвращается словами")]
    public void TryRememberReportsInsteadOfThrowing()
    {
        var store = Store();
        var settings = LockSettings(store);
        var project = Path.Combine(store.ProjectsDirectory, "DOUBLE_HOP.json");

        try
        {
            var problem = store.TryRemember(project, "DoubleHop");

            Assert.False(string.IsNullOrWhiteSpace(problem), "причина названа словами");
            Assert.Contains(settings, problem, StringComparison.Ordinal);

            // Состояние в памяти уже изменилось: проект остаётся открытым, а не теряется
            // из-за того, что историю не удалось сохранить на диск.
            Check.Equal(Path.GetFullPath(project), store.Settings.LastProjectPath, "последний проект в памяти");
        }
        finally
        {
            UnlockSettings(settings);
        }
    }

    [Fact]
    [Trait("Purpose", "Успешный TryRemember молчит и сохраняет историю так же, как Remember")]
    public void TryRememberReturnsEmptyWhenSaved()
    {
        var store = Store();
        var project = Path.Combine(store.ProjectsDirectory, "DOUBLE_HOP.json");
        Directory.CreateDirectory(store.ProjectsDirectory);
        File.WriteAllText(project, "{}");

        var problem = store.TryRemember(project, "DoubleHop");

        Check.Equal("", problem, "отказ пуст при успехе");
        Check.Equal(Path.GetFullPath(project), store.Settings.LastProjectPath, "последний проект");

        // Перечитывание с диска: история действительно записана, а не только в памяти.
        var reopened = new WorkspaceStore(store.Directory);
        reopened.Load();

        Check.Equal(Path.GetFullPath(project), reopened.LastExistingProject, "проект открылся бы при следующем старте");
        Check.Equal("DoubleHop", reopened.Settings.Recent.Single().Name, "имя в истории");
    }

    [Fact]
    [Trait("Purpose", "После снятия атрибута «только чтение» история снова записывается — залипшего отказа нет")]
    public void AfterAccessIsRestoredSavingWorksAgain()
    {
        var store = Store();
        var settings = LockSettings(store);
        var project = Path.Combine(store.ProjectsDirectory, "DOUBLE_HOP.json");
        Directory.CreateDirectory(store.ProjectsDirectory);
        File.WriteAllText(project, "{}");

        try
        {
            Assert.False(string.IsNullOrWhiteSpace(store.TryRemember(project, "DoubleHop")), "сперва отказ");
        }
        finally
        {
            UnlockSettings(settings);
        }

        Check.Equal("", store.TryRemember(project, "DoubleHop"), "после снятия атрибута запись удалась");

        var reopened = new WorkspaceStore(store.Directory);
        reopened.Load();
        Check.Equal(Path.GetFullPath(project), reopened.LastExistingProject, "проект в истории на диске");
    }

    [Fact]
    [Trait("Purpose", "Битый settings.json по-прежнему не мешает старту: загрузка отдаёт пустое состояние")]
    public void LoadSurvivesBrokenSettings()
    {
        var store = Store();
        Directory.CreateDirectory(store.Directory);
        File.WriteAllText(store.SettingsPath, "{ не json");

        var settings = store.Load();

        Assert.NotNull(settings);
        Assert.NotNull(settings.Recent);
        Check.Equal(null, settings.LastProjectPath, "последний проект пуст");
    }

    [Fact]
    [Trait("Purpose", "WPF: отказ записи истории не считается ошибкой загрузки проекта и показывается своим заголовком")]
    public void DesktopShowsWorkspaceProblemSeparately()
    {
        var viewModel = File.ReadAllText(Path.Combine(
            RepositoryLayout.Root, "DoubleHop.App", "ViewModels", "MainViewModel.cs"));

        var window = File.ReadAllText(Path.Combine(
            RepositoryLayout.Root, "DoubleHop.App", "MainWindow.xaml.cs"));

        // Настройки записываются только небросающим способом: исключение истории не должно
        // попадать в обработчик, который отвечает за ошибку файла проекта.
        Assert.Contains("_store.TryRemember(", viewModel, StringComparison.Ordinal);
        Assert.DoesNotContain("_store.Remember(", viewModel, StringComparison.Ordinal);

        // Успешный проект, но история не записалась — отдельный статус, а не «ошибка загрузки».
        Assert.Contains("Main.Status.LoadedNoSettings", viewModel, StringComparison.Ordinal);
        Assert.Contains("Main.Status.SavedNoSettings", viewModel, StringComparison.Ordinal);

        // И отдельный диалог: заголовок «не удалось загрузить проект» был бы ложью.
        Assert.Contains("ShowWorkspaceWarning", window, StringComparison.Ordinal);
        Assert.Contains("Dialog.Workspace.NotSaved", window, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Purpose", "Мобильный импорт: отказ записи settings.json не отменяет успешный импорт проекта")]
    public void MobileSessionReportsWorkspaceProblemSeparately()
    {
        var session = File.ReadAllText(Path.Combine(
            RepositoryLayout.Root, "DoubleHop.Mobile", "Services", "ProjectSession.cs"));

        // Сессия не должна бросать из Remember: экран поймал бы это как провал импорта.
        Assert.Contains("Store.TryRemember(", session, StringComparison.Ordinal);
        Assert.DoesNotContain("Store.Remember(", session, StringComparison.Ordinal);
        Assert.Contains("WorkspaceProblem", session, StringComparison.Ordinal);

        // Причина не подменяет Problem прочтения файла проекта — это разные вещи.
        Assert.Contains("public string Problem", session, StringComparison.Ordinal);
    }
}
