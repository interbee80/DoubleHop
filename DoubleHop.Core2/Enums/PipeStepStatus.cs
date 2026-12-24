namespace DoubleHop.Core2.Enums;

/// <summary>
/// Состояние шага пайпа.
/// </summary>
/// <remarks>
/// Значения идут по возрастанию «плохости» — сводка пайпа берёт худший статус простым
/// сравнением, поэтому <c>Error</c> перекрывает всё, а <c>Complete</c> (0) лучше всех.
/// </remarks>
public enum PipeStepStatus
{
    /// <summary>Терминальный: шаг отработал успешно.</summary>
    Complete,

    /// <summary>Ещё не начинался.</summary>
    Wait,

    /// <summary>Ждёт готовности зависимостей (стартует сам, когда они завершатся).</summary>
    Blocked,

    /// <summary>Терминальный: не поедет, потому что зависимость упала или была отменена.</summary>
    Lorn,

    /// <summary>Назначен на запуск.</summary>
    StartingUp,

    /// <summary>Выполняется прямо сейчас.</summary>
    Running,

    /// <summary>Терминальный: прерван отменой.</summary>
    Canceled,

    /// <summary>Терминальный: шаг упал.</summary>
    Error
}
