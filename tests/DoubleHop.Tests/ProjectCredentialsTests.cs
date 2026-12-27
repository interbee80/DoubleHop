using System;
using System.Linq;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Models;
using DoubleHop.Core.Security;

namespace DoubleHop.Tests;

/// <summary>
/// Узлы, которым на этом устройстве нечем аутентифицироваться.
/// </summary>
/// <remarks>
/// Главный случай — проект, пришедший с настольной машины: пароль в файле закрыт DPAPI,
/// на телефоне он не раскрывается, и подключение обязано быть названо «нужен пароль»,
/// а не молча падать отказом узла.
/// </remarks>
public sealed class ProjectCredentialsTests : IDisposable
{
    public void Dispose() => SecretBox.Reset();

    /// <summary>Проект с одним узлом и заданным доступом.</summary>
    private static ProjectViewModel Project(SshAccess access, string address = "198.51.100.10")
    {
        var project = new ProjectViewModel();
        project.AllNodes.Add(new VpsViewModels { Title = "A", PublicAddress = address, Ssh = access });

        return project;
    }

    [Fact]
    [Trait("Purpose", "Пейлоад чужой платформы означает «нужен пароль SSH», а не тихий отказ подключения")]
    public void ForeignPayloadNeedsPassword()
    {
        // Файл закрыт Windows-провайдером (dpapi), а на телефоне стоит Keystore:
        // чужой пейлоад не раскрывается.
        SecretBox.Use(new FakeBox("keystore"));

        var access = new SshAccess { PasswordPayload = "dpapi:AAAA" };
        var gaps = ProjectCredentials.Gaps(Project(access));

        Check.Equal(1, gaps.Count, "узел требует пароль");
        Assert.False(gaps[0].MissingRootPassword, "не хватает именно пароля SSH");
        Assert.True(access.IsPasswordUnavailable, "признак для интерфейса поднят");
    }

    [Fact]
    [Trait("Purpose", "После ввода пароля узел перестаёт требовать внимание и может подключаться")]
    public void PasswordEntryResolvesGap()
    {
        SecretBox.Use(new FakeBox("keystore"));

        var access = new SshAccess { PasswordPayload = "dpapi:AAAA" };
        var project = Project(access);

        Check.Equal(1, ProjectCredentials.Gaps(project).Count, "сначала пароль нужен");

        access.Password = "введённый-пароль";

        Check.Equal(0, ProjectCredentials.Gaps(project).Count, "пароль больше не нужен");
        Assert.True(ProjectCredentials.CanConnect(project.Vps[0]), "подключение возможно");
    }

    [Fact]
    [Trait("Purpose", "Свой пейлоад не требует ввода: секрет раскрывается на этом же устройстве")]
    public void OwnPayloadNeedsNothing()
    {
        SecretBox.Use(new FakeBox("keystore"));

        var access = new SshAccess { Password = "секрет" };
        var project = Project(access);

        // Пейлоад свой: значение раскрылось сразу, приглашения быть не должно.
        Assert.False(access.IsPasswordUnavailable, "секрет раскрыт");
        Check.Equal(0, ProjectCredentials.Gaps(project).Count, "пароль не запрашивается");
    }

    [Fact]
    [Trait("Purpose", "Не хватает пароля root для sudo — это отдельное приглашение, а не отказ всего узла")]
    public void MissingRootPasswordIsReportedSeparately()
    {
        SecretBox.Use(new FakeBox("keystore"));

        var access = new SshAccess
        {
            Password = "пароль-ssh",
            RootPasswordPayload = "dpapi:BBBB",
        };

        var gaps = ProjectCredentials.Gaps(Project(access));

        Check.Equal(1, gaps.Count, "узел требует пароль");
        Assert.True(gaps[0].MissingRootPassword, "не хватает пароля root");
    }

    [Fact]
    [Trait("Purpose", "Узел без адреса пропускается: подключаться некуда, об этом скажет проверка конфигурации")]
    public void NodeWithoutAddressIsSkipped()
    {
        SecretBox.Use(new FakeBox("keystore"));

        var access = new SshAccess { PasswordPayload = "dpapi:AAAA" };
        var project = Project(access, address: "   ");

        Check.Equal(0, ProjectCredentials.Gaps(project).Count, "список пуст");
    }

    [Fact]
    [Trait("Purpose", "Вход по ключу без пароля не требует приглашения")]
    public void KeyAuthNeedsNoPassword()
    {
        var access = new SshAccess
        {
            AuthMethod = SshAuthMethod.PrivateKey,
            PrivateKeyPath = "/keys/id_ed25519",
        };

        var project = Project(access);

        Check.Equal(0, ProjectCredentials.Gaps(project).Count, "приглашения нет");
        Assert.True(ProjectCredentials.CanConnect(project.Vps[0]), "подключение возможно ключом");
    }

    [Fact]
    [Trait("Purpose", "Пустой пароль при входе по паролю — подключаться нечем, даже если пейлоад свой")]
    public void EmptyPasswordCannotConnect()
    {
        var access = new SshAccess { AuthMethod = SshAuthMethod.Password, Password = "" };

        Assert.False(ProjectCredentials.CanConnect(new VpsViewModels { Ssh = access }), "подключение невозможно");
    }

    [Fact]
    [Trait("Purpose", "Проекта может не быть вовсе: проверка не падает")]
    public void NullProjectIsSafe()
    {
        Check.Equal(0, ProjectCredentials.Gaps(null).Count, "список пуст");
        Assert.False(ProjectCredentials.AnyMissing(null), "ничего не требуется");
    }

    /// <summary>Провайдер с заданной схемой: изображает чужую или свою платформу.</summary>
    private sealed class FakeBox : ISecretBox
    {
        public FakeBox(string scheme) => Scheme = scheme;

        public string Scheme { get; }

        public string Protect(string plain) => string.IsNullOrEmpty(plain) ? "" : Scheme + ":PROTECTED";

        public bool TryUnprotect(string payload, out string plain)
        {
            plain = "";

            // Чужой пейлоад не раскрывается — ровно как DPAPI-блоб на Android.
            if (!payload.StartsWith(Scheme + ":", StringComparison.Ordinal))
                return false;

            plain = "раскрытый-секрет";
            return true;
        }
    }
}
