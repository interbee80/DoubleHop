using System;
using System.Globalization;
using System.Windows.Controls;
using DoubleHop.Core.Localization;

namespace DoubleHop.App.WpfValidation;

/// <summary>
/// Проверяет, что введено число в заданном диапазоне.
/// </summary>
/// <remarks>
/// <para>
/// Границы и текст ошибки задаются в разметке на каждый ресурс отдельно
/// (<c>Minimum</c>, <c>Maximum</c>, <c>MessageKey</c>), поэтому одно правило годится
/// для всех числовых настроек.
/// </para>
/// <para>
/// Правило не является <c>DependencyObject</c>, поэтому <c>{loc:Tr}</c> в него не положить:
/// в разметке задаётся <see cref="MessageKey"/>, а перевод берётся в момент проверки.
/// Уже показанный текст ошибки обновится при следующей проверке (обычно при следующем вводе) —
/// это осознанное ограничение.
/// </para>
/// <para>
/// Правило проверяет <b>сырое</b> значение шага <see cref="ValidationStep.RawProposedValue"/>
/// (это шаг по умолчанию), то есть строку из <c>TextBox</c>, а не готовое число:
/// поэтому разбор здесь свой. Дробный разделитель принимается и по текущей культуре,
/// и точкой — в настройках пишут и «0,5», и «0.5».
/// </para>
/// </remarks>
public sealed class NumberRangeValidationRule : ValidationRule
{
    /// <summary>Нижняя граница включительно.</summary>
    public double Minimum { get; set; } = double.MinValue;

    /// <summary>Верхняя граница включительно.</summary>
    public double Maximum { get; set; } = double.MaxValue;

    /// <summary>Готовый текст ошибки; оставлен для совместимости, вместо него лучше <see cref="MessageKey"/>.</summary>
    public string? Message { get; set; }

    /// <summary>Ключ текста ошибки в файлах языка; в нём допустимы <c>{min}</c> и <c>{max}</c>.</summary>
    public string? MessageKey { get; set; }

    public override ValidationResult Validate(object value, CultureInfo cultureInfo)
    {
        if (!TryReadNumber(value, cultureInfo, out var number))
            return new ValidationResult(false, MessageFor("Validation.Number.Expected"));

        if (number < Minimum || number > Maximum)
            return new ValidationResult(false, MessageFor("Validation.Number.Range"));

        return ValidationResult.ValidResult;
    }

    /// <summary>
    /// Текст ошибки: ключ из разметки, иначе готовый <see cref="Message"/>, иначе стандартный ключ.
    /// </summary>
    private string MessageFor(string defaultKey)
    {
        if (!string.IsNullOrEmpty(MessageKey))
            return Localizer.F(MessageKey, ("min", Minimum), ("max", Maximum));

        if (!string.IsNullOrEmpty(Message))
            return Message;

        return Localizer.F(defaultKey, ("min", Minimum), ("max", Maximum));
    }

    /// <summary>Число из значения правила: строку из редактора или уже готовое число.</summary>
    private static bool TryReadNumber(object value, CultureInfo cultureInfo, out double number)
    {
        switch (value)
        {
            case double real:
                number = real;
                return true;

            case string text:
                // Сначала культура интерфейса, затем инвариант: «0,5» и «0.5» одинаково валидны.
                return double.TryParse(text, NumberStyles.Float, cultureInfo, out number) ||
                       double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number);

            default:
                number = 0;
                return false;
        }
    }
}
