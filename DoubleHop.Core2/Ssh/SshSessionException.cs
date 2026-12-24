using System;

namespace DoubleHop.Core2.Ssh;

/// <summary>
/// Ошибка работы с узлом: подключение не состоялось, хост-ключ не совпал, команда
/// не уложилась в таймаут.
/// </summary>
/// <remarks>
/// Сообщение пишется для человека — оно уходит прямо в журнал шага разворачивания,
/// поэтому в нём есть адрес узла и что именно случилось, а не только «см. inner».
/// </remarks>
public sealed class SshSessionException : Exception
{
    public SshSessionException(string message)
        : base(message)
    {
    }

    public SshSessionException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}
