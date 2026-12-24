using System.Windows;
using System.Windows.Controls;

namespace DoubleHop.App2.Controls.Property;

/// <summary>
/// Общая часть строк формы свойств: одинаковый набор свойств
/// (<see cref="Property"/>, <see cref="HintProperty"/>, <see cref="ShowHint"/>, <see cref="IsReadOnly"/>)
/// и общая обвязка подписи/пояснения из атрибутов модели.
/// </summary>
/// <remarks>
/// Своей разметки у базы нет: у каждой строки свой редактор, поэтому контрол объявляет
/// визуальное дерево сам и отдаёт подпись с пояснением через <see cref="TitleElement"/>
/// и <see cref="HintElement"/>; всё, что касается редактора, реализует <see cref="RebuildEditor"/>.
/// <para>
/// Важно про XAML: компилятор генерирует partial-класс с базовым типом, равным типу корневого
/// элемента разметки. Поэтому у наследников корень — <c>&lt;property:AbstractPropertyControl x:Class=…&gt;</c>,
/// а не <c>&lt;UserControl&gt;</c>: иначе получится «partial-объявления задают разные базовые классы».
/// </para>
/// <para>
/// Класс не абстрактный намеренно: корневой элемент XAML должен быть конкретным типом
/// с конструктором по умолчанию (иначе компилятор XAML выдаёт MC3054 на <c>x:Name</c>).
/// Поэтому члены <c>virtual</c> с пустой реализацией — «голая» база просто ничего не рисует.
/// </para>
/// </remarks>
public class AbstractPropertyControl : UserControl
{
    #region DependencyProperties

    /// <summary>Имя свойства DataContext, которое редактирует строка (например <c>Title</c>).</summary>
    public static readonly DependencyProperty PropertyProperty =
        DependencyProperty.Register(
            nameof(Property),
            typeof(string),
            typeof(AbstractPropertyControl),
            new PropertyMetadata(null, OnLayoutPropertyChanged));

    /// <summary>Откуда брать пояснение, если оно не у самого свойства (по умолчанию — из <see cref="Property"/>).</summary>
    public static readonly DependencyProperty HintPropertyProperty =
        DependencyProperty.Register(
            nameof(HintProperty),
            typeof(string),
            typeof(AbstractPropertyControl),
            new PropertyMetadata(null, OnLayoutPropertyChanged));

    /// <summary>Показывать ли пояснение под строкой.</summary>
    public static readonly DependencyProperty ShowHintProperty =
        DependencyProperty.Register(
            nameof(ShowHint),
            typeof(bool),
            typeof(AbstractPropertyControl),
            new PropertyMetadata(true, OnLayoutPropertyChanged));

    /// <summary>Режим «только чтение»: редактор не пишет в модель.</summary>
    public static readonly DependencyProperty IsReadOnlyProperty =
        DependencyProperty.Register(
            nameof(IsReadOnly),
            typeof(bool),
            typeof(AbstractPropertyControl),
            new PropertyMetadata(false, OnEditorPropertyChanged));

    #endregion

    #region Properties

    public string? Property
    {
        get => (string?)GetValue(PropertyProperty);
        set => SetValue(PropertyProperty, value);
    }

    public string? HintProperty
    {
        get => (string?)GetValue(HintPropertyProperty);
        set => SetValue(HintPropertyProperty, value);
    }

    public bool ShowHint
    {
        get => (bool)GetValue(ShowHintProperty);
        set => SetValue(ShowHintProperty, value);
    }

    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    #endregion

    /// <summary>Подпись строки — элемент <c>x:Name="Title"</c> из разметки наследника.</summary>
    protected virtual TextBlock? TitleElement => null;

    /// <summary>Пояснение под строкой — элемент <c>x:Name="Hint"</c> из разметки наследника.</summary>
    protected virtual TextBlock? HintElement => null;

    /// <summary>Собирает биндинг редактора и его режим; у каждого контрола он свой.</summary>
    protected virtual void RebuildEditor()
    {
    }

    /// <summary>
    /// Пересобирает подпись, пояснение и редактор. Вызывать после <c>InitializeComponent()</c>:
    /// до него элементов разметки ещё нет.
    /// </summary>
    protected void Rebuild()
    {
        ApplyLabel();
        RebuildEditor();
    }

    /// <summary>Подпись из [DisplayName], пояснение из [Description] и всплывающая подсказка.</summary>
    private void ApplyLabel()
    {
        // Пока разметки нет (голая база или ранний вызов) — подписывать нечего.
        if (TitleElement is not { } title)
            return;

        PropertyRow.ApplyLabel(title, HintElement ?? title, Property, HintProperty, ShowHint);
    }

    private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((AbstractPropertyControl)d).Rebuild();

    private static void OnEditorPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((AbstractPropertyControl)d).RebuildEditor();
}
