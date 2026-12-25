using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Deployment.Telegram;
using DoubleHop.Core.Models;
using DoubleHop.Core.Ssh;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Deployment.Steps;

/// <summary>
/// Внешние ключи Telegram: достаёт <c>proxy-secret</c> и <c>proxy-multi.conf</c> и передаёт
/// их дальше по пайпу.
/// </summary>
/// <remarks>
/// <para>
/// Ключи нужны официальному <c>mtproto-proxy</c> внутри образа tproxy: без
/// <c>proxy-multi.conf</c> он не знает адреса дата-центров, без <c>proxy-secret</c> — ключ
/// для <c>--aes-pwd</c>. Оба файла принадлежат Telegram и меняются на его стороне, поэтому
/// держать их копию в проекте нельзя: она устареет молча.
/// </para>
/// <para>
/// Источники (<see cref="TelegramKeysSource"/>) опрашиваются <b>одновременно</b>: рабочая
/// машина, узел B и узел A начинают качать в один момент, и побеждает тот, кто ответил
/// первым. Раньше каскад шёл по очереди, и один медленный источник (своя сеть за фильтром
/// провайдера, узел с «мёртвым» IPv6) задерживал весь пайп на своём таймауте, хотя рядом
/// работал быстрый. Ключи — это два файла с core.telegram.org, чья сеть их достала — всё равно.
/// </para>
/// <para>
/// Проигравшие попытки не «висят»: локальные HTTP-запросы отменяются токеном, а скачивание
/// на узлах убивается (<c>pkill</c>) через отдельное соединение — основная сессия узла занята
/// именно этой командой, и остановить её через неё же нельзя. Скачивание пишет во временный
/// <c>.part</c>-файл и переименовывает его только после успеха, поэтому убитая попытка
/// не оставляет обрезанный ключ.
/// </para>
/// <para>
/// Скачанное проверяется здесь же: вместо файла вполне может прийти HTML-заглушка провайдера
/// или captive portal, и «файл непустой» это не поймает. Проверенное значение
/// (<see cref="Keys"/>) отдаётся зависимым шагам напрямую — им не нужно ни качать, ни читать
/// файлы повторно.
/// </para>
/// <para>
/// Шаг стоит сразу после проверки конфигурации и никого больше не ждёт: ходить в сеть,
/// когда в модели уже есть противоречие, незачем, а подготовка узлов пусть идёт параллельно.
/// </para>
/// </remarks>
public sealed class TelegramKeysStep : AbstractPipeStep
{
    /// <summary>
    /// Чем качать на узле: curl, wget — или нечем.
    /// </summary>
    /// <remarks>
    /// Шаг не ждёт установки docker (а с ней и curl): файлы маленькие, скачать их можно
    /// сразу. Поэтому спрашиваем, что уже есть на узле, и подстраиваем команду — иначе
    /// на чистом узле шаг падал бы из-за отсутствия curl, который поставили бы позже.
    /// </remarks>
    private const string DownloaderCommand =
        "if command -v curl >/dev/null 2>&1; then echo curl; " +
        "elif command -v wget >/dev/null 2>&1; then echo wget; else echo no; fi";

    /// <summary>
    /// Один клиент на процесс: таймаут задаётся не им, а токеном запроса
    /// (<see cref="TelegramKeysStepOptions.LocalTimeout"/>), иначе он был бы общим для всех.
    /// </summary>
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    private readonly TelegramKeysSource[] _sources;
    private readonly ISshSessions _sessions;
    private readonly TelegramKeysStepOptions _options;

    public TelegramKeysStep(
        IReadOnlyList<TelegramKeysSource> sources,
        ISshSessions sessions,
        TelegramKeysStepOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(sources);

        if (sources.Count == 0)
            throw new ArgumentException("Нужен хотя бы один источник ключей", nameof(sources));

        _sources = sources.ToArray();
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _options = options ?? new TelegramKeysStepOptions();

        Downloader = DownloadOverHttpAsync;
    }

