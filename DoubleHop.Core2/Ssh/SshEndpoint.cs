using System;
using DoubleHop.Core2.Models;

namespace DoubleHop.Core2.Ssh;

/// <summary>
/// Куда и под кем подключаться: адрес, порт и пользователь, собранные из
/// <see cref="SshAccess"/> и адреса узла.
/// </summary>
/// <remarks>
/// Правило одно на весь проект: <see cref="SshAccess.Host"/> переопределяет публичный адрес
/// узла, порт по умолчанию 22, пользователь по умолчанию root. Порт можно указать и прямо
/// в адресе («host:2222») — тогда он важнее настройки. Этим же правилом пользуется опрос
/// доступности (<c>HostMonitor</c>), чтобы «жив ли узел» и «можно ли на него зайти»
/// отвечали про один и тот же порт.
/// </remarks>
public sealed record SshEndpoint(string Host, int Port, string User)
{
    /// <summary>Порт SSH по умолчанию.</summary>
    public const int DefaultPort = 22;

    /// <summary>Пользователь по умолчанию, если в настройках доступа он пуст.</summary>
    public const string DefaultUser = "root";

    /// <summary>
    /// Собирает параметры подключения из узла VPS. <c>false</c> — адреса нет
    /// (узел только создан), подключаться некуда.
    /// </summary>
    public static bool TryFrom(VpsViewModels node, out SshEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(node);

        // Приоритет у SSH-адреса: он переопределяет публичный, если задан. Правило живёт
        // в модели узла, чтобы подключение, ссылки клиентам и проверка доступности
        // не разъезжались между собой.
        var address = node.ClientAddress;

        if (string.IsNullOrWhiteSpace(address))
        {
            endpoint = new SshEndpoint("", DefaultPort, DefaultUser);
            return false;
        }

        address = address.Trim();

        var port = node.Ssh is { Port: > 0 } ssh ? ssh.Port : DefaultPort;

        var user = node.Ssh?.User;
        user = string.IsNullOrWhiteSpace(user) ? DefaultUser : user.Trim();

        // «хост:порт» разбирается через Uri: так не путаются домен с портом и IPv6-литерал,
        // который иначе пришлось бы резать по двоеточию вручную.
        if (Uri.TryCreate("tcp://" + address, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
        {
            // Порт берём из строки только если он там действительно указан:
            // у адреса без порта Uri.Port равен -1, и это не повод потерять порт из настроек.
            if (uri.Port > 0)
                port = uri.Port;

            endpoint = new SshEndpoint(uri.Host, port, user);
            return true;
        }

        endpoint = new SshEndpoint(address, port, user);
        return true;
    }

    /// <summary>«root@10.0.0.1:22» — для журнала и сообщений об ошибках.</summary>
    public override string ToString() => $"{User}@{Host}:{Port}";
}
