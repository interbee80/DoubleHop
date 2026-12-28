namespace DoubleHop.Mobile.Services;

/// <summary>
/// В каком состоянии приложение: на экране или свёрнуто.
/// </summary>
/// <remarks>
/// <para>
/// Android замораживает процесс не мгновенно: между нажатием «Домой» и Doze проходит время,
/// и всё оно тратится на SSH-опрос, которого пользователь не видит. Поэтому опрос должен
/// замирать вместе с приложением, а не ждать, пока система усыпит процесс.
/// </para>
/// <para>
/// Отдельный маленький класс, а не подписка в модели экрана: состояние приложения —
/// не про экран узлов, и знать о нём должна точка создания окна (<see cref="App"/>).
/// Модель лишь спрашивает <see cref="IsForeground"/>, когда решает, идёт ли опрос.
/// </para>
/// <para>
/// Событие приходит из потока Android, поэтому подписчик обязан сам решить, что делать
/// с потоком интерфейса: здесь никакого маршалинга нет.
/// </para>
/// </remarks>
public sealed class AppLifecycle
{
    private bool _foreground = true;

    /// <summary>Приложение на экране: опрос разрешён.</summary>
    public bool IsForeground => _foreground;

    /// <summary>
    /// Приложение ушло в фон или вернулось. <c>true</c> — на экране.
    /// </summary>
    /// <remarks>
    /// Событие поднимается только при действительной смене состояния: Android присылает
    /// <c>Resumed</c> и после обычного возврата к тому же экрану, а лишний перезапуск
    /// опроса — это лишнее SSH-подключение.
    /// </remarks>
    public event Action<bool>? ForegroundChanged;

    /// <summary>Отмечает переход в фон или возврат на экран; повтор того же состояния игнорируется.</summary>
    public void SetForeground(bool foreground)
    {
        if (_foreground == foreground)
            return;

        _foreground = foreground;
        ForegroundChanged?.Invoke(foreground);
    }
}
