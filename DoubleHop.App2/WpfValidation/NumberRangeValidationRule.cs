using System;
using System.Globalization;
using System.Windows.Controls;

namespace DoubleHop.App2.WpfValidation;

/// <summary>
/// Проверяет, что введено число в заданном диапазоне.
/// </summary>
/// <remarks>
/// <para>
/// Границы и текст ошибки задаются в разметке на каждый ресурс отдельно
/// (<c>Minimum</c>, <c>Maximum</c>, <c>Message</c>), поэтому одно правило годится
/// для всех числовых настроек.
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

    /// <summary>Что показать при ошибке; пусто — стандартный текст по границам.</summary>
    public string? Message { get; set; }

    public override ValidationResult Validate(object value, CultureInfo cultureInfo)
    {
        if (!TryReadNumber(value, cultureInfo, out var number))
            return new ValidationResult(false, Message ?? "Ожидается число");

        if (number < Minimum || number > Maximum)
            return new ValidationResult(false, Message ?? $"Допустимо от {Minimum} до {Maximum}");

        return ValidationResult.ValidResult;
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
