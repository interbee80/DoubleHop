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
    /// Имя файла со списком языков внутри пакета.
    /// </summary>
    /// <remarks>
    /// Пишется на этапе сборки из того же набора файлов, что уезжает в APK
    /// (см. цель <c>WriteLanguageManifest</c> в <c>DoubleHop.Mobile.csproj</c>).
    /// </remarks>
    public const string ManifestName = Folder + "/languages.txt";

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
    /// <para>
    /// <c>FileSystem</c> не умеет перечислять ассеты, поэтому список приходит из сборки:
    /// <c>DoubleHop.Mobile.csproj</c> пишет имена файлов в <see cref="ManifestName"/> тем же
    /// glob-ом, которым они попадают в пакет. Второго списка в коде нет — иначе добавление
    /// языка требовало бы правки в двух местах, а переименование папки в настольном проекте
    /// давало бы APK без переводов.
    /// </para>
    /// <para>
    /// Если файл манифеста не найден (старая сборка, ручная выкладка), список оказывается
    /// пустым, и <see cref="LoadAsync"/> вернёт диагностику «языков нет» — это видно в журнале,
    /// а не молчаливое «всё по-английски».
    /// </para>
    /// </remarks>
    private static async Task<IReadOnlyList<string>> ListAsync()
    {
        try
        {
            await using var stream = await FileSystem.Current.OpenAppPackageFileAsync(ManifestName);
            using var reader = new StreamReader(stream);

            var names = new List<string>();

            while (await reader.ReadLineAsync() is { } line)
            {
                var name = line.Trim();

                if (name.Length > 0)
                    names.Add(name);
            }

            return names;
        }
        catch (Exception)
        {
            return [];
        }
    }
}