    /// <summary>
    /// Заголовок называет основной источник — узел, где живёт прокси.
    /// </summary>
    public override string Title => Localizer.F("Steps.TelegramKeys.Title", ("node", Primary.Title));

    /// <summary>Основной источник: первый узел в списке.</summary>
    private TelegramKeysSource Primary => _sources.FirstOrDefault(source => !source.IsLocal) ?? _sources[0];

    /// <summary>
    /// Полученные ключи; null — шаг ещё не отработал или упал.
    /// </summary>
    /// <remarks>
    /// Это и есть способ передать ключи дальше по пайпу: зависимый шаг получает этот шаг
    /// в конструкторе и читает значение. Порядок обеспечивает <see cref="AbstractPipeStep.DependsOn"/>,
    /// а падение производителя переводит потребителей в «не выполнено» — работать с половиной
    /// ключей им не придётся.
    /// </remarks>
    public TelegramKeys? Keys { get; private set; }

    /// <summary>Что получилось: откуда взяли, размеры файлов и число дата-центров.</summary>
    public string? Result { get; private set; }

    public override string? Detail => base.Detail ?? Result;

    /// <summary>
    /// Скачивание на рабочей машине. По умолчанию — настоящий HTTP; подменяется в тестах,
    /// чтобы проверить гонку источников без сети.
    /// </summary>
    public Func<string, CancellationToken, Task<byte[]>> Downloader { get; set; }

    protected override async Task RunStepPipe(CancellationToken cancellationToken)
    {
        var failures = new List<string>();

        // Первый заход — свежие ключи: все источники качают одновременно, побеждает первый.
        var fresh = await RaceAsync(
                _sources,
                (source, marker, token) => source.IsLocal
                    ? DownloadLocallyAsync(token)
                    : DownloadRemotelyAsync(source.Node!, marker, token),
                failures,
                cancellationToken)
            .ConfigureAwait(false);

        if (fresh is not null)
        {
            Keys = fresh.Keys;
            Result = Describe(fresh.Keys, fresh.Source, cached: false);

            return;
        }

        // Второй заход — то, что уже лежит на узлах. Он последний намеренно: кэш не должен
        // обрывать каскад, иначе один недоступный узел прячет то, что доступно следующему.
        // Здесь ничего не качаем: попытки уже кончились, только читаем файлы прошлых прогонов.
        var cached = await RaceAsync(
                _sources.Where(source => !source.IsLocal).ToArray(),
                (source, _, token) => ReadCachedAsync(source.Node!, token),
                failures,
                cancellationToken)
            .ConfigureAwait(false);

        if (cached is not null)
        {
            Keys = cached.Keys;
            Result = Describe(cached.Keys, cached.Source, cached: true);

            return;
        }

        throw new DeploymentException(
            "не удалось получить внешние ключи Telegram: " + string.Join("; ", failures) + ". " +
            "Нужен доступ к core.telegram.org хотя бы с одной из машин: mtproto-proxy соединяется " +
            "с дата-центрами Telegram напрямую, и без этих файлов прокси не поднимется. " +
            "Проверьте на узле: curl -4sS -o /dev/null -w '%{http_code}' " + _options.SecretUrl +
            " — пусто или таймаут означают проблему в сети (DNS, IPv6, фильтрация провайдера)");
    }

