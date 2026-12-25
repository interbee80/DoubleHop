using System;
using System.Globalization;
using System.Windows.Controls;
using DoubleHop.Core.Localization;

namespace DoubleHop.App.WpfValidation;

/// <summary>
/// Проверяет, что введённый текст — корректный base64.
/// </summary>
/// <remarks>
/// Правило намеренно принимает ровно то же, что и <c>ByteBufferConverter.ConvertBack</c>
/// (тот же <see cref="System.Convert.FromBase64String(string)"/>): иначе проверка
/// и преобразование разошлись бы и валидный ввод мог бы отбрасываться.
/// Пустая строка — корректный base64 нулевой длины.
/// </remarks>
public sealed class Base64ValidationRule : ValidationRule
{
    public override ValidationResult Validate(object value, CultureInfo cultureInfo)
    {
        if (value is not string text)
            return new ValidationResult(false, Localizer.T("Validation.Base64.ExpectedText"));
        try
        {
            _ = Convert.FromBase64String(text);
            return ValidationResult.ValidResult;
        }
        catch (FormatException)
        {
            return new ValidationResult(false, Localizer.T("Validation.Base64.Invalid"));
        }
    }
}
