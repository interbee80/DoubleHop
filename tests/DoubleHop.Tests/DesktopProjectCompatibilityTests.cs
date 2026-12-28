using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Models;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Serialization;
using DoubleHop.Core.Security;
using DoubleHop.Core.Storage;

namespace DoubleHop.Tests;

/// <summary>
/// Файл проекта настольного приложения принимается мобильным.
/// </summary>
/// <remarks>
/// <para>
/// Самое важное обещание мобильного клиента: проект, сохранённый в WPF, открывается
/// на телефоне. Проверяется именно этот путь — «настольная запись → мобильный импорт»,
/// а не абстрактный round-trip: мобильное приложение читает файл через
/// <see cref="ProjectImport"/>, и если оно окажется строже или мягче основной загрузки,
/// пользователь получит «это не файл проекта» на своём же файле.
/// </para>
/// <para>
/// Тесты консольные и не запускают ни WPF, ни MAUI: оба приложения собирают JSON одним
/// и тем же <see cref="ProjectFile"/>, поэтому «как сохраняет настольное» здесь воспроизводится
/// вызовом того же метода.
/// </para>
/// </remarks>
public sealed class DesktopProjectCompatibilityTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "doublehop-compat", Guid.NewGuid().ToString("N"));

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

    /// <summary>
    /// Проект, максимально похожий на настоящий: узел, туннель и все зарегистрированные
    /// сервисы. Такой файл настольное приложение и сохраняет на диск.
    /// </summary>
    private static ProjectViewModel Realistic()
    {
        var project = new ProjectViewModel { Name = "Домашний" };

        var entry = new VpsViewModels
        {
            Title = "Вход",
            PublicAddress = "198.51.100.10",
        };
        entry.Ssh.Host = "entry.example.com";
        entry.Ssh.Port = 2222;
        entry.Ssh.User = "root";
        entry.Ssh.Password = "пароль-узла";

        var exit = new VpsViewModels
        {
            Title = "Выход",
            PublicAddress = "203.0.113.20",
        };

        project.AllNodes.Add(entry);
        project.AllNodes.Add(exit);

        var tunnel = new TunnelViewModels { Title = "Туннель" };
        tunnel.VpsA = entry;
        tunnel.VpsB = exit;
        project.AllNodes.Add(tunnel);

        foreach (var kind in DoubleHop.Core.Services.ServiceKinds.All)
        {
            var service = kind.Create();
            service.Title = kind.Title;

            project.AllNodes.Add(service);
            service.ServiceRoute = tunnel;
        }

        return project;
    }

    [Fact]
    [Trait("Purpose", "Проект со всеми протоколами, сохранённый как в WPF, импортируется мобильным")]
    public void DesktopProjectIsImported()
    {
        var project = Realistic();

        // Ровно то, что делает настольное приложение при «Сохранить».
        var json = ProjectFile.ToJson(project);

        var result = ProjectImport.ImportText(json, "домашний", Store());

        Assert.True(result.Success, result.Problem);
        Assert.NotNull(result.Project);

        Check.Equal(project.Vps.Length, result.Project!.Vps.Length, "все узлы на месте");
        Check.Equal(project.Tunnels.Length, result.Project.Tunnels.Length, "туннель на месте");
        Check.Equal(project.Services.Length, result.Project.Services.Length, "все сервисы на месте");
    }

    [Fact]
    [Trait("Purpose", "У каждого сервиса после импорта на месте его протокол: тип не подменён базовым")]
    public void ServiceTypesSurviveImport()
    {
        var json = ProjectFile.ToJson(Realistic());

        var result = ProjectImport.ImportText(json, "svc", Store());
        Assert.True(result.Success, result.Problem);

        var expected = DoubleHop.Core.Services.ServiceKinds.All
            .Select(kind => kind.Protocol)
            .OrderBy(protocol => protocol)
            .ToArray();

        var actual = result.Project!.Services
            .Select(service => service.Protocol)
            .OrderBy(protocol => protocol)
            .ToArray();

        Assert.Equal(expected, actual);
    }

    [Fact]
    [Trait("Purpose", "Связи уцелели: сервис знает свой туннель, туннель — свои узлы")]
    public void LinksAreRestoredAfterImport()
    {
        var json = ProjectFile.ToJson(Realistic());

        var project = ProjectImport.ImportText(json, "links", Store()).Project!;

        var tunnel = project.Tunnels.Single();

        Assert.NotNull(tunnel.VpsA);
        Assert.NotNull(tunnel.VpsB);
        Check.Equal("Вход", tunnel.VpsA!.Title, "сторона A связана");
        Check.Equal("Выход", tunnel.VpsB!.Title, "сторона B связана");

        foreach (var service in project.Services)
            Assert.NotNull(service.ServiceRoute);
    }

    [Fact]
    [Trait("Purpose", "Пейлоад секрета с настольной машины сохраняется, а не затирается при импорте")]
    public void SecretPayloadIsPreserved()
    {
        // Провайдер-заглушка «настольного»: закрывает своей схемой.
        SecretBox.Use(new DesktopBox());

        var project = Realistic();
        var json = ProjectFile.ToJson(project);

        var imported = ProjectImport.ImportText(json, "secrets", Store()).Project!;
        var node = imported.Vps.Single(item => item.Title == "Вход");

        // На телефоне секрет не раскрывается, но пейлоад обязан остаться целым:
        // иначе открытие проекта на телефоне уничтожило бы пароль на компьютере.
        Assert.False(node.Ssh.IsPasswordUnavailable, "свой пейлоад раскрывается");

        SecretBox.Reset();
    }

    [Fact]
    [Trait("Purpose", "Чужой пейлоад (DPAPI с ПК) не роняет импорт, а помечается «нужен пароль»")]
    public void ForeignSecretDoesNotBreakImport()
    {
        // Порядок важен: пейлоад создаётся в момент присваивания пароля, то есть
        // провайдером той машины, которая проект сохраняла. Сначала «настольная»,
        // и только потом «телефонная» — иначе файл получился бы с телефонной схемой
        // и никакого чужого секрета в нём не было бы.
        SecretBox.Use(new DesktopBox());
        var json = ProjectFile.ToJson(Realistic());

        // Импорт уже на телефоне: стоит Keystore, и пейлоад настольной машины им не раскрывается.
        SecretBox.Use(new MobileBox("keystore"));

        var imported = ProjectImport.ImportText(json, "foreign", Store()).Project!;
        var node = imported.Vps.Single(item => item.Title == "Вход");

        Assert.True(node.Ssh.IsPasswordUnavailable, "нужен пароль на этом устройстве");
        Check.Equal("dpapi:СЕКРЕТ", node.Ssh.PasswordPayload, "пейлоад сохранён как есть");

        // И это ровно тот узел, который мобильный экран попросит ввести.
        var gaps = ProjectCredentials.Gaps(imported);
        Check.Equal(1, gaps.Count, "один узел требует пароль");

        SecretBox.Reset();
    }

    [Fact]
    [Trait("Purpose", "Файл, сохранённый настольным приложением, читается и с диска, а не только из строки")]
    public void DesktopFileOnDiskIsImported()
    {
        // Мобильный импорт читает файл через поток (SAF), но путь тоже должен работать:
        // им пользуется ProjectImport.Import для уже скопированного файла.
        var path = Path.Combine(_root, "desktop.json");
        Directory.CreateDirectory(_root);

        var project = Realistic();
        ProjectFile.Save(project, path);

        var result = ProjectImport.Import(path, Store());

        Assert.True(result.Success, result.Problem);
        Check.Equal(project.Services.Length, result.Project!.Services.Length, "сервисы на месте");
    }

    [Fact]
    [Trait("Purpose", "Сканер не проходит вхолостую: в проверочном проекте действительно все протоколы")]
    public void FixtureCoversEveryProtocol()
    {
        var project = Realistic();

        Assert.True(project.Services.Length >= 5, $"сервисов собрано: {project.Services.Length}");
        Assert.NotEmpty(project.Vps);
        Assert.NotEmpty(project.Tunnels);
    }

    /// <summary>Провайдер «настольной машины»: своя схема, значение раскрывается.</summary>
    private sealed class DesktopBox : ISecretBox
    {
        public string Scheme => "dpapi";

        public string Protect(string plain) => string.IsNullOrEmpty(plain) ? "" : "dpapi:СЕКРЕТ";

        public bool TryUnprotect(string payload, out string plain)
        {
            plain = "";

            if (!payload.StartsWith("dpapi:", StringComparison.Ordinal))
                return false;

            plain = "раскрытый-секрет";
            return true;
        }
    }

    /// <summary>Провайдер «телефона»: чужие схемы не раскрывает.</summary>
    private sealed class MobileBox(string scheme) : ISecretBox
    {
        public string Scheme => scheme;

        public string Protect(string plain) => string.IsNullOrEmpty(plain) ? "" : scheme + ":ХЕШ";

        public bool TryUnprotect(string payload, out string plain)
        {
            plain = "";

            return payload.StartsWith(scheme + ":", StringComparison.Ordinal)
                ? (plain = "раскрытый-секрет").Length > 0
                : false;
        }
    }
}
