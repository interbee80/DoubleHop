using System.Collections.Generic;

namespace DoubleHop.Core2.Deployment.Tproxy;

/// <summary>Готовое описание сервиса tproxy: где что лежит и что запускать.</summary>
/// <param name="Name">Короткое имя сервиса (из названия) — для каталога и контейнера.</param>
/// <param name="Directory">Каталог сервиса на узле.</param>
/// <param name="DataDirectory">Каталог данных: он монтируется в контейнер как /data.</param>
/// <param name="StartScriptPath">Скрипт запуска на узле: монтируется поверх скрипта из образа.</param>
/// <param name="ComposePath">Файл compose в каталоге сервиса.</param>
/// <param name="Secret">Секрет прокси: 32 hex-символа.</param>
/// <param name="Hostname">Домен, на который подключаются клиенты и под который выдаётся сертификат.</param>
/// <param name="HttpsPort">Порт HTTPS: его видят клиенты и в него встаёт Caddy внутри контейнера.</param>
/// <param name="HttpPort">Порт HTTP для проверки домена при выдаче сертификата.</param>
/// <param name="HttpsTargetPort">
/// Порт узла, который встаёт в него как 443: в туннеле — свободный порт B, напрямую — 443.
/// </param>
/// <param name="HttpTargetPort">То же для 80; в прямом режиме — 80.</param>
/// <param name="Direct">
/// Сервис стоит прямо на узле: контейнер в сети узла слушает 443 и 80 сам, портов
/// он не публикует, а брандмауэр узла видит его прослушивания.
/// </param>
/// <param name="Files">Файлы, которые пишутся на узел: конфиги, сайт-прикрытие, скрипт.</param>
public sealed record TproxyPlan(
    string Name,
    string Directory,
    string DataDirectory,
    string StartScriptPath,
    string ComposePath,
    string Secret,
    string Hostname,
    ushort HttpsPort,
    ushort HttpPort,
    ushort HttpsTargetPort,
    ushort HttpTargetPort,
    bool Direct,
    IReadOnlyList<RemoteFile> Files);
