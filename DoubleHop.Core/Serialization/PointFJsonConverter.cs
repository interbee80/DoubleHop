using System;
using System.Drawing;
using System.Text.Json;
using System.Text.Json.Serialization;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Serialization;

/// <summary>
/// Позиция узла на полотне схемы в файле проекта — объект <c>{ "x": 12, "y": 40 }</c>.
/// </summary>
/// <remarks>
/// Отдельный конвертер нужен из-за <see cref="PointF"/>: у него координаты — открытые
/// <i>поля</i>, а System.Text.Json по умолчанию пишет только свойства. Без конвертера
/// позиция молча терялась бы: в файл попадал пустой объект, а после чтения все узлы
/// оказывались в левом верхнем углу.
/// </remarks>
public sealed class PointFJsonConverter : JsonConverter<PointF>
{
    public override PointF Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException(Localizer.F("Error.Json.PositionExpected", ("token", reader.TokenType)));

        var x = 0f;
        var y = 0f;

        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.EndObject:
                    return new PointF(x, y);

                case JsonTokenType.PropertyName:
                    var name = reader.GetString();
                    reader.Read();

                    if (string.Equals(name, "x", StringComparison.OrdinalIgnoreCase))
                        x = reader.GetSingle();
                    else if (string.Equals(name, "y", StringComparison.OrdinalIgnoreCase))
                        y = reader.GetSingle();
                    else
                        reader.Skip();

                    break;

                default:
                    throw new JsonException(Localizer.F("Error.Json.PositionUnexpected", ("token", reader.TokenType)));
            }
        }

        throw new JsonException(Localizer.T("Error.Json.PositionEof"));
    }

    public override void Write(Utf8JsonWriter writer, PointF value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteNumber("X", value.X);
        writer.WriteNumber("Y", value.Y);
        writer.WriteEndObject();
    }
}
