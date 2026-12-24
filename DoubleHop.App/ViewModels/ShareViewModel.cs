using System.Collections.Generic;
using System.Linq;
using DoubleHop.Core.Models.Services;
using DoubleHop.Core.Models.Sharing;
using DoubleHop.Core.Localization;

namespace DoubleHop.App.ViewModels;

/// <summary>Данные окна шаринга: что показываем и чем именно делимся.</summary>
/// <remarks>
/// Окно не знает, откуда взялись варианты: их собирает <see cref="ShareFactory"/> по модели
/// сервиса. Здесь только заголовки и список — ровно то, что нужно привязкам.
/// </remarks>
public sealed class ShareViewModel
{
    public ShareViewModel(AbstractServiceViewModels service)
    {
        Service = service;
        Shares = ShareFactory.For(service);
    }

    /// <summary>Сервис, подключением которого делимся.</summary>
    public AbstractServiceViewModels Service { get; }

    /// <summary>Варианты: файл конфига, ссылка, QR — в порядке, который задал сборщик.</summary>
    public IReadOnlyList<IShare> Shares { get; }

    public string Header => Localizer.F("Share.Header", ("service", Service.Title));

    /// <summary>Подсказка под заголовком: что делать с вариантами или почему их нет.</summary>
    public string Subtitle => Shares.Count > 0
        ? Describe()
        : Localizer.T("Share.Empty");

    /// <summary>Что именно можно отдать — по строке на вид, без перечисления каждого клиента.</summary>
    private string Describe()
    {
        var parts = new List<string>();

        var configs = Shares.Count(share => share.Kind == ShareKind.Config);
        var links = Shares.Count(share => share.Kind == ShareKind.Link);
        var codes = Shares.Count(share => share.Kind == ShareKind.QrCode);

        if (configs > 0)
            parts.Add(Localizer.F("Share.Summary.Configs", ("count", configs)));

        if (links > 0)
            parts.Add(Localizer.F("Share.Summary.Links", ("count", links)));

        if (codes > 0)
            parts.Add(Localizer.F("Share.Summary.QrCodes", ("count", codes)));

        return string.Join(", ", parts) + ". " + Localizer.T("Share.Summary.Warning");
    }
}
