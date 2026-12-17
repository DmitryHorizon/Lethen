using System.Windows;
using System.Windows.Threading;
using Lethen.App.Services;
using Lethen.App.Views;
using Lethen.Core;
using Lethen.Windows;

namespace Lethen.App;

public partial class App
{
    private static bool OcrHotkeyConflicts(AppSettings s)=>s.OcrEnabled&&((s.OcrHotkeyModifiers==s.HotkeyModifiers&&s.OcrHotkeyKey==s.HotkeyKey)||(s.VoiceEnabled&&s.OcrHotkeyModifiers==s.VoiceHotkeyModifiers&&s.OcrHotkeyKey==s.VoiceHotkeyKey));
    private OcrSelection? _ocrSelection;
    private OcrResultWindow? _ocrResult;
    public OcrModule OcrModule=>new(PortableDirectory);
    private bool IsOcrOpen=>_ocrSelection is not null||_ocrResult is not null;
    internal bool CancelOcr()
    {
        if(!IsOcrOpen)return false;_ocrCancelled=true;_ocrSelection?.Cancel();_ocrResult?.Close();return true;
    }
    private bool _ocrCancelled;
    public async Task ToggleOcrAsync()
    {
        // Test hosts cannot capture the user's screen, even through UI commands.
        if(!_enableClipboard||_exiting||_screenshotSelection is not null)return;
        if(CancelOcr())return;
        if(_voiceWindow is not null)return;
        _ocrCancelled=false;
        if(!Settings.OcrEnabled||!OcrModule.IsInstalled){ShowSettings();_settingsWindow?.FocusOcrModule();return;}
        nint target=ClipboardService.GetTargetWindow();GetWindowThreadProcessId(target,out uint process);
        if(process==(uint)Environment.ProcessId)target=_shell?.LastExternalForeground??0;
        GetWindowThreadProcessId(target,out process);var field=ClipboardService.RememberFocusedField(target);
        _quick?.Hide();var selection=new OcrSelection();_ocrSelection=selection;UpdatePickerEscape();
        OcrPixels? capturedPixels=null;
        try
        {
            ScreenArea? area=await selection.SelectAsync();
            if(_exiting||_ocrCancelled||area is null)return;
            area.Value.Validate();
            var pixels=ScreenshotDocument.ToOcrPixels(selection.Crop(area.Value));capturedPixels=pixels;
            selection.Dispose();
            var result=new OcrResultWindow(Text,CopyRecognizedTextAsync,SaveRecognizedText,
                text=>InsertVoiceTextAsync(text,target,process,field));
            _ocrResult=result;_ocrSelection=null;result.Closed+=(_,_)=>{if(ReferenceEquals(_ocrResult,result))_ocrResult=null;UpdatePickerEscape();};
            WindowPlacement.PlaceNearCursor(result);result.Show();ThemeService.ApplyWindow(result);UpdatePickerEscape();await result.RecognizeAsync(OcrModule,pixels);
        }
        catch(Exception exception)when(exception is not OutOfMemoryException)
        {
            if(!_exiting){_warningKey=exception.Message=="OcrAreaTooLarge"?"OcrAreaTooLarge":"OcrCaptureFailed";RefreshLabels();}
        }
        finally{if(capturedPixels is not null)Array.Clear(capturedPixels.Rgb);selection.Dispose();if(ReferenceEquals(_ocrSelection,selection))_ocrSelection=null;UpdatePickerEscape();}
    }
}
