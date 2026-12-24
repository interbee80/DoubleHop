using System;
using System.Windows;
using System.Windows.Controls;

namespace DoubleHop.App2.Controls;

public class ReadProtocolControl : ProtocolControl
{
    public ReadProtocolControl()
    {
        InitializeComponent();
        var merged = new ResourceDictionary
        {
            // Абсолютный pack-URI, а не относительный путь: относительный ищется в сборке
            // точки входа и ломается, если контрол открыть не из приложения (тесты, дизайнер).
            Source = new Uri("pack://application:,,,/DoubleHop2;component/Themes/ReadControlsTemplates.xaml")
        };
        Resources.MergedDictionaries.Add(merged);
    }
}
