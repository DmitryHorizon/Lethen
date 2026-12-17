using System.Runtime.InteropServices;
using Lethen.App;
using Lethen.App.Services;

internal static partial class Program
{
    private static async Task CheckVoiceReview(App app)
    {
        int saved = 0, copied = 0;
        var window = new Lethen.App.Views.VoiceWindow(app.Settings, app.VoiceModule, app.Text,
            _ => Task.FromResult(true), _ => { saved++; return true; }, _ => { copied++; return Task.FromResult(true); });
        window.Show(); window.UpdateLayout();
        var roundedClose=Visuals<System.Windows.Controls.Button>(window).Single(button=>Equals(button.ToolTip,app.Text["CloseWindow"]));
        if(roundedClose.Width!=28||roundedClose.Height!=28||!ReferenceEquals(roundedClose.Style,app.Resources["QuickCloseButton"]))
            throw new Exception("Voice recording and review must share the 28-DIP rounded close control");
        var ocr=new Lethen.App.Views.OcrResultWindow(app.Text,_=>Task.FromResult(false),_=>false,_=>Task.FromResult(false));
        var ocrPanel=(System.Windows.Controls.Panel)ocr.Content;
        var ocrClose=ocrPanel.Children.OfType<System.Windows.Controls.DockPanel>().Single().Children.OfType<System.Windows.Controls.Button>().Single();
        if(ocrClose.Width!=28||ocrClose.Height!=28||!ReferenceEquals(ocrClose.Style,roundedClose.Style))
            throw new Exception("OCR uses the same rounded close control and hover style as Voice");
        ocr.Close();
        if(window.ResizeMode!=System.Windows.ResizeMode.NoResize || System.Windows.Shell.WindowChrome.GetWindowChrome(window).ResizeBorderThickness!=new System.Windows.Thickness(0)) throw new Exception("Recording window must not resize");
        if (window.IsActive) throw new Exception("Voice panel steals focus before recording");
        typeof(Lethen.App.Views.VoiceWindow).GetMethod("ShowReview", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(window, ["synthetic voice review fixture"]);
        window.UpdateLayout();
        var editor = Visuals<System.Windows.Controls.TextBox>(window).Single();
        if (!editor.IsVisible || editor.Text != "synthetic voice review fixture" || saved != 0)
            throw new Exception("Review must show text without automatically storing it");
        var area=System.Windows.SystemParameters.WorkArea;
        window.Left=area.Left+30;window.Top=area.Bottom-25;
        typeof(Lethen.App.Views.VoiceWindow).GetMethod("ShowReview", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(window, [string.Join('\n',Enumerable.Repeat("Synthetic editable voice result",200))]);
        await Task.Delay(120);window.UpdateLayout();
        var chrome=System.Windows.Shell.WindowChrome.GetWindowChrome(window);
        if(window.ResizeMode!=System.Windows.ResizeMode.CanResize||chrome is null||chrome.CaptionHeight<30||chrome.ResizeBorderThickness.Left<4)
            throw new Exception("Voice result lacks native dragging/resizing");
        var captionPoint=window.PointToScreen(new System.Windows.Point(90,30));
        nint hitPoint=(nint)(((int)captionPoint.X&0xffff)|(((int)captionPoint.Y&0xffff)<<16));
        if(VoiceHitTest(new System.Windows.Interop.WindowInteropHelper(window).Handle,0x84,0,hitPoint)!=(nint)2)
            throw new Exception("Voice title does not expose native HTCAPTION dragging");
        if(window.Top+window.ActualHeight>area.Bottom+2)throw new Exception("Voice review extends below work area");
        double originalEditorHeight=editor.ActualHeight;
        window.Height=340;await Task.Delay(100);window.UpdateLayout();
        if(editor.ActualHeight>=originalEditorHeight||editor.ActualHeight<=20)throw new Exception("Voice editor does not follow resized window");
        foreach(var button in Visuals<System.Windows.Controls.Button>(window).Where(button=>button.IsVisible))
        {
            var point=button.TransformToAncestor(window).Transform(new System.Windows.Point(0,button.ActualHeight));
            if(point.Y>window.ActualHeight+1)throw new Exception("Voice action outside window");
        }
        foreach(var theme in new[]{"Dark","Light"})
        {
            Lethen.App.Services.ThemeService.Apply(app.Settings with{Theme=theme});editor.SelectAll();
            if(!Equals(editor.SelectionBrush,app.Resources["Accent"])||!Equals(editor.SelectionTextBrush,app.Resources["OnAccent"])||editor.SelectionOpacity!=1)
                throw new Exception("Text selection does not use contrasting accent pair");
        }
        var buttons=Visuals<System.Windows.Controls.Button>(window).Where(button=>button.IsVisible).ToArray();
        var copy=buttons.Single(button=>Equals(button.Content,app.Text["CopyItem"]));
        copy.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        if(copied!=1||saved!=0||!Equals(copy.Content,app.Text["RecognizedTextCopied"])||copy.Content.ToString()!.EndsWith('.'))
            throw new Exception("Copy must call its own action and show confirmation without a trailing dot");
        buttons.Single(button=>Equals(button.Content,app.Text["VoiceSave"]))
            .RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        if(copied!=1||saved!=1)throw new Exception("Save to history must not invoke Copy");
        window.Close();
        if (editor.Text.Length != 0 || app.History.Entries.Count != 0)
            throw new Exception("Closing review retains a draft or fills history");
        Console.WriteLine("PASS voice review layout, explicit-only history and draft release without opening microphone");
        Console.WriteLine("PASS voice result native chrome, resize, long text, work area and accent text selection");
    }

    [DllImport("user32.dll",EntryPoint="SendMessageW")]
    private static extern nint VoiceHitTest(nint window,int message,nint wParam,nint lParam);

    private static async Task CheckVoiceModule(App app)
    {
        var module = app.VoiceModule;
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try { await module.InstallAsync(null, cancelled.Token); throw new Exception("Cancelled download succeeded"); }
        catch (OperationCanceledException) { }
        if (System.IO.Directory.Exists(System.IO.Path.Combine(app.PortableDirectory, "Modules")))
            throw new Exception("Pre-cancelled module installation wrote files");
        await module.InstallAsync(null, CancellationToken.None);
        await module.ValidateAsync(CancellationToken.None);
        if (!module.IsInstalled) throw new Exception("Verified module is not installed");
        Console.WriteLine("PASS pinned CPU package and model download, hashes and DLL validation; cancelled download does not write files");

        // SAPI synthesizes a known artificial sentence into a memory stream.
        // No microphone, speakers, user audio or audio files are involved.
        dynamic speech = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice")!)!;
        dynamic stream = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpMemoryStream")!)!;
        dynamic format = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpAudioFormat")!)!;
        byte[] pcm = [];
        float[] samples = [];
        try
        {
            format.Type = 18; // SAFT16kHz16BitMono
            stream.Format = format;
            speech.AudioOutputStream = stream;
            dynamic voices = speech.GetVoices("Language=409");
            try { if (voices.Count > 0) speech.Voice = voices.Item(0); }
            finally { Marshal.FinalReleaseComObject(voices); }
            speech.Speak("The quick brown fox jumps over the lazy dog.", 0);
            pcm = (byte[])stream.GetData();
            samples = new float[pcm.Length / 2];
            for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(pcm, i * 2) / 32768f;
            string text = await Task.Run(() => module.TranscribeAsync(samples, "en", CancellationToken.None));
            if (!text.Contains("fox", StringComparison.OrdinalIgnoreCase)) throw new Exception("Artificial speech fixture was not recognized");
            Console.WriteLine("PASS local CPU recognition of artificial speech from memory");
        }
        finally
        {
            Array.Clear(samples); Array.Clear(pcm);
            Marshal.FinalReleaseComObject(speech); Marshal.FinalReleaseComObject(stream); Marshal.FinalReleaseComObject(format);
        }
        if (app.History.Entries.Count != 0) throw new Exception("Dictation test populated clipboard history");
        if (System.IO.Directory.GetFiles(app.PortableDirectory, "*", System.IO.SearchOption.AllDirectories)
            .Any(path => path.EndsWith(".wav") || path.EndsWith(".pcm") || path.EndsWith(".mp3")))
            throw new Exception("Audio was written to disk");
        Console.WriteLine("PASS test leaves history empty and creates no audio files");
        if(!await module.RemoveAsync(CancellationToken.None)||module.IsInstalled||!module.IsRemovalPending)
            throw new Exception("Loaded Whisper module must disable immediately and defer locked DLL removal");
        Console.WriteLine("PASS Whisper removal disables model and schedules loaded DLLs without affecting history");
    }
}
