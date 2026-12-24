namespace DoubleHop.Core2.Deployment.Validation;

/// <summary>Одна найденная проблема конфигурации.</summary>
/// <param name="Message">Что не так, человеческим языком: «порт 443/tcp на «A» занят дважды: …».</param>
/// <param name="Subject">К чему относится: заголовок узла, туннеля или сервиса.</param>
public sealed record ConfigProblem(string Message, string Subject)
{
    /// <summary>Строка для карточки и сообщения об ошибке.</summary>
    public override string ToString() => $"{Subject}: {Message}";
}
