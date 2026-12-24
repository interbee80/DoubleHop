using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Threading;

namespace DoubleHop.Core2.Mvvm;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Контекст, в котором нужно поднимать <see cref="PropertyChanged"/>. null — в потоке
    /// вызывающего, как было всегда.
    /// </summary>
    /// <remarks>
    /// Свойство не меняет поведение остальных моделей: по умолчанию null, и событие уходит
    /// синхронно. Его переопределяет тот, чьё состояние меняется из фоновых потоков, —
    /// например шаг пайпа: состояние меняется в продолжениях <c>await</c>, а привязки WPF
    /// ждут событий на потоке диспетчера.
    /// </remarks>
    protected virtual SynchronizationContext? NotificationContext => null;

    [JsonInclude]
    public DateTimeOffset UpdatedAt { get; protected set; } = DateTimeOffset.Now;
    
    [JsonInclude]
    public DateTimeOffset SaveAt { get; protected set; } = DateTimeOffset.Now.AddSeconds(-1);
    
    [JsonIgnore]
    public bool Saved => SaveAt >= UpdatedAt;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        if (PropertyChanged is not { } handler)
            return;

        var context = NotificationContext;

        // Уже в нужном потоке (или маршалинг не задан) — как раньше, синхронно.
        if (context is null || ReferenceEquals(SynchronizationContext.Current, context))
        {
            handler(this, new PropertyChangedEventArgs(propertyName));
            return;
        }

        // Post, а не Send: фоновый поток не должен ждать UI-поток. Порядок событий
        // сохраняется, а состояние уже изменено — читать его можно сразу.
        context.Post(
            static state =>
            {
                var (target, subscribers, name) = ((ObservableObject, PropertyChangedEventHandler, string?))state!;
                subscribers(target, new PropertyChangedEventArgs(name));
            },
            (this, handler, propertyName));
    }

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        UpdatedAt = DateTimeOffset.Now;
        OnPropertyChanged(nameof(Saved));
        OnPropertyChanged(nameof(UpdatedAt));
        return true;
    }

}
