using System;
using System.Reflection;
using System.Runtime.Serialization;

namespace DoubleHop.Core2.Enums.Extensions;

public static class EnumExtension
{
    public static string GetEnumMemberValue(this Enum value)
    {
        Type type = value.GetType();
        string? name = Enum.GetName(type, value);
        if (name == null)
            return value.ToString();
        FieldInfo? field = type.GetField(name);
        EnumMemberAttribute? attr = field?.GetCustomAttribute<EnumMemberAttribute>();
        return attr?.Value ?? name;
    }
}