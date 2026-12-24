using System.Collections.Generic;

namespace DoubleHop.Core2.Deployment.Mtproto;

/// <summary>Готовое описание сервиса MTProto: где что лежит и что запускать.</summary>
/// <param name="Name">Короткое имя сервиса (из названия) — для каталога.</param>
/// <param name="Directory">Каталог сервиса на узле.</param>
/// <param name="DataDirectory">Каталог данных: он монтируется в контейнер как /data.</param>
/// <param name="StartScriptPath">Скрипт запуска на узле: монтируется поверх скрипта из образа.</param>
/// <param name="ComposePath">Файл compose в каталоге сервиса.</param>
/// <param name="Secret">Секрет прокси: 32 hex-символа (аргумент <c>-S</c> у mtproto-proxy).</param>
/// <param name="ContainerPort">Порт, который слушает mtproto-proxy на узле B.</param>
/// <param name="EntryHost">Публичный адрес входного узла: к нему подключается клиент.</param>
/// <param name="EntryPort">Публичный порт на входном узле.</param>
/// <param name="FakeTls">Включён ли FakeTLS (аргумент <c>--domain</c> и <c>ee</c>-секрет в ссылке).</param>
/// <param name="FakeTlsDomain">Домен маскировки; пусто — FakeTLS не собрать.</param>
/// <param name="AdditionalSecrets">Дополнительные секреты: каждый станет ещё одним <c>-S</c>.</param>
/// <param name="Files">Файлы, которые пишутся на узел: секрет, параметры и скрипт запуска.</param>
/// <remarks>
/// Ссылки для клиента здесь нет: её собирает модель
/// (<see cref="Models.Services.MtProtoServiceViewModels.PublicLink"/>) — иначе формат секрета
/// в ссылке жил бы в двух местах и однажды разошёлся бы.
/// </remarks>
public sealed record MtprotoPlan(
    string Name,
    string Directory,
    string DataDirectory,
    string StartScriptPath,
    string ComposePath,
    string Secret,
    ushort ContainerPort,
    string EntryHost,
    ushort EntryPort,
    bool FakeTls,
    string FakeTlsDomain,
    IReadOnlyList<string> AdditionalSecrets,
    IReadOnlyList<RemoteFile> Files);
