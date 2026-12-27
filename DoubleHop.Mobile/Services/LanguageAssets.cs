using DoubleHop.Core.Localization;

namespace DoubleHop.Mobile.Services;

/// <summary>
/// Загрузка переводов из пакета приложения.
/// </summary>
/// <remarks>
/// <para>
/// В MAUI файлы языков лежат внутри APK как <c>MauiAsset</c>: каталога на диске у них нет,
/// поэтому <c>Localizer.Load</c> (он читает папку) здесь не годится — используется
/// <see cref="Localizer.LoadFrom"/> с уже прочитанными текстами.
/// </para>
/// <para>
/// Сами файлы не копируются в мобильный проект: в <c>csproj</c> они подключаются прямо из
/// <c>DoubleHop.App\Languages</c>, чтобы переводы были одни на все платформы.
/// </para>
/// </remarks>
public static class LanguageAssets
{
    /// <summary>Логическая папка внутри пакета приложения (см. <c>MauiAsset</c> в csproj).</summary>
    public const string Folder = "Languages";

    /// <summary>
    /// Читает все <c>Languages/*.json</c> из пакета и загружает их в <see cref="Localizer"/>.
    /// </summary>
    /// <param name="preferredCode">Сохранённый выбор языка; <c>null</c> — язык системы, иначе английский.</param>
    /// <returns>Замечания загрузки: их стоит показать в журнале, но приложение работает и без них.</returns>
    public static async Task<IReadOnlyList<string>> LoadAsync(string? preferredCode)
    {
        var files = new List<(string Code, string Json)>();

        foreach (var name in await ListAsync())
        {
            try
            {
                await using var stream = await FileSystem.Current.OpenAppPackageFileAsync($"{Folder}/{name}");
                using var reader = new StreamReader(stream);

                files.Add((Path.GetFileNameWithoutExtension(name), await reader.ReadToEndAsync()));
            }
            catch (Exception)
            {
                // Нечитаемый файл — это пропущенный язык, а не падение приложения:
                // Localizer всё равно отдаст строки из эталона.
            }
        }

        Localizer.LoadFrom(files, preferredCode);
        return Localizer.Diagnostics;
    }

    /// <summary>
    /// Имена файлов языков в пакете.
    /// </summary>
    /// <remarks>
    /// <c>FileSystem</c> не умеет перечислять ассеты, а список платформ ограничен —
    /// держим его явно. Новый язык добавляется строкой здесь и файлом в
    /// <c>DoubleHop.App/Languages</c>; пересборки настольного приложения это не требует.
    /// </remarks>
    private static Task<IReadOnlyList<string>> ListAsync() =>
        Task.FromResult<IReadOnlyList<string>>(["en.json", "ru.json"]);
}
