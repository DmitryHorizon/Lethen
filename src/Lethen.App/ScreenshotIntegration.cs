using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Lethen.App.Services;
using Lethen.App.Views;
using Lethen.Core;
using Lethen.Windows;

namespace Lethen.App;

public partial class App
{
    private OcrSelection? _screenshotSelection;
    private ScreenshotWindow? _screenshotWindow;
    private bool _screenshotCancelled;
    private static bool ScreenshotHotkeyConflicts(AppSettings s)=>s.ScreenshotEnabled&&
        ((s.ScreenshotHotkeyModifiers==s.HotkeyModifiers&&s.ScreenshotHotkeyKey==s.HotkeyKey)||
        (s.VoiceEnabled&&s.ScreenshotHotkeyModifiers==s.VoiceHotkeyModifiers&&s.ScreenshotHotkeyKey==s.VoiceHotkeyKey)||
        (s.OcrEnabled&&s.ScreenshotHotkeyModifiers==s.OcrHotkeyModifiers&&s.ScreenshotHotkeyKey==s.OcrHotkeyKey));
    private bool CancelScreenshotSelection(){if(_screenshotSelection is null)return false;_screenshotCancelled=true;_screenshotSelection.Cancel();return true;}
    public async Task ToggleScreenshotAsync()
    {
        // No desktop capture, Clipboard, or external process in isolated test hosts.
        if(!_enableClipboard||_exiting)return;
        if(CancelScreenshotSelection())return;
        if(IsOcrOpen||_voiceWindow is not null)return;
        if(!Settings.ScreenshotEnabled){ShowSettings();return;}
        nint target=ClipboardService.GetTargetWindow();GetWindowThreadProcessId(target,out uint pid);if(pid==(uint)Environment.ProcessId)target=_shell?.LastExternalForeground??0;
        GetWindowThreadProcessId(target,out pid);var field=ClipboardService.RememberFocusedField(target);_quick?.Hide();
        var selection=new OcrSelection();_screenshotSelection=selection;_screenshotCancelled=false;UpdatePickerEscape();
        try
        {
            var area=await selection.SelectAsync();if(_exiting||_screenshotCancelled||area is null)return;
            area.Value.Validate(ScreenshotDocument.MaximumPixels);
            if(_screenshotWindow is {} editor&&!editor.CanAddCapture(area.Value.Width,area.Value.Height))
            {
                editor.ShowCaptureLimit();
                WindowPlacement.BringToFront(editor);
                return;
            }
            var bitmap=selection.Crop(area.Value);selection.Dispose();var document=new ScreenshotDocument(bitmap);
            Task<bool> Copy(byte[] png)=>TransferScreenshotAsync(png,false,target,pid,field);
            bool SaveToHistory(byte[] png)=>_history.Add(new ClipboardSnapshot(0,null,new Dictionary<string,byte[]>{{"PNG",png}}));
            Task<bool> Insert(byte[] png)=>TransferScreenshotAsync(png,true,target,pid,field);
            Task ReviewText(OcrPixels image)=>ReviewScreenshotTextAsync(image,target,pid,field);
            if(_screenshotWindow is {} current)
            {
                current.AddCapture(document,Copy,SaveToHistory,Insert,ReviewText);
                WindowPlacement.BringToFront(current);
                return;
            }
            var window=new ScreenshotWindow(document,Text,Copy,SaveToHistory,Insert,ReviewText,OpenScreenshotExternallyAsync,
                ()=>string.IsNullOrWhiteSpace(Settings.ImageEditorPath)?Text["ShotChooseEditor"]:Path.GetFileNameWithoutExtension(Settings.ImageEditorPath),
                readImage:token=>_clipboard?.ReadScreenshotAsync(token)??Task.FromResult<BitmapSource?>(null));
            _screenshotWindow=window;_screenshotSelection=null;
            window.Closed+=(_,_)=>{if(ReferenceEquals(_screenshotWindow,window))_screenshotWindow=null;UpdatePickerEscape();};
            if(!WindowPlacement.Restore(window,Settings.ScreenshotPlacement))WindowPlacement.PlaceNearCursor(window);
            RememberWindow(window,Settings.ScreenshotPlacement,(settings,placement)=>settings with{ScreenshotPlacement=placement});
            window.Show();
            ThemeService.ApplyWindow(window);
            WindowPlacement.BringToFront(window);
            UpdatePickerEscape();
        }
        catch(Exception ex)when(ex is not OutOfMemoryException){if(!_exiting){_warningKey=ex.Message=="ShotTooLarge"||ex.Message=="OcrAreaTooLarge"?"ShotTooLarge":"OcrCaptureFailed";RefreshLabels();}}
        finally{selection.Dispose();if(ReferenceEquals(_screenshotSelection,selection))_screenshotSelection=null;UpdatePickerEscape();}
    }
    private async Task<bool> TransferScreenshotAsync(byte[] png,bool paste,nint target,uint pid,ClipboardService.PasteField? field)
    {
        if(_clipboard is null||_operationBusy||_exiting)return false;_operationBusy=true;
        try{if(!await _clipboard.RestoreScreenshotAsync(png))return false;if(!paste)return true;return(await _clipboard.PasteWithResultAsync(target,pid,field)).Success;}
        catch(Exception ex)when(ex is not OutOfMemoryException){return false;}
        finally{_operationBusy=false;}
    }
    private async Task ReviewScreenshotTextAsync(OcrPixels image,nint target,uint pid,ClipboardService.PasteField? field)
    {
        if(!OcrModule.IsInstalled){ShowSettings();_settingsWindow?.FocusOcrModule();throw new InvalidOperationException("OcrNotInstalled");}
        if(_ocrResult is not null)throw new InvalidOperationException("ShotActionFailed");
        var window=new OcrResultWindow(Text,CopyRecognizedTextAsync,SaveRecognizedText,
            value=>InsertVoiceTextAsync(value,target,pid,field));
        _ocrResult=window;if(_screenshotWindow is not null)window.Owner=_screenshotWindow;
        window.Closed+=(_,_)=>{if(ReferenceEquals(_ocrResult,window))_ocrResult=null;UpdatePickerEscape();};
        WindowPlacement.PlaceNearCursor(window);window.Show();ThemeService.ApplyWindow(window);UpdatePickerEscape();await window.RecognizeAsync(OcrModule,image);
    }
    private async Task<bool> OpenScreenshotExternallyAsync(byte[] png)
    {
        if(!_enableClipboard||_exiting)return false;string path=Settings.ImageEditorPath;
        if(!ExternalImageEditor.IsUsable(path))
        {
            var dialog=new Microsoft.Win32.OpenFileDialog{Filter=Text["ShotExecutableFilter"],CheckFileExists=true,Multiselect=false,Title=Text["ShotChooseEditor"]};
            if(dialog.ShowDialog(_screenshotWindow)!=true)return false;path=dialog.FileName;
            if(!ExternalImageEditor.IsUsable(path))return false;
            Settings=(Settings with{ImageEditorPath=path}).Normalize();var saved=_store!.Save(Settings);if(!saved.Success){_warningKey=saved.Error;RefreshLabels();}
        }
        return await ExternalImageEditor.OpenAsync(path,png);
    }
}