    /// <summary>
    /// Гонка источников: все начинают одновременно, побеждает первый успешный.
    /// </summary>
    /// <returns>Победившая попытка; null — не удалось ни у кого.</returns>
    /// <remarks>
    /// <para>
    /// Каждой попытке достаётся свой маркер (уникальный суффикс временного файла): по нему
    /// потом убивается скачивание на узле. Маркер выдаётся до запуска, а не во время работы,
    /// поэтому «убить» можно и попытку, которая ещё не успела дойти до curl.
    /// </para>
    /// <para>
    /// Отмена пользователя — исключение, её пробрасываем: гонка не должна её проглатывать.
    /// Остальные неудачи собираются в <paramref name="failures"/> и попадают в итоговую ошибку.
    /// </para>
    /// </remarks>
    private async Task<Winner?> RaceAsync(
        IReadOnlyList<TelegramKeysSource> sources,
        Func<TelegramKeysSource, string, CancellationToken, Task<TelegramKeys>> attempt,
        List<string> failures,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (sources.Count == 0)
            return null;

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // Маркеры выдаются до запуска: убить попытку можно и до того, как она дойдёт до curl.
        var pending = sources
            .Select(source => new Attempt(source, Marker()))
            .ToList();

        foreach (var item in pending)
            item.Start(() => RunAttemptAsync(item.Source, item.Marker, attempt, stop.Token));

        Winner? winner = null;

        while (pending.Count > 0)
        {
            var finished = await Task.WhenAny(pending.Select(item => item.Work)).ConfigureAwait(false);
            var done = pending.Single(item => ReferenceEquals(item.Work, finished));

            pending.Remove(done);

            var outcome = await finished.ConfigureAwait(false);

            if (outcome.Keys is { } keys)
            {
                winner = new Winner(done.Source, keys);

                break;
            }

            if (outcome.Failure is { } failure)
                failures.Add(failure);
        }

        // Победитель найден (или надежды больше нет) — остальным попыткам делать нечего.
        stop.Cancel();

        await StopLosersAsync(pending, cancellationToken).ConfigureAwait(false);

        return winner;
    }

    /// <summary>Одна попытка гонки: источник, маркер её временных файлов и её задача.</summary>
    /// <remarks>
    /// Свойство называется <see cref="Work"/>, а не <c>Task</c>: иначе внутри класса имя
    /// закрывает тип <c>Task</c> и <c>Task.Run</c> перестаёт быть виден.
    /// </remarks>
    private sealed class Attempt
    {
        public Attempt(TelegramKeysSource source, string marker) => (Source, Marker) = (source, marker);

        public TelegramKeysSource Source { get; }

        /// <summary>Уникальный суффикс временных файлов: по нему убивается скачивание на узле.</summary>
        public string Marker { get; }

        /// <summary>Задача попытки: результат <see cref="Outcome"/> или отмена гонки.</summary>
        public Task<Outcome> Work { get; private set; } = Task.FromResult<Outcome>(default);

        public void Start(Func<Task<Outcome>> run) => Work = Task.Run(run);
    }

    /// <summary>Результат попытки: ключи либо причина неудачи.</summary>
    /// <remarks>
    /// Исключение наружу не летит специально: неудача одного источника — не повод
    /// останавливать гонку, её место в общем списке причин.
    /// </remarks>
    private readonly record struct Outcome(TelegramKeys? Keys, string? Failure);

    /// <summary>Победившая попытка: источник и его ключи.</summary>
    private sealed record Winner(TelegramKeysSource Source, TelegramKeys Keys);

    /// <summary>
    /// Одна попытка: скачивание и проверка. Отмена гонки неудачей не считается.
    /// </summary>
    private async Task<Outcome> RunAttemptAsync(
        TelegramKeysSource source,
        string marker,
        Func<TelegramKeysSource, string, CancellationToken, Task<TelegramKeys>> attempt,
        CancellationToken stop)
    {
        try
        {
            var keys = await attempt(source, marker, stop).ConfigureAwait(false);

            Validate(keys);

            return new Outcome(keys, null);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Гонку прекратили, потому что победил другой источник: это не ошибка.
            return default;
        }
        catch (Exception exception)
        {
            return new Outcome(null, $"{source.Title} — {FirstLine(exception.Message)}");
        }
    }

