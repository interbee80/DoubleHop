using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace DoubleHop.App.Controls;

/// <summary>
/// Анимированный спрайт: одна картинка нарезается на кадры сеткой и проигрывается по кругу.
/// </summary>
/// <remarks>
/// <para>
/// Кадры идут слева направо, сверху вниз: кадр с номером <c>i</c> стоит на позиции
/// <c>(i % Columns, i / Columns)</c>. Один файл вместо тридцати шести — это меньше ресурсов
/// в сборке и одна строка в разметке.
/// </para>
/// <para>
/// Анимация — это <see cref="RectAnimationUsingKeyFrames"/> по <see cref="ImageBrush.Viewbox"/>:
/// каждый кадр показывается нужным «окном» исходника, поэтому перерисовывается только кисть,
/// а не сам контрол. Ключевые кадры дискретные — спрайт должен переключаться, а не «ползти».
/// </para>
/// <para>
/// Кисть нельзя замораживать (<c>Freeze</c>): по замороженному объекту анимация не пойдёт.
/// Запуск привязан к загрузке и выгрузке элемента, чтобы не крутить таймер у скрытого контрола.
/// </para>
/// </remarks>
public sealed class AnimatedSprite : Border
{
    /// <summary>Картинка со всеми кадрами.</summary>
    public static readonly DependencyProperty SheetProperty = DependencyProperty.Register(
        nameof(Sheet), typeof(ImageSource), typeof(AnimatedSprite),
        new PropertyMetadata(null, OnFrameLayoutChanged));

    /// <summary>Ширина одного кадра в пикселях исходника.</summary>
    public static readonly DependencyProperty FrameWidthProperty = DependencyProperty.Register(
        nameof(FrameWidth), typeof(int), typeof(AnimatedSprite),
        new PropertyMetadata(32, OnFrameLayoutChanged));

    /// <summary>Высота одного кадра в пикселях исходника.</summary>
    public static readonly DependencyProperty FrameHeightProperty = DependencyProperty.Register(
        nameof(FrameHeight), typeof(int), typeof(AnimatedSprite),
        new PropertyMetadata(32, OnFrameLayoutChanged));

    /// <summary>Сколько кадров в одном ряду.</summary>
    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(
        nameof(Columns), typeof(int), typeof(AnimatedSprite),
        new PropertyMetadata(1, OnFrameLayoutChanged));

    /// <summary>Сколько кадров показать всего; остаток ряда игнорируется.</summary>
    public static readonly DependencyProperty FrameCountProperty = DependencyProperty.Register(
        nameof(FrameCount), typeof(int), typeof(AnimatedSprite),
        new PropertyMetadata(1, OnFrameLayoutChanged));

    /// <summary>Сколько держится один кадр.</summary>
    public static readonly DependencyProperty FrameDurationProperty = DependencyProperty.Register(
        nameof(FrameDuration), typeof(TimeSpan), typeof(AnimatedSprite),
        new PropertyMetadata(TimeSpan.FromMilliseconds(70), OnFrameLayoutChanged));

    /// <summary>Проигрывать ли анимацию: выключается на время отладки вёрстки.</summary>
    public static readonly DependencyProperty IsAnimatedProperty = DependencyProperty.Register(
        nameof(IsAnimated), typeof(bool), typeof(AnimatedSprite),
        new PropertyMetadata(true, OnFrameLayoutChanged));

    public AnimatedSprite()
    {
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        SnapsToDevicePixels = true;

        Loaded += (_, _) => Start();
        Unloaded += (_, _) => Stop();
    }

    /// <summary>Картинка со всеми кадрами.</summary>
    public ImageSource? Sheet
    {
        get => (ImageSource?)GetValue(SheetProperty);
        set => SetValue(SheetProperty, value);
    }

    /// <summary>Ширина одного кадра в пикселях исходника.</summary>
    public int FrameWidth
    {
        get => (int)GetValue(FrameWidthProperty);
        set => SetValue(FrameWidthProperty, value);
    }

    /// <summary>Высота одного кадра в пикселях исходника.</summary>
    public int FrameHeight
    {
        get => (int)GetValue(FrameHeightProperty);
        set => SetValue(FrameHeightProperty, value);
    }

    /// <summary>Сколько кадров в одном ряду.</summary>
    public int Columns
    {
        get => (int)GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    /// <summary>Сколько кадров показать всего.</summary>
    public int FrameCount
    {
        get => (int)GetValue(FrameCountProperty);
        set => SetValue(FrameCountProperty, value);
    }

    /// <summary>Сколько держится один кадр.</summary>
    public TimeSpan FrameDuration
    {
        get => (TimeSpan)GetValue(FrameDurationProperty);
        set => SetValue(FrameDurationProperty, value);
    }

    /// <summary>Проигрывать ли анимацию.</summary>
    public bool IsAnimated
    {
        get => (bool)GetValue(IsAnimatedProperty);
        set => SetValue(IsAnimatedProperty, value);
    }

    /// <summary>Прямоугольник кадра номер <paramref name="index"/> в координатах исходника.</summary>
    private Rect FrameRect(int index)
    {
        var columns = Math.Max(1, Columns);
        var column = index % columns;
        var row = index / columns;

        return new Rect(column * FrameWidth, row * FrameHeight, FrameWidth, FrameHeight);
    }

    private static void OnFrameLayoutChanged(DependencyObject target, DependencyPropertyChangedEventArgs args) =>
        ((AnimatedSprite)target).Restart();

    /// <summary>Перезапускает анимацию с нулевого кадра; до загрузки элемента ничего не делает.</summary>
    private void Restart()
    {
        Stop();

        if (IsLoaded)
            Start();
    }

    private void Start()
    {
        if (!IsAnimated || Sheet is null || FrameCount <= 0 || FrameDuration <= TimeSpan.Zero)
            return;

        var brush = new ImageBrush(Sheet)
        {
            Stretch = Stretch.Fill,
            // Абсолютные координаты: Viewbox задаётся в пикселях кадра, а не в долях картинки.
            ViewboxUnits = BrushMappingMode.Absolute,
            TileMode = TileMode.None,
        };

        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);

        var animation = new RectAnimationUsingKeyFrames
        {
            Duration = new Duration(TimeSpan.FromTicks(FrameDuration.Ticks * FrameCount)),
            RepeatBehavior = RepeatBehavior.Forever,
        };

        for (var index = 0; index < FrameCount; ++index)
            animation.KeyFrames.Add(new DiscreteRectKeyFrame(FrameRect(index), KeyTime.FromTimeSpan(FrameDuration * index)));

        brush.BeginAnimation(ImageBrush.ViewboxProperty, animation);
        Background = brush;
    }

    private void Stop()
    {
        if (Background is ImageBrush brush)
        {
            brush.BeginAnimation(ImageBrush.ViewboxProperty, null);
            Background = null;
        }
    }
}
