using System;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using DoubleHop.Core.Security;

namespace DoubleHop.Core.Serialization;

/// <summary>
/// Записывает строку в файл проекта закрытой, а читает обратно открытой.
/// </summary>
/// <remarks>
/// <para>
/// Защита ставится на границе сериализации, а не в самой модели: в памяти пароль остаётся
/// обычной строкой, поэтому формы, SSH-сессия и проверки работают как раньше, а в JSON
/// уезжает пейлоад <c>схема:данные</c> от текущего провайдера (<see cref="SecretBox"/>).
/// </para>
/// <para>
/// Три случая чтения:
/// </para>
/// <list type="bullet">
/// <item>пейлоад своей схемы — раскрывается;</item>
/// <item>значение без префикса — файл старого формата, где пароль лежал открытым текстом:
/// возвращается как есть, иначе старые проекты перестали бы открываться;</item>
/// <item>пейлоад чужой схемы (проект приехал с другого устройства) — <c>false</c> от
/// провайдера: в модель уходит пустая строка, а не исключение, и это видно в отладочном
/// выводе. Загрузка проекта не должна падать из-за недоступного секрета.</item>
/// </list>
/// <para>
/// Следствие для файлов: каждый <c>Save</c> пишет новый пейлоад (DPAPI не детерминирован),
/// поэтому «пароль не менялся, а файл изменился» — это нормально.
/// </para>
/// </remarks>
public sealed class SecretStringConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var payload = reader.GetString() ?? "";

        if (SecretBox.TryUnprotect(payload, out var plain))
            return plain;

        Trace.WriteLine("[secrets] secret is closed by another platform provider and was not revealed; ask the user to enter it again");
        return "";
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(SecretBox.Protect(value));
}
