using System;
using System.Windows.Data;
using System.Windows.Markup;

namespace DoubleHop.App.Localization;

/// <summary>
/// Расширение разметки <c>{loc:Tr Ключ}</c>: подпись, которая сама переводится при смене языка.
/// </summary>
/// <remarks>
/// <para>
/// Пример: <c>&lt;MenuItem Header="{loc:Tr Main.Menu.File.Save}" /&gt;</c>.
/// Допустимы обе формы записи — позиционная <c>{loc:Tr Main.Menu.File}</c> и именованная
/// <c>{loc:Tr Key=Main.Menu.File}</c>.
/// </para>
/// <para>
/// Возвращается именно <see cref="Binding"/>, а не готовая строка: только привязка переживёт
/// смену языка. Ключ уезжает в <c>ConverterParameter</c>, поэтому в ключе могут быть любые
/// символы — точки в именах ключей путь привязки не ломают.
/// </para>
/// <para>
/// Имя класса — <c>TrExtension</c>, потому что XAML отбрасывает суффикс <c>Extension</c>:
/// именно так запись в разметке становится короткой <c>{loc:Tr …}</c>.
/// </para>
/// </remarks>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension : MarkupExtension
{
    public TrExtension()
    {
    }

    public TrExtension(string key) => Key = key;

    /// <summary>Ключ строки в файлах языка.</summary>
    public string? Key { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        if (string.IsNullOrWhiteSpace(Key))
            return string.Empty;

        var binding = new Binding(nameof(Loc.LanguageCode))
        {
            Source = Loc.Instance,
            Converter = LocConverter.Instance,
            ConverterParameter = Key,
            Mode = BindingMode.OneWay,
        };

        return binding.ProvideValue(serviceProvider);
    }
}
