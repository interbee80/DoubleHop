using System;
using System.ComponentModel;

namespace DoubleHop.Core2.Models;

/// <summary>
/// Маршрут сервиса: куда он ставится и откуда клиент его получает.
/// </summary>
/// <remarks>
/// Маршрутов два вида, и оба уже есть в модели как самостоятельные карточки: туннель
/// (<see cref="TunnelViewModels"/>) и один VPS (<see cref="VpsViewModels"/>). Сервис хранит
/// ссылку на маршрут, а не два отдельных поля: «через туннель» и «напрямую» — это не разные
/// свойства сервиса, а разные виды одного маршрута, и держать их двумя полями значило бы
/// поддерживать невозможное состояние «оба сразу».
/// </remarks>
public interface IServiceRoute : INotifyPropertyChanged
{
    /// <summary>Идентификатор маршрута: он же пишется в файл проекта.</summary>
    Guid Id { get; }

    /// <summary>Название карточки маршрута — для форм и сообщений.</summary>
    string Title { get; }
}