    /// <summary>
    /// Гасит проигравшие попытки: локальные запросы уже отменены, удалённые скачивания
    /// убиваются, и шаг не идёт дальше, пока они не завершатся.
    /// </summary>
    /// <remarks>
    /// Ждать их обязательно: иначе фоновая попытка продолжит занимать сессию узла, и
    /// следующий шаг по тому же узлу встанет в очередь за ней. Ожидание ограничено —
    /// сорвавшееся убийство не должно держать пайп дольше, чем само скачивание.
    /// </remarks>
    private async Task StopLosersAsync(IReadOnlyList<Attempt> losers, CancellationToken cancellationToken)
    {
        if (losers.Count == 0)
            return;

        var running = losers
            .Where(attempt => !attempt.Work.IsCompleted && attempt.Source.Node is not null)
            .ToArray();

        if (running.Length > 0)
        {
            await Task.WhenAll(running.Select(attempt => KillAsync(attempt.Source.Node!, attempt.Marker)))
                .ConfigureAwait(false);
        }

        var finished = Task.WhenAll(losers.Select(attempt => attempt.Work));

        if (await Task.WhenAny(finished, Task.Delay(_options.CommandTimeout, cancellationToken))
                .ConfigureAwait(false) != finished)
        {
            // Не дождались — попытка доработает сама и упадёт по своему таймауту.
            // Её результат уже никому не нужен, а шаг не должен стоять из-за неё.
        }
    }

    /// <summary>
    /// Убивает скачивание на узле по маркеру его временных файлов.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Команда уходит в отдельное соединение: основная сессия узла занята тем самым curl,
    /// который нужно остановить, и через неё команда просто встала бы в очередь за ним.
    /// </para>
    /// <para>
    /// Шаблон для <c>pkill</c> собирается в самой оболочке из переменных: если написать
    /// маркер в командной строке целиком, <c>pkill -f</c> нашёл бы его и у себя, и в своей
    /// родительской оболочке — то есть убил бы сам себя вместо чужого процесса.
    /// </para>
    /// <para>
    /// Неудача убийства не роняет шаг: скачивание всё равно ограничено <c>--max-time</c>,
    /// а решение о ключах уже принято.
    /// </para>
    /// </remarks>
    private async Task KillAsync(VpsViewModels node, string marker)
    {
        try
        {
            await Task.Run(() =>
            {
                using var session = _sessions.Connect(node);

                session.Run(KillCommand(marker), _options.CommandTimeout);
            }).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Узел мог отвалиться между попытками: убивать уже нечего.
        }
    }

    /// <summary>
    /// Команда остановки скачивания: <c>pkill</c> по маркеру и уборка временных файлов.
    /// </summary>
    /// <remarks>
    /// Пути к <c>.part</c> собираются из переменных по той же причине, что и шаблон:
    /// иначе <c>pkill -f</c> увидел бы маркер в собственной командной строке.
    /// </remarks>
    private string KillCommand(string marker)
    {
        var directory = RemotePath.Quote(_options.DirectoryRoot);

        return $"d={directory}; m={RemotePath.Quote(marker)}; " +
               $"pkill -f \"doublehop-$m\" 2>/dev/null; " +
               $"rm -f \"$d/{Consts.Files.ProxySecret}.doublehop-$m.part\" " +
               $"\"$d/{Consts.Files.ProxyConfig}.doublehop-$m.part\"; " +
               "true";
    }

