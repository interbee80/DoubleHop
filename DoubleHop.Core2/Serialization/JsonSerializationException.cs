namespace DoubleHop.Core2.Serialization;

/// <summary>Ошибка сохранения или загрузки проекта.</summary>
public sealed class JsonSerializationException(string message) : System.Exception(message);
