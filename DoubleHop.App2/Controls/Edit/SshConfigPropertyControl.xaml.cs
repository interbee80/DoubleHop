using System;
using System.Windows.Controls;
using DoubleHop.App2.Controls.Property;
using DoubleHop.Core2.Models;

namespace DoubleHop.App2.Controls.Edit;

/// <summary>
/// Форма SSH-доступа: адрес, пользователь и выбор способа входа.
/// В зависимости от <see cref="SshAccess.AuthMethod"/> редактируется либо пароль,
/// либо путь к приватному ключу.
/// </summary>
public partial class SshConfigPropertyControl : UserControl
{
    public SshConfigPropertyControl()
    {
        InitializeComponent();

        // Подпись и подсказка для радиокнопок — из атрибутов SshAccess.AuthMethod,
        // как у остальных строк формы, где имя свойства передаётся в контрол.
        PropertyRow.ApplyLabel(AuthTitle, AuthHint, nameof(SshAccess.AuthMethod), null, showHint: true);

        // WPF группирует радиокнопки по GroupName в пределах всего визуального дерева,
        // поэтому у каждой карточки узла должна быть своя группа: иначе выбор способа
        // входа у одного VPS снимал бы галочку у всех остальных.
        var group = $"SshAuthMethod-{Guid.NewGuid():N}";
        PasswordRadio.GroupName = group;
        KeyRadio.GroupName = group;
    }
}
