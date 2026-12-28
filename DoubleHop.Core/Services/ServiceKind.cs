using System;
using System.Collections.Generic;
using DoubleHop.Core.Deployment.Exceptions;
using DoubleHop.Core.Deployment.Steps;
using DoubleHop.Core.Enums;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Models.Sharing;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Services;

/// <summary>
/// Описание одного протокола сервиса: всё, что нужно знать про него остальному коду.
/// </summary>
/// <remarks>
/// <para>
/// Раньше знание о протоколе было размазано по семи местам: реестр сериализации, ключ имени
/// контейнера, меню «Добавить», проверка конфигурации, шаринг и ветки сборщика пайпа.
/// Добавление VLESS это показало: форма редактирования осталась старой, а пропустить одно
/// из мест легко — компилятор о таком не предупреждает.
/// </para>
/// <para>
/// Здесь протокол описан один раз, строкой: тип модели, фабрика, где живёт контейнер, нужны ли
/// ключи Telegram, как проверить настройки, как собрать шаг и как поделиться подключением.
/// Остальной код спрашивает реестр и не содержит <c>switch</c> по типам сервисов.
/// </para>
/// </remarks>
public sealed record ServiceKind
{
    /// <summary>Протокол: ключ, которым сервис отличается от соседей.</summary>
    public required ProtocolType Protocol { get; init; }

    /// <summary>Как протокол называется в меню «Добавить».</summary>
    public required string Title { get; init; }

    /// <summary>
    /// Короткий тип для имени контейнера: «doublehop-&lt;ключ&gt;-&lt;название&gt;».
    /// </summary>
    /// <remarks>
    /// Латиница и нижний регистр: docker не принимает кириллицу, а читать имя должно быть
    /// удобно глазами в <c>docker ps</c>.
    /// </remarks>
    public required string ContainerKey { get; init; }

    /// <summary>Тип модели сервиса — для сериализации и проверок.</summary>
    public required Type ModelType { get; init; }

    /// <summary>Фабрика: новый сервис этого протокола со значениями по умолчанию.</summary>
    public required Func<AbstractServiceViewModels> Create { get; init; }

    /// <summary>Где живёт контейнер сервиса в туннельном режиме.</summary>
    public ServiceLocation Location { get; init; } = ServiceLocation.Exit;

    /// <summary>
    /// Можно ли ставить сервис напрямую на один VPS, без туннеля.
    /// </summary>
    /// <remarks>
    /// Прямой режим — это «клиент → адрес VPS и порт контейнера». Он годится для всех текущих
    /// протоколов: они слушают порт на узле и не требуют второй стороны. Флаг нужен на случай
    /// протокола, которому для работы обязателен туннель (например, если сервис сам ходит
    /// через выходной узел): тогда валидатор скажет об этом словами, а пайп не станет
    /// собирать шаг, который всё равно не заработает.
    /// </remarks>
    public bool SupportsDirect { get; init; } = true;

    /// <summary>Нужны ли сервису внешние ключи Telegram (<c>proxy-secret</c> и список DC).</summary>
    public bool NeedsTelegramKeys { get; init; }

    /// <summary>Публичный порт на A пробрасывается в контейнер через туннель.</summary>
    public bool ForwardsPorts { get; init; } = true;

    /// <summary>Транспорт порта сервиса: UDP нужен только тем, кто его слушает.</summary>
    public NetProtocol Transport { get; init; } = NetProtocol.Tcp;

    /// <summary>Проверка настроек сервиса: пустой список — всё на месте.</summary>
    /// <remarks>
    /// Правила живут в сборщике конфига конкретного протокола: там же, где из модели
    /// собирается конфиг, поэтому проверка и генерация не могут разойтись.
    /// </remarks>
    public Func<AbstractServiceViewModels, IReadOnlyList<string>> Validate { get; init; } = _ => [];

