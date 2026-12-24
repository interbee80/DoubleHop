namespace DoubleHop.Core2.Enums;

/// <summary>Как повышаются права на узле, если SSH-пользователь не root.</summary>
public enum SudoMode
{
    /// <summary>Не повышаются: команды идут от root напрямую.</summary>
    None = 0,

    /// <summary>Пользователю разрешён sudo без пароля.</summary>
    NoPassword = 1,

    /// <summary>Пароль sudo совпадает с паролем SSH: авторизуемся им один раз.</summary>
    Password = 2,
}
