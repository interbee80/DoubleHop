using System.Globalization;
using System.Text;
using DoubleHop.Core2.Models;

namespace DoubleHop.Core2.Deployment.Format;

/// <summary>
/// Пишет параметры обфускации AmneziaWG в конфиг клиента или сервера.
/// </summary>
/// <remarks>
/// <para>
/// Набор <c>Jc/Jmin/Jmax/S1–S4/H1–H4</c> обязан совпадать у обеих сторон, иначе handshake
/// не пройдёт вовсе. Пока эти строки писались в трёх местах, любое добавление поля
/// (или смена формата) забывалось в одном из них — а расхождение выглядит как «туннель
/// не поднимается» без единой подсказки.
/// </para>
/// <para>
/// Нулевое значение означает «не задано» и в конфиг не попадает: у части параметров ноль
/// недопустим, и пустая строка была бы хуже, чем отсутствие.
/// </para>
/// </remarks>
internal static class AwgConfigWriter
{
    /// <summary>Дописывает строки обфускации; нули пропускаются.</summary>
    public static void AppendObfuscation(StringBuilder builder, AmneziaConfigViewModels config)
    {
        Append(builder, "Jc", config.Jc);
        Append(builder, "Jmin", config.Jmin);
        Append(builder, "Jmax", config.Jmax);
        Append(builder, "S1", config.S1);
        Append(builder, "S2", config.S2);
        Append(builder, "S3", config.S3);
        Append(builder, "S4", config.S4);
        Append(builder, "H1", config.H1);
        Append(builder, "H2", config.H2);
        Append(builder, "H3", config.H3);
        Append(builder, "H4", config.H4);
    }

    /// <summary>MTU пишется только когда задан: иначе awg-quick подставит свой.</summary>
    public static void AppendMtu(StringBuilder builder, AmneziaConfigViewModels config)
    {
        if (config.Mtu > 0)
            builder.AppendLine($"MTU = {config.Mtu.ToString(CultureInfo.InvariantCulture)}");
    }

    private static void Append(StringBuilder builder, string key, uint value)
    {
        if (value > 0)
            builder.AppendLine($"{key} = {value.ToString(CultureInfo.InvariantCulture)}");
    }
}
