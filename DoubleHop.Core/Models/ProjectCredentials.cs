using System;
using System.Collections.Generic;
using System.Linq;
using DoubleHop.Core.Enums;

namespace DoubleHop.Core.Models;

/// <summary>Узел, которому нужен пароль, введённый заново на этом устройстве.</summary>
/// <param name="Node">Сам узел: из него берутся имя и адрес для подписи.</param>
/// <param name="MissingRootPassword">
/// Не хватает пароля root для sudo, а не пароля SSH. Пароль SSH при этом уже есть —
/// на Android это частый случай, когда проект пришёл с настольной машины.
/// </param>
public sealed record NodeCredentialGap(VpsViewModels Node, bool MissingRootPassword);

/// <summary>
/// Каким узлам проекта доступ по SSH закрыт на этом устройстве.
/// </summary>
/// <remarks>
/// <para>
/// Пароли в файле проекта закрыты провайдером той платформы, которая их сохраняла: на Windows
/// это DPAPI, на Android — Keystore. Проект, пришедший с компьютера, на телефоне открывается,
/// но <see cref="SshAccess.Password"/> у него пуст, а <see cref="SshAccess.IsPasswordUnavailable"/>
/// истинно. Подключение с пустым паролем закончится отказом узла, и без объяснения это выглядит
/// как «приложение сломано».
/// </para>
/// <para>
/// Поэтому экран показывает список таких узлов и просит пароль: после ввода
/// <see cref="SshAccess.Password"/> перезакрывает значение провайдером устройства, и узел
/// начинает опрашиваться. Пейлоад чужой платформы при этом не затирается — файл проекта
/// по-прежнему открывается на компьютере.
/// </para>
/// <para>
/// Отбор живёт в ядре, а не в разметке: правило «кому нужен пароль» одинаково на всех
/// платформах и проверяется тестами без устройства.
/// </para>
/// </remarks>
public static class ProjectCredentials
{
    /// <summary>
    /// Узлы, которым нужен ввод пароля: не хватает пароля SSH или пароля root для sudo.
    /// </summary>
    /// <remarks>
    /// Узлы без адреса пропускаются: подключаться некуда, и просить пароль бессмысленно —
    /// об этом скажет проверка конфигурации, а не этот список. Узлы с входом по ключу тоже
    /// пропускаются: пароль им не нужен, если не требуется sudo с паролем.
    /// </remarks>
    public static IReadOnlyList<NodeCredentialGap> Gaps(ProjectViewModel? project)
    {
        if (project is null)
            return [];

        var gaps = new List<NodeCredentialGap>();

        foreach (var node in project.Vps)
        {
            if (string.IsNullOrWhiteSpace(node.ClientAddress))
                continue;

            if (node.Ssh is not { } access)
                continue;

            // Пароль SSH недоступен — он нужен обязательно, чем бы ни был вход.
            if (access.IsPasswordUnavailable)
            {
                gaps.Add(new NodeCredentialGap(node, false));
                continue;
            }

            // Пароль root нужен только там, где sudo его спрашивает; при пустом пароле SSH
            // (вход по ключу) подключение и так не поднимут — этот случай закрыт выше.
            if (access.IsRootPasswordUnavailable)
                gaps.Add(new NodeCredentialGap(node, true));
        }

        return gaps;
    }

    /// <summary>
    /// Нужен ли пароль хотя бы одному узлу: экран по этому признаку показывает предупреждение.
    /// </summary>
    public static bool AnyMissing(ProjectViewModel? project) => Gaps(project).Count > 0;

    /// <summary>
    /// Может ли узел подключиться прямо сейчас: есть чем аутентифицироваться.
    /// </summary>
    /// <remarks>
    /// Для входа по паролю нужен непустой пароль; для ключа — путь к ключу. Узел, у которого
    /// пароль закрыт чужой платформой, формально «настроен», но подключиться не сможет —
    /// именно поэтому проверка идёт по фактическому значению, а не по виду аутентификации.
    /// </remarks>
    public static bool CanConnect(VpsViewModels node)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (node.Ssh is not { } access)
            return false;

        return access.AuthMethod switch
        {
            SshAuthMethod.Password => !string.IsNullOrEmpty(access.Password),
            SshAuthMethod.PrivateKey => !string.IsNullOrWhiteSpace(access.PrivateKeyPath),
            _ => !string.IsNullOrEmpty(access.Password) || !string.IsNullOrWhiteSpace(access.PrivateKeyPath),
        };
    }
}
