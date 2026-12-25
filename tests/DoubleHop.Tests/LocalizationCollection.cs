using System.IO;
using DoubleHop.Core.Localization;

namespace DoubleHop.Tests;

/// <summary>
/// Общая коллекция xUnit для тестов, которым нужен конкретный язык.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Localizer"/> — статическое состояние на процесс, поэтому тесты, которые его
/// меняют (<see cref="LocalizationTests"/>), и тесты, которые читают переведённые тексты,
/// нельзя запускать одновременно: иначе один тест увидит язык, выставленный другим.
/// </para>
/// <para>
/// Сейчас параллельность выключена для всей сборки (<c>TestAssembly.cs</c>) — набор маленький
/// и детерминированность важнее. Коллекция остаётся страховкой: если параллельность когда-нибудь
/// включат, эти классы всё равно не должны идти одновременно. Полагаться только на неё нельзя —
/// класс, забытый в коллекции, ловит ключи вместо перевода, и именно так падал CI.
/// </para>
/// <para>
/// Тест не должен зависеть от языка операционной системы: <see cref="TestLanguage.EnsureEnglish"/>
/// всегда загружает эталонный английский.
/// </para>
/// </remarks>
[CollectionDefinition(Name)]
public sealed class LocalizationCollection
{
    /// <summary>Имя коллекции: указывается атрибутом на тестовом классе.</summary>
    public const string Name = "Localization";
}

/// <summary>Загрузка эталонного языка для тестов, которые проверяют переведённые тексты.</summary>
internal static class TestLanguage
{
    /// <summary>
    /// Загружает <c>en</c> из поставки приложения.
    /// </summary>
    /// <remarks>
    /// Файлы читаются с диска через <see cref="RepositoryLayout"/> — тесты видят ровно те же
    /// строки, что и приложение. Выбор <c>en</c> задаётся явно, чтобы результат не зависел
    /// от языка системы. Вызов идемпотентен: повторная загрузка просто перечитывает каталог.
    /// </remarks>
    internal static void EnsureEnglish() =>
        Localizer.Load(Path.Combine(RepositoryLayout.Root, "DoubleHop.App", "Languages"), "en");
}
