using System;
using System.Windows;

namespace DoubleHop.App2.Controls;

public class EditProtocolControl : ProtocolControl
{
    public EditProtocolControl()
    {
        InitializeComponent();
        var merged = new ResourceDictionary
        {
            // Абсолютный pack-URI, а не относительный путь: относительный ищется в сборке
            // точки входа и ломается, если контрол открыть не из приложения (тесты, дизайнер).
            Source = new Uri("pack://application:,,,/DoubleHop2;component/Themes/EditableControlsTemplates.xaml")
        };
        Resources.MergedDictionaries.Add(merged);
    }
}