    /// <summary>Собирает шаг пайпа для сервиса. Зависимости приходят в контексте.</summary>
    public required Func<ServiceStepContext, AbstractPipeStep> CreateStep { get; init; }

    /// <summary>
    /// Адрес клиентской подсети сервиса, как он записан в модели; null — у протокола её нет.
    /// </summary>
    /// <remarks>
    /// Подсеть есть только у протоколов, которые выдают клиенту собственный адрес
    /// (сейчас — AmneziaWG). Она нужна и конфигу туннеля, и маршрутизации, и проверкам
    /// пересечения подсетей, поэтому спрашивают её у реестра, а не через приведение типа.
    /// </remarks>
    public Func<AbstractServiceViewModels, string?> ClientSubnetText { get; init; } = _ => null;

    /// <summary>Клиентская подсеть в нормальном виде; null — нет или адрес некорректен.</summary>
    public Func<AbstractServiceViewModels, string?> ClientSubnet { get; init; } = _ => null;

    /// <summary>
    /// Необязательный шаг маршрутизации для прямого режима: вывести клиентский трафик в интернет.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Нужен протоколам, которые дают клиенту собственный адрес в подсети сервиса: без NAT и
    /// разрешённого форварда трафик доходит до узла и дальше не идёт. Прочим прокси он не нужен
    /// (они сразу ходят в интернет сами), поэтому по умолчанию фабрики нет.
    /// </para>
    /// <para>
    /// Принимает шаг сервиса: правила ставятся после того, как интерфейс поднят, и зависимость
    /// задаётся в инициализаторе шага. Так сборщик пайпа не знает ни одного протокола.
    /// </para>
    /// </remarks>
    public Func<ServiceStepContext, AbstractPipeStep, AbstractPipeStep?>? CreateDirectRoutingStep { get; init; }

    /// <summary>
    /// Тип шага, который собирает <see cref="CreateStep"/>.
    /// </summary>
    /// <remarks>
    /// Нужен проверкам и тестам вместо собственной таблицы «протокол → шаг»: такая таблица
    /// вне реестра устаревает молча, и новый протокол просто не попадает в проверку.
    /// </remarks>
    public required Type StepType { get; init; }

    /// <summary>Варианты шаринга подключения; пустой список — делиться нечем.</summary>
    public Func<AbstractServiceViewModels, IReadOnlyList<IShare>> CreateShares { get; init; } = _ => [];

    /// <summary>
    /// Поля протокола для карточки сервиса: пары «подпись — значение».
    /// </summary>
    /// <remarks>
    /// <para>
    /// Карточка показывает настройки, по которым человек узнаёт свой сервис: интерфейс
    /// AmneziaWG, домен веб-прокси, SNI у VLESS. Знание о них принадлежит протоколу, поэтому
    /// описывает их он сам, а карточка лишь раскладывает готовые строки.
    /// </para>
    /// <para>
    /// Без этого пришлось бы ветвиться по типам сервисов в слое представления — ровно то,
    /// от чего реестр и избавился. Отсутствие функции означает «у протокола нет своих полей».
    /// </para>
    /// </remarks>
    public Func<AbstractServiceViewModels, IReadOnlyList<Models.ServiceDetail>>? Describe { get; init; }

    /// <summary>Сервис этого протокола, приведённый к своему типу.</summary>
    /// <exception cref="InvalidOperationException">Сервис другого протокола.</exception>
    public T Service<T>(AbstractServiceViewModels service) where T : AbstractServiceViewModels =>
        service as T ?? throw new InvalidOperationException(
            Localizer.F("Error.Registry.ProtocolMismatch", ("service", service.Title), ("actual", service.Protocol), ("expected", Protocol)));
}

/// <summary>Ошибка «протокол не описан в реестре» — с подсказкой, что именно сделать.</summary>
public sealed class ServiceKindMissingException(ProtocolType protocol)
    : DeploymentException(
        Localizer.F("Error.Registry.ProtocolUnknown", ("protocol", protocol)));
