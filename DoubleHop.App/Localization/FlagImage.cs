using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DoubleHop.App.Localization;

/// <summary>
/// Флаг языка из data-URI в файле локализации.
/// </summary>
/// <remarks>
/// <para>
/// Флаг лежит прямо в файле языка (<c>"flag": "data:image/png;base64,…"</c>), поэтому папка
/// <c>Languages</c> остаётся самодостаточной: добавили <c>de.json</c> с флагом — язык появился
/// в меню вместе со своим флагом, без пересборки и без ресурсов в сборке.
/// </para>
/// <para>
/// Хранится картинка 32×32, а показывается в слоте 16×16: на масштабе 150–200 % картинка
/// «как есть» мылится, а 32×32 уменьшается чисто. Если флага нет, base64 битый или это вообще
/// не картинка — возвращается <c>null</c>, и вызывающий показывает буквенную заглушку.
/// Исключения наружу не выходят: кривой флаг не имеет права мешать приложению стартовать.
/// </para>
/// </remarks>
internal static class FlagImage
{
    /// <summary>Загружает картинку из data-URI; <c>null</c> — флага нет или он непригоден.</summary>
    internal static ImageSource? FromDataUri(string? dataUri)
    {
        if (string.IsNullOrWhiteSpace(dataUri))
            return null;

        if (!dataUri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return null;

        var comma = dataUri.IndexOf(',');
        if (comma < 0 || comma == dataUri.Length - 1)
            return null;

        byte[] bytes;

        try
        {
            bytes = Convert.FromBase64String(dataUri[(comma + 1)..].Trim());
        }
        catch (FormatException)
        {
            // Битый base64: показываем буквенную заглушку.
            return null;
        }

        if (bytes.Length == 0)
            return null;

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = new MemoryStream(bytes);
            // OnLoad обязателен: поток закрывается сразу после EndInit, а декодирование
            // «по требованию» прочитало бы уже закрытый поток и упало позже, в отрисовке.
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            // Декодер картинок бросает разные типы (FileFormatException, NotSupportedException,
            // ArgumentException) — для нас все они значат одно: флаг непригоден.
            return null;
        }
    }
}
