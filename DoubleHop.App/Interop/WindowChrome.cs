using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DoubleHop.App.Interop;

/// <summary>
/// Тёмный заголовок окна: системный заголовок Windows по умолчанию светлый,
/// а палитра приложения тёмная — окно выглядит «отрезанным» от содержимого.
/// </summary>
/// <remarks>
/// <para>
/// Атрибут DWM включается для каждого окна отдельно: в Windows 11 это 20, в Windows 10
/// (17763+) — 19. На более старых системах вызов просто ничего не делает, поэтому
/// проверять версию на месте вызова не нужно.
/// </para>
/// <para>
/// Вызывать сразу после <c>InitializeComponent</c>: пока окно не показано, HWND ещё
/// не существует, поэтому атрибут ставится на <see cref="Window.SourceInitialized"/>.
/// Для уже открытого окна — немедленно.
/// </para>
/// </remarks>
public static class WindowChrome
{
    private const string Dll = "dwmapi.dll";

    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeLegacy = 19;

    /// <summary>Ошибка вызова DWM — ожидаемый результат на старых системах, а не сбой.</summary>
    private const int S_OK = 0;

    [DllImport(Dll)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Включить тёмный заголовок у окна.</summary>
    public static void UseDarkTitleBar<T>(this T window)
        where T : Window
    {
        ArgumentNullException.ThrowIfNull(window);

        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            return;

        if (window.IsLoaded)
        {
            Apply(new WindowInteropHelper(window).Handle);
            return;
        }

        window.SourceInitialized += (_, _) => Apply(new WindowInteropHelper(window).Handle);
    }

    private static void Apply(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return;

        var enabled = 1;

        // Сначала актуальный атрибут Windows 11, затем устаревший номер для Windows 10.
        var result = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int));

        if (result != S_OK)
            DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeLegacy, ref enabled, sizeof(int));
    }
}
