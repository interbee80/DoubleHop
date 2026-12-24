using System.Collections.Generic;

namespace DoubleHop.Core2.Deployment.Docker;

/// <summary>Как docker хранит журнал контейнера: драйвер и его параметры.</summary>
/// <remarks>
/// <para>
/// Оригинальные скрипты Amnezia запускают контейнеры с <c>--log-driver none</c>: журнал
/// не нужен и не должен занимать диск. Нам журнал, наоборот, нужен: шаг сервиса читает
/// <c>docker logs --tail 30</c>, когда контейнер завершился сразу после запуска, и без
/// журнала ошибка выглядит как «вывода нет».
/// </para>
/// <para>
/// Поэтому драйвер остаётся <c>json-file</c>, но с ротацией: у tproxy и mtproto-proxy
/// процессы пишут в stdout постоянно, и на маленьком VPS журнал без <c>max-size</c>
/// со временем съедает диск. Порог свободного места (<see cref="Options.Consts.Limits"/>)
/// проверяется только до прогона, так что сам себя такой журнал не поймает.
/// </para>
/// </remarks>
/// <param name="Driver">Драйвер журнала: <c>json-file</c>, <c>none</c> и т. п.</param>
/// <param name="Options">Параметры драйвера в том порядке, в каком их писать.</param>
internal sealed record ComposeLogging(string Driver, IReadOnlyList<(string Key, string Value)> Options)
{
    /// <summary>Журнал с ротацией: не больше 10 МБ на файл и 3 файлов на контейнер.</summary>
    public static ComposeLogging Rotated { get; } =
        new("json-file", [("max-size", "10m"), ("max-file", "3")]);
}
