using System;

namespace DoubleHop.Core.Security;

/// <summary>
/// Секрет не удалось сохранить или прочитать в защищённом хранилище платформы.
/// </summary>
/// <remarks>
/// Отдельный тип, чтобы вызывающий мог отличить «хранилище недоступно» от прочих ошибок
/// сериализации и показать человеку именно это объяснение.
/// </remarks>
public sealed class SecretStorageException : Exception
{
    public SecretStorageException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
