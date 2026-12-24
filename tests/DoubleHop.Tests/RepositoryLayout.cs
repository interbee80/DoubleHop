using System;
using System.IO;

namespace DoubleHop.Tests;

/// <summary>Где лежит репозиторий: тесты читают XAML прямо с диска.</summary>
/// <remarks>
/// Тесты запускаются из каталога сборки (bin/Debug/...), поэтому корень ищется подъёмом
/// вверх до файла решения: так они работают и из IDE, и из командной строки с любым cwd.
/// </remarks>
public static class RepositoryLayout
{
    /// <summary>Файл, по которому узнаётся корень репозитория.</summary>
    private const string Marker = "DoubleHop2.slnx";

    /// <summary>Корень репозитория.</summary>
    public static string Root { get; } = FindRoot();

    /// <summary>Каталог с XAML-контролами приложения.</summary>
    public static string Controls => Path.Combine(Root, "DoubleHop.App2", "Controls");

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, Marker)))
                return directory.FullName;

            directory = directory.Parent;
        }

        throw new InvalidOperationException(
            $"не найден корень репозитория: вверх от «{AppContext.BaseDirectory}» нет файла {Marker}");
    }
}
