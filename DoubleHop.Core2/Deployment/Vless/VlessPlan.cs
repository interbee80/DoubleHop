using System.Collections.Generic;

namespace DoubleHop.Core2.Deployment.Vless;

/// <summary>Готовое описание сервиса VLESS + Reality: где что лежит и что запускать.</summary>
/// <param name="Name">Короткое имя сервиса (из названия) — для каталога.</param>
/// <param name="Directory">Каталог сервиса на узле.</param>
/// <param name="DataDirectory">Каталог данных: он монтируется в контейнер как /data.</param>
/// <param name="ConfigPath">Конфиг Xray на узле.</param>
/// <param name="StartScriptPath">Скрипт запуска на узле: монтируется поверх скрипта из образа.</param>
/// <param name="ComposePath">Файл compose в каталоге сервиса.</param>
/// <param name="Uuid">UUID клиента VLESS.</param>
/// <param name="Flow">XTLS flow; пусто — без него.</param>
/// <param name="Dest">Маскируемый сайт: домен:443, откуда берётся настоящий TLS-ответ.</param>
/// <param name="ServerNames">SNI, которые принимает сервер.</param>
/// <param name="ShortId">Short ID Reality; пусто — без ограничения.</param>
/// <param name="PrivateKey">Приватный ключ Reality в base64url.</param>
/// <param name="ContainerPort">Порт, который слушает Xray на узле B.</param>
/// <param name="Files">Файлы, которые пишутся на узел: конфиг и скрипт запуска.</param>
public sealed record VlessPlan(
    string Name,
    string Directory,
    string DataDirectory,
    string ConfigPath,
    string StartScriptPath,
    string ComposePath,
    string Uuid,
    string Flow,
    string Dest,
    IReadOnlyList<string> ServerNames,
    string ShortId,
    string PrivateKey,
    ushort ContainerPort,
    IReadOnlyList<RemoteFile> Files);
