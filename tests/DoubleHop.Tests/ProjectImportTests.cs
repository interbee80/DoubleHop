using System;
using System.IO;
using DoubleHop.Core.Models;
using DoubleHop.Core.Serialization;
using DoubleHop.Core.Storage;

namespace DoubleHop.Tests;

/// <summary>
/// Импорт проекта на телефоне: чужой файл принимается, копируется и открывается.
/// </summary>
/// <remarks>
/// Проверяется то, чем пользуется мобильный экран: разбор содержимого, отказ на чужом файле,
/// раскладка копии по рабочему каталогу и то, что прошлый импорт не затирается. Устройство
/// и MAUI для этого не нужны — вся логика в <see cref="ProjectImport"/>.
/// </remarks>
public sealed class ProjectImportTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "doublehop-import-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Временный каталог: не убрали — не повод ронять набор.
        }
    }

    private WorkspaceStore Store() => new(Path.Combine(_root, "workspace"));

    /// <summary>Проект с одним узлом — минимальный файл, который должен приниматься.</summary>
    private static string ProjectJson(string name = "Test", string address = "198.51.100.10")
    {
        var project = new ProjectViewModel { Name = name };
        project.AllNodes.Add(new VpsViewModels { Title = name, PublicAddress = address });

        return ProjectFile.ToJson(project);
    }

    [Fact]
    [Trait("Purpose", "Файл проекта разбирается без диска: приём содержимого отдельно от копирования")]
    public void ParsesProjectText()
    {
        Assert.True(ProjectImport.TryParse(ProjectJson(), out var project, out var problem));
        Check.Equal("", problem, "причина отказа пуста при успехе");
        Check.NotNull(project, "проект прочитан");
        Check.Equal(1, project!.Vps.Length, "узел на месте");
    }

    [Fact]
    [Trait("Purpose", "Пустой файл — отказ с текстом, а не исключение")]
    public void EmptyContentIsRejected()
    {
        Assert.False(ProjectImport.TryParse("   ", out var project, out var problem));

        Assert.Null(project);
        Assert.False(string.IsNullOrWhiteSpace(problem), "причина названа словами");
    }

    [Fact]
    [Trait("Purpose", "Чужой JSON не принимается за проект: сериализатор иначе молча вернул бы пустой проект")]
    public void ForeignJsonIsRejected()
    {
        // Пустой объект сериализатор принимает и отдаёт из него проект без узлов —
        // отличить его от настоящего файла можно только по обязательным полям схемы.
        Assert.False(ProjectImport.TryParse("{}", out _, out var emptyProblem));
        Assert.False(string.IsNullOrWhiteSpace(emptyProblem), "причина названа словами");

        Assert.False(ProjectImport.TryParse("""{"Something":"else"}""", out _, out var foreignProblem));
        Assert.False(string.IsNullOrWhiteSpace(foreignProblem), "причина названа словами");

        // Массив — тоже не проект, хотя и валидный JSON.
        Assert.False(ProjectImport.TryParse("[1,2,3]", out _, out var arrayProblem));
        Assert.False(string.IsNullOrWhiteSpace(arrayProblem), "причина названа словами");

        // Битый JSON — отказ с тем же понятным текстом, а не исключение.
        Assert.False(ProjectImport.TryParse("{ не json", out _, out var brokenProblem));
        Assert.False(string.IsNullOrWhiteSpace(brokenProblem), "причина названа словами");
    }

    [Fact]
    [Trait("Purpose", "Проект без единого узла принимается: это настоящий файл, просто пока пустой")]
    public void EmptyProjectIsAccepted()
    {
        var json = ProjectFile.ToJson(new ProjectViewModel());

        Assert.True(ProjectImport.TryParse(json, out var project, out var problem), problem);
        Check.Equal(0, project!.Vps.Length, "узлов пока нет");
    }

    [Fact]
    [Trait("Purpose", "Файл с комментарием и висячей запятой принимается: основная загрузка его тоже читает")]
    public void TolerantJsonIsAccepted()
    {
        // Файл пришёл извне и его правили руками: ProjectFile.Options такие послабления
        // разрешает, поэтому предохранитель не должен быть строже основной загрузки.
        var json = ProjectFile.ToJson(new ProjectViewModel());

        var withComment = "// правлено руками\n" + json;

        Assert.True(ProjectImport.TryParse(withComment, out _, out var commentProblem), commentProblem);

        // Висячая запятая: добавляем её после последнего свойства.
        var withComma = json.TrimEnd().TrimEnd('}') + ",\n}";
        Assert.True(ProjectImport.TryParse(withComma, out _, out var commaProblem), commaProblem);
    }

    [Fact]
    [Trait("Purpose", "Имена полей в другом регистре принимаются: модель читает их без учёта регистра")]
    public void CaseInsensitivePropertyNamesAreAccepted()
    {
        var json = """{"schemaversion":"3.0.0","vps":[],"tunnels":[],"services":[]}""";

        Assert.True(ProjectImport.TryParse(json, out var project, out var problem), problem);
        Check.Equal(0, project!.Vps.Length, "узлов нет");
    }

    [Fact]
    [Trait("Purpose", "Слишком большой файл отвергается с понятной причиной, а не читается целиком")]
    public void OversizedFileIsRejected()
    {
        // Проект — десятки килобайт; предел защищает от выбранного «не того» файла.
        var oversized = new string('x', ProjectImport.MaxBytes + 1);

        var result = ProjectImport.ImportText(oversized, "big", Store());

        Assert.False(result.Success);
        Assert.False(string.IsNullOrWhiteSpace(result.Problem), "причина названа словами");
        Assert.Null(result.Path);
    }

    [Fact]
    [Trait("Purpose", "Принятый проект копируется в рабочий каталог: исходный файл можно удалить")]
    public void CopiesIntoWorkspace()
    {
        var store = Store();

        var result = ProjectImport.ImportText(ProjectJson(), "my-project", store);

        Assert.True(result.Success, result.Problem);
        Check.NotNull(result.Path, "путь копии");
        Assert.True(File.Exists(result.Path!), "копия на диске");
        Assert.StartsWith(store.ProjectsDirectory, result.Path!, StringComparison.Ordinal);

        // Копия открывается тем же разбором, что и любая другая: файл полноценный.
        var reopened = ProjectFile.Load(result.Path!);
        Check.Equal("Test", reopened.Name, "имя проекта пережило копирование");
    }

    [Fact]
    [Trait("Purpose", "Повторный импорт одноимённого файла не затирает прошлый")]
    public void RepeatedImportDoesNotOverwrite()
    {
        var store = Store();

        var first = ProjectImport.ImportText(ProjectJson("One"), "project", store);
        var second = ProjectImport.ImportText(ProjectJson("Two"), "project", store);

        Assert.True(first.Success, first.Problem);
        Assert.True(second.Success, second.Problem);
        Assert.NotEqual(first.Path, second.Path);

        // Первый проект остался нетронутым — на телефоне его могли уже править.
        Check.Equal("One", ProjectFile.Load(first.Path!).Name, "первый файл не перезаписан");
        Check.Equal("Two", ProjectFile.Load(second.Path!).Name, "второй файл рядом");
    }

    [Fact]
    [Trait("Purpose", "Пустое имя файла не превращается в файл без имени")]
    public void EmptyNameGetsFallback()
    {
        var store = Store();

        var result = ProjectImport.ImportText(ProjectJson(), "", store);

        Assert.True(result.Success, result.Problem);
        Check.Equal("doublehop.json", Path.GetFileName(result.Path!), "запасное имя");
    }

    [Fact]
    [Trait("Purpose", "Нечитаемый путь — отказ, а не исключение: файл мог исчезнуть из чужого приложения")]
    public void MissingFileIsRejected()
    {
        var result = ProjectImport.Import(Path.Combine(_root, "нет-такого.json"), Store());

        Assert.False(result.Success);
        Assert.False(string.IsNullOrWhiteSpace(result.Problem), "причина названа словами");
    }
}
