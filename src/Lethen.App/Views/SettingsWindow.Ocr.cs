using System.Windows;
using Lethen.App.Services;

namespace Lethen.App.Views;

public partial class SettingsWindow
{
    private CancellationTokenSource? _ocrDownload;
    private bool _editingOcrShortcut;
    private OcrModule CurrentOcrModule=>new(_app.PortableDirectory);
    internal void FocusOcrModule()
    {
        _section="modules";SettingsSearchBox.Clear();FilterSettings();
        Dispatcher.BeginInvoke(()=>OcrSection.BringIntoView(),System.Windows.Threading.DispatcherPriority.Loaded);
    }
    private void RefreshOcrState()
    {
        var module=CurrentOcrModule;
        DownloadOcrButton.Content=_app.Text[_ocrDownload is not null?"Cancel":"OcrDownload"];
        DeleteOcrButton.IsEnabled=_ocrDownload is null&&module.HasFiles;
        StartOcrButton.IsEnabled=_ocrDownload is null&&module.IsInstalled;
        if(_ocrDownload is null)OcrDownloadStatus.Text=_app.Text[module.IsRemovalPending?"OcrRemovalPending":module.IsInstalled?"OcrReady":"OcrNotInstalled"];
    }
    private async void DownloadOcr_Click(object sender,RoutedEventArgs args)
    {
        if(_ocrDownload is not null){_ocrDownload.Cancel();return;}
        var cancellation=new CancellationTokenSource();_ocrDownload=cancellation;RefreshOcrState();
        try
        {
            await CurrentOcrModule.InstallAsync(new Progress<double>(value=>{if(ReferenceEquals(_ocrDownload,cancellation))OcrDownloadStatus.Text=string.Format(_app.Text["OcrProgress"],(int)(value*100));}),cancellation.Token);
            _model.OcrEnabled=true;OcrDownloadStatus.Text=_app.Text["OcrReady"];
        }
        catch(OperationCanceledException){OcrDownloadStatus.Text=_app.Text["VoiceDownloadCancelled"];}
        catch(Exception ex)when(ex is not OutOfMemoryException){OcrDownloadStatus.Text=_app.Text[ex.Message is "OcrFilesChanged" or "OcrRemovalPending"?ex.Message:"OcrDownloadFailed"];}
        finally{_ocrDownload=null;cancellation.Dispose();DownloadOcrButton.Content=_app.Text["OcrDownload"];DeleteOcrButton.IsEnabled=CurrentOcrModule.HasFiles;StartOcrButton.IsEnabled=CurrentOcrModule.IsInstalled;}
    }
    private async void DeleteOcr_Click(object sender,RoutedEventArgs args)
    {
        if(MessageBox.Show(this,_app.Text["OcrRemoveConfirm"],_app.Text["OcrTitle"],MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        _app.CancelOcr();_model.OcrEnabled=false;
        if(!_model.TryCreate(_app.Settings,out var next))return;
        if(!_app.ApplySettings(next,out var message)){_model.Message=message;return;}
        DeleteOcrButton.IsEnabled=false;
        try{bool removed=await CurrentOcrModule.RemoveAsync(CancellationToken.None);RefreshOcrState();OcrDownloadStatus.Text=_app.Text[removed?"OcrRemoved":"OcrRemovalPending"];}
        catch(Exception ex)when(ex is not OutOfMemoryException){OcrDownloadStatus.Text=_app.Text["OcrRemoveFailed"];DeleteOcrButton.IsEnabled=true;}
    }
    private async void StartOcr_Click(object sender,RoutedEventArgs args)
    {
        if(!_model.OcrEnabled||!CurrentOcrModule.IsInstalled){_model.Message=_app.Text["OcrNotInstalled"];return;}
        if(!_model.TryCreate(_app.Settings,out var next))return;
        if(!_app.ApplySettings(next,out var message)){_model.Message=message;return;}
        Close();await _app.ToggleOcrAsync();
    }
    private void EditOcrShortcut_Click(object sender,RoutedEventArgs args)
    {
        _editingScreenshotShortcut=false;_editingOcrShortcut=true;_editingVoiceShortcut=false;OpenRecorder(_model.OcrHotkeyModifiers,_model.OcrHotkeyKey);
    }
}
