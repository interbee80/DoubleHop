using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using DoubleHop.Core.Localization;

namespace DoubleHop.App.Localization;

/// <summary>
/// Мост между <see cref="Localizer"/> и привязками WPF: одна точка, которая сообщает разметке
/// о смене языка.
/// </summary>
/// <remarks>
/// <para>
/// Строку в XAML, вписанную литералом, «на горячую» не обновить. Поэтому все подписи идут через
/// привязку <c>{loc:Tr Ключ}</c> к этому объекту: при смене языка он поднимает
/// <see cref="PropertyChanged"/> и WPF перечитывает сразу все привязки — окна, меню, подсказки.
/// Перезапуск не нужен.
/// </para>
/// <para>
/// Событие <see cref="Localizer.LanguageChanged"/> приходит в потоке того, кто переключил язык.
/// Обычно это UI-поток (клик по меню языков), но если язык сменит фоновый код, уведомление
/// маршалится в диспетчер: менять привязки из чужого потока нельзя.
/// </para>
/// </remarks>
public sealed class Loc : INotifyPropertyChanged
{
    /// <summary>Единственный экземпляр: он же <c>Source</c> всех привязок перевода.</summary>
    public static Loc Instance { get; } = new();

    private Loc() => Localizer.LanguageChanged += OnLanguageChanged;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Код текущего языка — то, к чему привязан перевод.
    /// </summary>
    /// <remarks>
    /// Значение само по себе в разметке не показывается: <see cref="LocConverter"/> берёт ключ
    /// из <c>ConverterParameter</c>. Важно другое — при переключении значение меняется, и WPF
    /// обязан перезапустить конвертер. Привязка к индексатору дала бы то же самое, но путь
    /// привязки пришлось бы собирать из ключа с точками, а это хрупко.
    /// </remarks>
    public string LanguageCode => Localizer.Current.Code;

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        var dispatcher = Application.Current?.Dispatcher;

        if (dispatcher is null || dispatcher.CheckAccess())
            RaiseChanged();
        else
            dispatcher.Invoke(RaiseChanged);
    }

    private void RaiseChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LanguageCode)));
}

/// <summary>
/// Достаёт перевод по ключу из <c>ConverterParameter</c>.
/// </summary>
/// <remarks>
/// Конвертер существует ровно потому, что ключ известен в разметке, а не в объекте данных:
/// так подпись читается в XAML целиком, без промежуточного свойства на каждой модели.
/// </remarks>
public sealed class LocConverter : IValueConverter
{
    public static LocConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => parameter is string key ? Localizer.T(key) : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Подставляет значение модели в шаблон перевода: ключ берётся из <c>ConverterParameter</c>,
/// первое значение привязки становится плейсхолдером <c>{title}</c>.
/// </summary>
/// <remarks>
/// Нужен для подсказок вида «Копировать: имя узла», где перевод и данные встречаются в одной
/// строке. Обычный <c>StringFormat</c> здесь не годится: он не умеет брать шаблон из файла языка
/// и не пересчитывается при смене языка. Поэтому в разметке используется <c>MultiBinding</c>,
/// второе значение которого — <see cref="Loc.LanguageCode"/>: оно меняется при переключении
/// языка и заставляет подсказку пересчитаться.
/// </remarks>
public sealed class LocalizedFormatConverter : IMultiValueConverter
{
    public static LocalizedFormatConverter Instance { get; } = new();

    /// <summary>Имя плейсхолдера, в который попадает первое значение привязки.</summary>
    public const string Placeholder = "title";

    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (parameter is not string key)
            return string.Empty;

        return Localizer.F(key, (Placeholder, values.Length > 0 ? values[0] : null));
    }

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
