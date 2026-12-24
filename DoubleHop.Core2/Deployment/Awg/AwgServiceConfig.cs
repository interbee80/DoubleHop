using System;
using DoubleHop.Core2.Deployment.Options;

namespace DoubleHop.Core2.Deployment.Awg;

/// <summary>Готовый конфиг AWG-сервиса: где лежит файл и что в нём.</summary>
/// <param name="Interface">Имя интерфейса сервиса на узле A (awg1).</param>
/// <param name="Directory">Каталог интерфейса на узле: в нём конфиг и файл compose.</param>
/// <param name="Path">Путь к файлу конфига на узле.</param>
/// <param name="Content">Содержимое конфига.</param>
/// <param name="Hash">SHA-256 содержимого — по нему шаг понимает, надо ли переписывать файл.</param>
/// <param name="Subnet">
/// Клиентская подсеть сервиса в нормальном виде («10.20.20.0/24»): её же получает туннель
/// в <c>AllowedIPs</c> на стороне B и по ней строится маршрут на A.
/// </param>
public sealed record AwgServiceConfig(
    string Interface,
    string Directory,
    string Path,
    string Content,
    string Hash,
    string Subnet)
{
    /// <summary>Каталог, в который контейнер видит конфиг.</summary>
    public string ContainerConfigPath => $"{Consts.Containers.AwgConfig.TrimEnd('/')}/{Interface}.conf";
}
