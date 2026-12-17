using System.Windows;
using System.Windows.Media;
using Lethen.Windows;

namespace Lethen.App.Views;

public partial class SettingsWindow
{
    private void ChooseAccent_Click(object sender,RoutedEventArgs e)
    {
        Color color;
        try{color=(Color)ColorConverter.ConvertFromString(_model.Accent);}
        catch(Exception exception) when(exception is FormatException or ArgumentException or NotSupportedException){color=(Color)ColorConverter.ConvertFromString(_app.Settings.Accent);}
        if(SystemColorPicker.Choose(this,color) is not {} chosen)return;
        _model.Accent=$"#{chosen.R:X2}{chosen.G:X2}{chosen.B:X2}";
        ApplyAccent(_model.Accent);
    }
}



