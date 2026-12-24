using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QRCoder;

namespace DoubleHop.App2.Controls.Share;

/// <summary>
/// Строит картинку QR-кода по тексту.
/// </summary>
/// <remarks>
/// <para>
/// Матрицу считает пакет QRCoder (кодирование, коррекция ошибок, выбор маски), а картинку
/// рисуем сами: у нас WPF, а не System.Drawing, и тащить сюда графическую библиотеку ради
/// квадратиков незачем.
/// </para>
/// <para>
/// Матрица из пакета уже содержит «тихую зону» вокруг кода, поэтому рисуем её как есть.
/// Масштаб — целое число пикселей на модуль: при дробном масштабе границы модулей
/// размываются, и телефону труднее читать.
/// </para>
/// </remarks>
public static class QrCodeImage
{
    /// <summary>Сколько пикселей на модуль даёт читаемый код; меньше двух — уже мелко.</summary>
    private const int MinModulePixels = 2;

    /// <summary>
    /// Картинка QR-кода для текста; null — если код построить не удалось.
    /// </summary>
    /// <param name="text">Что кодировать: конфиг или ссылка.</param>
    /// <param name="targetPixels">Желаемый размер стороны картинки в пикселях.</param>
    public static BitmapSource? Create(string? text, int targetPixels = 220)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        try
        {
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.Q);

            // Чем выше уровень коррекции, тем крупнее код при том же тексте: «Q» — разумный
            // компромисс для экрана телефона, где блики и наклон.
            var matrix = data.ModuleMatrix;
            var modules = matrix.Count;

            if (modules == 0)
                return null;

            var scale = Math.Max(MinModulePixels, targetPixels / modules);
            var size = modules * scale;

            // Bgra32 и заливка байтами: самый быстрый путь без Drawing и System.Drawing.
            var stride = size * 4;
            var pixels = new byte[stride * size];

            // Белый фон: прозрачность не нужна, а чёрные модули на белом читаются лучше всего.
            for (var index = 0; index < pixels.Length; index += 4)
            {
                pixels[index] = 0xFF;
                pixels[index + 1] = 0xFF;
                pixels[index + 2] = 0xFF;
                pixels[index + 3] = 0xFF;
            }

            for (var row = 0; row < modules; row++)
            {
                var rowBits = matrix[row];

                for (var column = 0; column < modules; column++)
                {
                    if (!rowBits[column])
                        continue;

                    FillModule(pixels, stride, row * scale, column * scale, scale);
                }
            }

            var bitmap = BitmapSource.Create(
                size, size, 96, 96, PixelFormats.Bgra32, null, pixels, stride);

            bitmap.Freeze();

            return bitmap;
        }
        catch (Exception)
        {
            // Текст длиннее, чем вмещает QR: пусть карточка скажет об этом словами,
            // а не покажет пустую рамку.
            return null;
        }
    }

    /// <summary>Закрашивает один модуль — квадрат из чёрных пикселей.</summary>
    private static void FillModule(byte[] pixels, int stride, int top, int left, int scale)
    {
        for (var y = top; y < top + scale; y++)
        {
            var rowStart = y * stride;

            for (var x = left; x < left + scale; x++)
            {
                var index = rowStart + x * 4;

                pixels[index] = 0x00;
                pixels[index + 1] = 0x00;
                pixels[index + 2] = 0x00;
            }
        }
    }
}
