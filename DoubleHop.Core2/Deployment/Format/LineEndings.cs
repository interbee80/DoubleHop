using System;

namespace DoubleHop.Core2.Deployment.Format;

/// <summary>
/// Переводы строк в текстах, которые уезжают на Linux-узел: всегда <c>LF</c>, без исключений.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="System.Text.StringBuilder.AppendLine()"/> завершает строку
/// <see cref="Environment.NewLine"/>, а приложение работает на Windows — значит <c>CRLF</c>.
/// На узле такой файл ломается не сразу и не явно: <c>#!/bin/sh\r</c> не находится, и
/// контейнер падает с «no such file or directory» на строке, которая на вид пустая;
/// <c>awg-quick</c> и <c>3proxy</c> на <c>\r</c> в конце значения тоже спотыкаются.
/// </para>
/// <para>
/// Поэтому тексты нормализуются там, где они создаются (<see cref="RemoteFile"/>,
/// конфиги интерфейсов, compose), а не только при записи: хеш содержимого считается
/// по той же строке, что уходит на узел. Нормализуй мы только при отправке — сравнение
/// «файл на узле ↔ модель» перестало бы совпадать, и шаг пересоздавал бы контейнер
/// на каждом прогоне.
/// </para>
/// </remarks>
public static class LineEndings
{
    /// <summary>Приводит любые переводы строк к <c>LF</c>: <c>CRLF</c> и одиночный <c>CR</c>.</summary>
    public static string Lf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return text.Contains('\r', StringComparison.Ordinal)
            ? text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n')
            : text;
    }
}
