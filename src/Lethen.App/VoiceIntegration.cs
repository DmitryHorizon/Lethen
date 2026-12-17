using System.Text;
using Lethen.App.Services;
using Lethen.App.Views;
using Lethen.Core;
using Lethen.Windows;

namespace Lethen.App;

public partial class App
{
    private VoiceWindow? _voiceWindow;
    private void UpdatePickerEscape() => _shell?.CapturePickerEscape(_enableClipboard && !_exiting && (_quick?.IsVisible == true || _voiceWindow?.IsVisible == true || IsOcrOpen || _screenshotSelection is not null));
    public bool IsVoiceSessionOpen => _voiceWindow is not null;
    public VoiceModule VoiceModule => new(PortableDirectory, Settings.VoiceEngine);

    public async Task ToggleVoiceAsync()
    {
        // The test host never opens a microphone, including through UI commands.
        if (!_enableClipboard || _exiting || IsOcrOpen || _screenshotSelection is not null) return;
        if (_voiceWindow is not null) { await _voiceWindow.StopAsync(); return; }
        if (!Settings.VoiceEnabled || !VoiceModule.IsInstalled) { ShowSettings(); return; }

        nint target = ClipboardService.GetTargetWindow();
        GetWindowThreadProcessId(target, out uint process);
        if (process == (uint)Environment.ProcessId) target = _shell?.LastExternalForeground ?? 0;
        GetWindowThreadProcessId(target, out process);
        var field = ClipboardService.RememberFocusedField(target);
        _quick?.Hide();
        var window = new VoiceWindow(Settings, VoiceModule, Text,
            text => InsertVoiceTextAsync(text, target, process, field),
            SaveRecognizedText, CopyRecognizedTextAsync);
        _voiceWindow = window;
        window.Closed += (_, _) => { if (ReferenceEquals(_voiceWindow, window)) _voiceWindow = null; UpdatePickerEscape(); };
        WindowPlacement.PlaceNearCursor(window);
        ThemeService.ApplyWindow(window);
        window.Show();
        UpdatePickerEscape();
        await window.StartAsync();
    }

    private static Dictionary<string,byte[]> RecognizedTextFormats(string text) =>
        new() { ["UnicodeText"] = Encoding.Unicode.GetBytes(text + "\0") };

    private bool SaveRecognizedText(string text) =>
        !_exiting && !string.IsNullOrWhiteSpace(text) && _history.Add(new ClipboardSnapshot(0,null,RecognizedTextFormats(text)));

    private async Task<bool> CopyRecognizedTextAsync(string text)
    {
        if(_clipboard is null||_operationBusy||string.IsNullOrWhiteSpace(text)||_exiting)return false;
        _operationBusy=true;
        try
        {
            var formats=RecognizedTextFormats(text);
            if(!await _clipboard.RestoreAsync(formats,true))return false;
            if(!_exiting)_history.Add(new ClipboardSnapshot(0,null,formats));
            return true;
        }
        catch(Exception ex) when(ex is not OutOfMemoryException){return false;}
        finally{_operationBusy=false;}
    }
    private async Task<bool> InsertVoiceTextAsync(string text, nint target, uint process, ClipboardService.PasteField? field)
    {
        if (_clipboard is null || _operationBusy || string.IsNullOrWhiteSpace(text) || _exiting) return false;
        _operationBusy = true;
        try
        {
            // RestoreAsync marks our own Clipboard write, so the watcher ignores
            // it. Insert leaves the history intact; Copy and Save explicitly add records.
            if (!await _clipboard.RestoreAsync(new Dictionary<string, byte[]>
                { ["UnicodeText"] = Encoding.Unicode.GetBytes(text + "\0") }, true)) return false;
            var result = await _clipboard.PasteWithResultAsync(target, process, field);
            return result.Success;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException) { return false; }
        finally { _operationBusy = false; }
    }
}

