using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using DoubleHop.Core2.Enums;
using DoubleHop.Core2.Models.Services;

namespace DoubleHop.Core2.Serialization;

/// <summary>
/// Полиморфная (де)сериализация <see cref="IService"/> по значению <c>Protocol</c>.
/// </summary>
/// <remarks>
/// Дискриминатор — обычное поле <c>protocol</c> (число <see cref="ProtocolType"/>),
/// оно же сериализуется как значение свойства. Поскольку это обычное свойство,
/// порядок полей в файле не важен: ключ ищется в любом месте объекта.
/// <para>
/// При записи <c>protocol</c> ставится первым — на случай, если файл потом прочитает
/// кто-то со встроенным полиморфизмом System.Text.Json.
/// </para>
/// </remarks>
public sealed class ServiceJsonConverter : JsonConverter<AbstractServiceViewModels>
{
    /// <summary>Имя поля с протоколом в файле проекта.</summary>
    public const string DiscriminatorName = "protocol";

    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert == typeof(AbstractServiceViewModels);

    public override AbstractServiceViewModels? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);

        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new JsonException(
                $"Ожидался объект сервиса с полем '{DiscriminatorName}', а получено {root.ValueKind}.");

        if (!TryGetProtocol(root, options, out var protocol))
            throw new JsonException(
                $"В объекте сервиса нет поля '{DiscriminatorName}' с протоколом. " +
                $"Известные протоколы: {string.Join(", ", ProtocolRegistry.Protocols.Keys)}.");

        var type = ProtocolRegistry.Resolve(protocol);

        return (AbstractServiceViewModels?)root.Deserialize(type, options);
    }

    public override void Write(Utf8JsonWriter writer, AbstractServiceViewModels value, JsonSerializerOptions options)
    {
        var type = value.GetType();

        writer.WriteStartObject();

        // Дискриминатор первым: файл остаётся совместим и со встроенным полиморфизмом.
        writer.WriteNumber(DiscriminatorName, (int)ProtocolRegistry.ProtocolOf(type));

        using var document = JsonDocument.Parse(JsonSerializer.SerializeToUtf8Bytes(value, type, options));
        foreach (var property in document.RootElement.EnumerateObject())
        {
            // Значение уже записано выше.
            if (property.NameEquals(DiscriminatorName))
                continue;

            property.WriteTo(writer);
        }

        writer.WriteEndObject();
    }

    private static bool TryGetProtocol(JsonElement element, JsonSerializerOptions options, out ProtocolType protocol)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!property.NameEquals(DiscriminatorName))
                continue;

            try
            {
                protocol = property.Value.Deserialize<ProtocolType>(options);
                return true;
            }
            catch (JsonException e)
            {
                throw new JsonException(
                    $"Не удалось разобрать '{DiscriminatorName}' = {property.Value.GetRawText()}: " +
                    "ожидалось значение ProtocolType (число или имя).", e);
            }
        }

        protocol = default;
        return false;
    }
}
