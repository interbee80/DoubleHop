using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using DoubleHop.Core.Localization;
using DoubleHop.Core.Storage;

namespace DoubleHop.App;

public partial class App : Application
{
    /// <summary>
    /// Состояние приложения на диске: выбранный язык, история рабочих элементов, последний проект.
    /// </summary>
    /// <remarks>
    /// Один экземпляр на процесс: язык читает <see cref="OnStartup"/>, историю — окно.
    /// Файл тот же, что и раньше (<c>%APPDATA%\TunnelConstructor\settings.json</c>),
    /// поэтому отдельного хранилища для локализации не появилось.
    /// </remarks>
    public static WorkspaceStore Store { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Store = new WorkspaceStore();
        var settings = Store.Load();

        // Язык читается здесь, а не в окне: StartupUri разбирается уже после OnStartup,
        // поэтому к моменту разбора MainWindow.xaml перевод на месте и первая отрисовка
        // показывает подписи, а не ключи.
        Localizer.Load(preferredCode: settings.Language);
        ApplyUiCulture(Localizer.Current.Code);

        // Битый файл языка — не повод падать (F8): язык пропускается, приложение стартует,
        // а причина остаётся в диагностике и в отладочном выводе.
        foreach (var diagnostic in Localizer.Diagnostics)
            Trace.WriteLine("[localization] " + diagnostic);
    }

    /// <summary>
    /// Выставляет культуру интерфейса под выбранный язык.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Меняется только <see cref="CultureInfo.CurrentUICulture"/>: на неё завязаны системные
    /// диалоги и текст ошибок самого фреймворка. <see cref="CultureInfo.CurrentCulture"/>
    /// намеренно не трогается — от неё зависит разбор чисел в полях ввода, и смена языка
    /// не должна ломать уже привычный ввод «12,5» или «12.5».
    /// </para>
    /// <para>
    /// Своих код языка может не быть в системе (например, добавленный вручную <c>xx.json</c>):
    /// тогда культура остаётся текущей, а строки всё равно берутся из файла языка.
    /// </para>
    /// </remarks>
    private static void ApplyUiCulture(string code)
    {
        try
        {
            var culture = CultureInfo.GetCultureInfo(code);
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }
        catch (CultureNotFoundException)
        {
            Trace.WriteLine($"[localization] culture \"{code}\" is unknown to the system, keeping the current UI culture");
        }
    }
}