    /// <summary>Уникальный маркер попытки: он же суффикс временных файлов на узле.</summary>
    private static string Marker() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>
    /// Качает оба файла на рабочей машине.
    /// </summary>
    /// <remarks>
    /// Свой таймаут, короткий: если своя сеть не дотянулась до Telegram, гонку выиграет узел.
    /// Отмена пользователя отличается от таймаута по внешнему токену, поэтому запрос
    /// отменяется связанным токеном, а сообщение о таймауте говорит, чей он.
    /// </remarks>
    private async Task<TelegramKeys> DownloadLocallyAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.LocalTimeout);

        try
        {
            var secret = await Downloader(_options.SecretUrl, timeout.Token).ConfigureAwait(false);
            var config = await Downloader(_options.ConfigUrl, timeout.Token).ConfigureAwait(false);

            return new TelegramKeys(secret, config);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DeploymentException(
                $"не ответила за {_options.LocalTimeout.TotalSeconds:0} с: сеть до core.telegram.org " +
                "не отвечает (DNS, IPv6 или фильтрация провайдера)");
        }
    }

    /// <summary>HTTP-скачивание на рабочей машине: единственный реальный источник «здесь».</summary>
    private static async Task<byte[]> DownloadOverHttpAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await Http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Качает оба файла на узле и забирает содержимое по SSH.
    /// </summary>
    /// <remarks>
    /// Только свежие файлы, без подхвата старья: если здесь скачать не удалось, гонку
    /// выиграет другой источник. Кэш на узлах смотрит отдельный проход, когда свежих ключей
    /// не нашлось нигде.
    /// </remarks>
    /// <param name="node">Узел, на котором качаем.</param>
    /// <param name="marker">Суффикс временных файлов этой попытки.</param>
    /// <param name="cancellationToken">Отмена: победила другая попытка или остановлен пайп.</param>
    private async Task<TelegramKeys> DownloadRemotelyAsync(
        VpsViewModels node,
        string marker,
        CancellationToken cancellationToken)
    {
        var session = await Task
            .Run(() => _sessions.Session(node), cancellationToken)
            .ConfigureAwait(false);

        var directory = _options.DirectoryRoot;

        await RunAsync(session, node, $"mkdir -p {RemotePath.Quote(directory)}",
            "не удалось создать каталог внешних ключей", cancellationToken).ConfigureAwait(false);

        var probe = await Task
            .Run(() => session.Run(DownloaderCommand, _options.CommandTimeout), cancellationToken)
            .ConfigureAwait(false);

        var tool = probe.TrimmedOutput;

        if (tool is not ("curl" or "wget"))
        {
            throw new DeploymentException(
                $"нет ни curl, ни wget — скачать ключи нечем. " +
                "Поставьте один из них: apt-get install -y curl (или dnf/yum install curl)");
        }

        var secretPath = $"{directory}/{Consts.Files.ProxySecret}";
        var configPath = $"{directory}/{Consts.Files.ProxyConfig}";

        await FetchAsync(session, node, tool, Consts.Files.ProxySecret, _options.SecretUrl,
            PartPath(Consts.Files.ProxySecret, marker), secretPath, cancellationToken).ConfigureAwait(false);

        await FetchAsync(session, node, tool, Consts.Files.ProxyConfig, _options.ConfigUrl,
            PartPath(Consts.Files.ProxyConfig, marker), configPath, cancellationToken).ConfigureAwait(false);

        var secret = await ReadFileAsync(session, Consts.Files.ProxySecret, secretPath, cancellationToken)
            .ConfigureAwait(false);

        var config = await ReadFileAsync(session, Consts.Files.ProxyConfig, configPath, cancellationToken)
            .ConfigureAwait(false);

        return new TelegramKeys(secret, config);
    }

    /// <summary>
    /// Временный файл попытки: сначала качаем сюда, а на место переносим только после успеха.
    /// </summary>
    /// <remarks>
    /// Так убитая попытка не оставляет на узле обрезанный <c>proxy-secret</c>: файл появляется
    /// на своём месте только целиком, и следующий прогон возьмёт из кэша именно его.
    /// </remarks>
    private string PartPath(string name, string marker) =>
        $"{_options.DirectoryRoot}/{name}.doublehop-{marker}.part";

    /// <summary>
    /// Берёт файлы, оставшиеся на узле с прошлого прогона, и ничего не качает.
    /// </summary>
    /// <remarks>
    /// Telegram меняет ключи редко, поэтому старые файлы обычно годятся: это лучше, чем
    /// останавливать развёртывание из-за недоступного core.telegram.org. В итоге шага
    /// будет написано, что ключи из кэша — иначе «откуда взялись» оставалось бы загадкой.
    /// </remarks>
    private async Task<TelegramKeys> ReadCachedAsync(VpsViewModels node, CancellationToken cancellationToken)
    {
        var session = await Task
            .Run(() => _sessions.Session(node), cancellationToken)
            .ConfigureAwait(false);

        var directory = _options.DirectoryRoot;
        var secretPath = $"{directory}/{Consts.Files.ProxySecret}";
        var configPath = $"{directory}/{Consts.Files.ProxyConfig}";

        var secret = await ReadFileAsync(session, Consts.Files.ProxySecret, secretPath, cancellationToken)
            .ConfigureAwait(false);

        var config = await ReadFileAsync(session, Consts.Files.ProxyConfig, configPath, cancellationToken)
            .ConfigureAwait(false);

        return new TelegramKeys(secret, config);
    }

    /// <summary>
    /// Проверяет, что пришли именно ключи, а не страница-заглушка.
    /// </summary>
    /// <remarks>
    /// Размер ключа не фиксирован (у Telegram сейчас 128 байт, и он может измениться),
    /// поэтому проверяем двоичность и минимальную длину: подменённый провайдером ответ —
    /// это печатный текст, HTML или короткая пустышка. У списка дата-центров признак
    /// надёжнее — строки <c>proxy_for</c>.
    /// </remarks>
    private void Validate(TelegramKeys keys)
    {
        if (keys.IsSecretValid)
        {
            // ok
        }
        else if (keys.IsSecretText)
        {
            throw new DeploymentException(
                $"{Consts.Files.ProxySecret} ({keys.Secret.Length} Б) целиком состоит из печатных " +
                "символов: это ответ провайдера или captive portal, а не ключ. Проверьте на узле: " +
                $"curl -4sS {_options.SecretUrl} | head -c 200 | od -c | head -3");
        }
        else
        {
            throw new DeploymentException(
                $"{Consts.Files.ProxySecret} весит {keys.Secret.Length} Б — меньше " +
                $"{TelegramKeys.MinSecretLength}: ответ обрезан или пуст");
        }

        if (!keys.IsConfigValid)
        {
            throw new DeploymentException(
                $"{Consts.Files.ProxyConfig} не содержит строк «{TelegramKeys.ConfigMarker}»: " +
                "список дата-центров не скачался");
        }
    }

    /// <summary>Строка шага: откуда взяли ключи и что именно с ними пришло.</summary>
    private static string Describe(TelegramKeys keys, TelegramKeysSource source, bool cached)
    {
        var origin = cached
            ? $"{source.Title}: ключи из кэша прошлого прогона, скачать свежие не удалось"
            : source.Title;

        return $"{origin}; {Consts.Files.ProxySecret} {keys.Secret.Length} Б, " +
               $"{Consts.Files.ProxyConfig} {keys.Config.Length} Б " +
               $"({keys.DataCenters} {DataCenters(keys.DataCenters)})";
    }

    /// <summary>Склонение счётчика дата-центров для строки шага.</summary>
    private static string DataCenters(int count)
    {
        if (count % 100 is >= 11 and <= 14)
            return "дата-центров";

        return (count % 10) switch
        {
            1 => "дата-центр",
            2 or 3 or 4 => "дата-центра",
            _ => "дата-центров",
        };
    }

    /// <summary>Первая строка сообщения: полные подсказки в каскаде не нужны, они общие.</summary>
    private static string FirstLine(string text)
    {
        var line = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault() ?? "";

        return line.Length <= 300 ? line : line[..300] + "…";
    }

    /// <summary>
    /// Качает один файл на узле: во временный файл попытки, затем на место.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Команда строится под тот скачивальщик, который на узле есть (curl или wget).
    /// Порядок адресов именно такой: если у узла есть маршрут в IPv6, но он «в никуда»
    /// (частая история у облачных провайдеров), скачивальщик выбирает адрес AAAA и висит
    /// до таймаута — со стороны это выглядит как «Connection timed out», хотя IPv4
    /// работает. Обратный случай тоже бывает, поэтому второй попыткой идём по IPv6.
    /// </para>
    /// <para>
    /// Неудача — сразу исключение: смотреть ли старое содержимое, решает шаг, а не этот
    /// метод. Иначе кэш одного узла перекрывал бы ещё не опробованный следующий источник.
    /// </para>
    /// </remarks>
    private async Task FetchAsync(
        IRemoteSession session,
        VpsViewModels node,
        string tool,
        string name,
        string url,
        string partPath,
        string path,
        CancellationToken cancellationToken)
    {
        var download = DownloadCommand(tool, url, partPath, path);

        var downloaded = await Task
            .Run(() => session.Run(download, _options.DownloadTimeout), cancellationToken)
            .ConfigureAwait(false);

        if (downloaded.Success)
            return;

        throw new DeploymentException(
            RemoteProblem.Describe($"не удалось скачать {name} ({url})", node.Title, downloaded));
    }

    /// <summary>
    /// Читает файл с узла по SSH.
    /// </summary>
    /// <remarks>
    /// Через <c>base64</c>: <c>proxy-secret</c> двоичный, и текстовый канал SFTP его бы
    /// испортил. Заодно это проверка, что файл существует и читается: пустой или битый
    /// ответ означает, что брать нечего.
    /// </remarks>
    private async Task<byte[]> ReadFileAsync(
        IRemoteSession session,
        string name,
        string path,
        CancellationToken cancellationToken)
    {
        var read = await Task
            .Run(() => session.Run($"base64 {RemotePath.Quote(path)} 2>/dev/null | tr -d '\\n'",
                _options.CommandTimeout), cancellationToken)
            .ConfigureAwait(false);

        var content = Decode(read.TrimmedOutput);

        if (content.Length == 0)
        {
            throw new DeploymentException(
                $"файла {name} нет на узле ({path}) — ни скачанного, ни из прошлого прогона");
        }

        return content;
    }

    /// <summary>
    /// Команда скачивания под конкретный инструмент: сначала IPv4, затем IPv6.
    /// </summary>
    /// <remarks>
    /// Скачиваем во временный <paramref name="partPath"/> и переносим на место только после
    /// успеха: убитая или упавшая попытка не должна оставить на узле недописанный ключ,
    /// который потом попадёт в кэш следующего прогона.
    /// </remarks>
    private static string DownloadCommand(string tool, string url, string partPath, string path)
    {
        var part = RemotePath.Quote(partPath);
        var target = RemotePath.Quote(path);
        var source = RemotePath.Quote(url);

        var download = tool == "wget"
            ? $"wget -q -4 -T 120 --tries=3 -O {part} {source} " +
              $"|| wget -q -6 -T 120 --tries=3 -O {part} {source}"
            : $"curl -4fsS --connect-timeout 10 --max-time 120 --retry 3 --retry-delay 3 -o {part} {source} " +
              $"|| curl -6fsS --connect-timeout 10 --max-time 120 --retry 1 -o {part} {source}";

        return $"if {download}; then mv -f {part} {target}; else rm -f {part}; false; fi";
    }

    /// <summary>Разбирает base64 с узла; пустая или битая строка — пустой массив.</summary>
    private static byte[] Decode(string text)
    {
        if (text.Length == 0)
            return [];

        try
        {
            return Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            return [];
        }
    }

    private async Task RunAsync(
        IRemoteSession session,
        VpsViewModels node,
        string command,
        string failure,
        CancellationToken cancellationToken)
    {
        var result = await Task
            .Run(() => session.Run(command, _options.CommandTimeout), cancellationToken)
            .ConfigureAwait(false);

        if (result.Success)
            return;

        throw new DeploymentException(RemoteProblem.Describe(failure, node.Title, result));
    }
}
