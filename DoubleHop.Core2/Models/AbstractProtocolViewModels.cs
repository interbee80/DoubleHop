using System;
using System.ComponentModel;
using System.Drawing;
using System.Text.Json.Serialization;
using DoubleHop.Core2.Enums;
using DoubleHop.Core2.Models.Services;
using DoubleHop.Core2.Mvvm;

namespace DoubleHop.Core2.Models;

/// <summary>
/// Общая часть узла схемы: идентификатор, заголовок, состояние и удаление из проекта.
/// </summary>
/// <remarks>
/// <para>
/// Удаление разделено на «можно ли» и «удалить»: модель отвечает на вопрос и убирает элемент,
/// а показ диалогов — дело приложения. Пока вызов <c>MessageBox</c> жил здесь, модель зависела
/// от WPF: её нельзя было проверить тестом и нельзя было использовать без окна.
/// </para>
/// </remarks>
public abstract class AbstractProtocolViewModels: ObservableObject
{
    public abstract ProtocolType Protocol { get; }
    
    [JsonIgnore]
    public ProjectViewModel? Parent { get; set => SetProperty(ref field, value); }
    public PointF Position { get; set => SetProperty(ref field, value); } 
    
    public Guid Id { get; set => SetProperty(ref field, value); } = Guid.NewGuid();
    public HealthState State { get; set => SetProperty(ref field, value); } = HealthState.Unknown;
    public TimeSpan? HealthTimeout { get; set => SetProperty(ref field, value); } 
    public string Title { get; set => SetProperty(ref field, value); } = "Новый протокол";
    public bool On { get; set => SetProperty(ref field, value); } = true;

    /// <summary>
    /// Можно ли удалить элемент из проекта; <paramref name="reason"/> — почему нельзя.
    /// </summary>
    /// <remarks>
    /// Узел нельзя убрать, пока на него ссылается туннель, а туннель — пока на него ссылается
    /// сервис: иначе в модели остались бы связи в никуда, и проверка конфигурации сообщала бы
    /// о них уже после удаления.
    /// </remarks>
    public virtual bool CanRemove(out string? reason)
    {
        reason = null;

        if (Parent is not { } parent)
        {
            reason = "Элемент не входит в проект";
            return false;
        }

        foreach (var node in parent.AllNodes)
        {
            if (node is TunnelViewModels tunnel && (tunnel.VpsA == this || tunnel.VpsB == this))
            {
                reason = $"Элемент используется в туннеле «{tunnel.Title}» и не может быть удалён";
                return false;
            }

            if (node is AbstractServiceViewModels service && ReferenceEquals(service.ServiceRoute, this))
            {
                reason = $"Элемент используется сервисом «{service.Title}» и не может быть удалён";
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Убирает элемент из проекта.
    /// </summary>
    /// <returns>false — удалить нельзя (см. <see cref="CanRemove"/>) или элемента нет в проекте.</returns>
    public bool Remove()
    {
        if (Parent is not { } parent || !CanRemove(out _))
            return false;

        Detach(parent);
        return true;
    }

    /// <summary>
    /// Убирает элемент из проекта: у пира это список сервиса, у остальных — набор узлов схемы.
    /// </summary>
    protected virtual void Detach(ProjectViewModel parent) => parent.AllNodes.Remove(this);
}
