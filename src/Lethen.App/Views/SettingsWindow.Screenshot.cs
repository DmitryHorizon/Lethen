using System.Windows;
using Lethen.App.Services;

namespace Lethen.App.Views;

public partial class SettingsWindow
{
    private bool _editingScreenshotShortcut;
    private void EditScreenshotShortcut_Click(object sender,RoutedEventArgs args)
    {
        _editingScreenshotShortcut=true;_editingOcrShortcut=false;_editingVoiceShortcut=false;OpenRecorder(_model.ScreenshotHotkeyModifiers,_model.ScreenshotHotkeyKey);
    }
    private async void StartScreenshot_Click(object sender,RoutedEventArgs args)
    {
        _model.ScreenshotEnabled=true;if(!_model.TryCreate(_app.Settings,out var next))return;
        if(!_app.ApplySettings(next,out var message)){_model.Message=message;return;}Close();await _app.ToggleScreenshotAsync();
    }
    private void ChooseImageEditor_Click(object sender,RoutedEventArgs args)
    {
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter=_app.Text["ShotExecutableFilter"],CheckFileExists=true,Multiselect=false,Title=_app.Text["ShotChooseEditor"]};
        if(dialog.ShowDialog(this)==true&&ExternalImageEditor.IsUsable(dialog.FileName))_model.SetImageEditor(dialog.FileName);
    }
    private void ClearImageEditor_Click(object sender,RoutedEventArgs args)=>_model.SetImageEditor("");
}
