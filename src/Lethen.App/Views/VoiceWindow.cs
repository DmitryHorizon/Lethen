using System.Windows.Interop;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using Lethen.App.Services;
using Lethen.Core;
using Localization = Lethen.App.Services.Localization;
using Lethen.Windows;

namespace Lethen.App.Views;

/// <summary>One explicit dictation session. No microphone opens in the constructor.</summary>
public sealed class VoiceWindow : Window
{
    private readonly AppSettings _settings;
    private readonly VoiceModule _module;
    private readonly Localization _text;
    private readonly Func<string, Task<bool>> _insert;
    private readonly Func<string, bool> _save;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0),FontSize=12 };
    private readonly TextBox _editor = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 0,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
    private readonly Button _stop = new();
    private readonly WrapPanel _actions = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0) };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly Grid _recordingPanel=new();
    internal Border BackdropSurface { get; } = new();
    private readonly StackPanel _clock=new();
    private readonly Ellipse _recordingDot=new(){Width=6,Height=6,Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center};
    private readonly TextBlock _modelName=new(){FontSize=11,VerticalAlignment=VerticalAlignment.Center};
    private readonly TextBlock _elapsed=new(){FontSize=19,FontWeight=FontWeights.SemiBold};
    private readonly TextBlock _remaining=new(){FontSize=11,Margin=new Thickness(0,4,0,0)};
    private readonly System.Windows.Shapes.Rectangle[] _bars=new System.Windows.Shapes.Rectangle[33];
    private readonly float[] _levels=new float[33];
    private readonly Func<string,Task<bool>>? _copy;
    private MemoryMicrophone? _microphone;
    private readonly QuickWindowInput _input;
    private bool _recording, _processing, _closed;
    private bool _placementPending;
    private HwndSource? _chromeSource;

    public VoiceWindow(AppSettings settings, VoiceModule module, Localization text,
        Func<string, Task<bool>> insert, Func<string, bool> save, Func<string,Task<bool>>? copy=null)
    {
        _settings = settings; _module = module; _text = text; _insert = insert; _save = save; _copy=copy;
        Title=text["VoiceTitle"]; Width=460; Height=276; SizeToContent=SizeToContent.Manual;MinWidth=340;MinHeight=240;
        ShowActivated=false;ShowInTaskbar=false;Topmost=true;WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
        WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=50,ResizeBorderThickness=new Thickness(0),GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0)});
        var panel=new Grid{Margin=new Thickness(22,16,22,22)};
        panel.RowDefinitions.Add(new RowDefinition{Height=new GridLength(28)});
        panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        panel.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var header=new DockPanel();
        var close=new Button{Style=(Style)FindResource("QuickCloseButton"),ToolTip=text["CloseWindow"],Content=new Path{Data=(Geometry)FindResource("IconClose"),Style=(Style)FindResource("VectorIcon")}};
        System.Windows.Automation.AutomationProperties.SetName(close,text["CloseWindow"]);
        close.Click+=(_,_)=>Close();DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);WindowChrome.SetIsHitTestVisibleInChrome(close,true);
        header.Children.Add(new TextBlock{Text=text["VoiceTitle"],FontSize=12,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        var statusRow=new DockPanel{Margin=new Thickness(0,14,0,8)};
        _modelName.Text=_settings.VoiceEngine=="gigaam"?"GigaAM v3":"Whisper base";_modelName.SetResourceReference(TextBlock.ForegroundProperty,"Muted");DockPanel.SetDock(_modelName,Dock.Right);statusRow.Children.Add(_modelName);
        _recordingDot.SetResourceReference(Shape.FillProperty,"Accent");_recordingDot.Visibility=Visibility.Collapsed;statusRow.Children.Add(_recordingDot);statusRow.Children.Add(_status);
        var meter=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Height=76,Margin=new Thickness(0,4,0,10)};
        for(int i=0;i<_bars.Length;i++){var bar=new Rectangle{Width=4,Height=3,RadiusX=2,RadiusY=2,Margin=new Thickness(2,0,2,0),VerticalAlignment=VerticalAlignment.Center};bar.SetResourceReference(Shape.FillProperty,"WaveGradient");_bars[i]=bar;meter.Children.Add(bar);}
        _recordingPanel.Children.Add(meter);
        _clock.Children.Add(_elapsed);_clock.Children.Add(_remaining);_clock.VerticalAlignment=VerticalAlignment.Center;_remaining.FontSize=10;_remaining.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        var footer=new Grid{Margin=new Thickness(0,8,0,0)};footer.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});footer.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        _actions.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(_actions,1);footer.Children.Add(_clock);footer.Children.Add(_actions);
        Grid.SetRow(statusRow,1);Grid.SetRow(_recordingPanel,2);Grid.SetRow(_editor,2);Grid.SetRow(footer,3);
        panel.Children.Add(header);panel.Children.Add(statusRow);panel.Children.Add(_recordingPanel);panel.Children.Add(_editor);panel.Children.Add(footer);
        BackdropSurface.Child=panel;
        Content=BackdropSurface;
        _stop.Content=text["VoiceFinish"];_stop.Style=(Style)FindResource("PrimaryButton");_stop.FontSize=12;_stop.Padding=new Thickness(12,9,12,9);
        _stop.Click+=async(_,_)=>await StopAsync();
        var reset=new Button{Content=ActionContent(text["VoiceReset"],"IconReset",false),FontSize=12,Padding=new Thickness(12,9,12,9),Margin=new Thickness(0,0,8,0)};
        reset.Click+=async(_,_)=>{if(!_recording||_processing)return;_recording=false;_timer.Stop();_microphone?.Dispose();_microphone=null;Array.Clear(_levels);await StartAsync();};
        _actions.Children.Add(reset);_actions.Children.Add(_stop);
        _timer.Tick+=async(_,_)=>{if(_microphone is null)return;UpdateRecordingDisplay(_microphone.Seconds,_microphone.Level);if(_microphone.LimitReached)await StopAsync();};
        Loaded+=(_,_)=>Dispatcher.BeginInvoke(()=>{if(!_closed)ThemeService.ApplyWindow(this);},DispatcherPriority.Loaded);
        SourceInitialized+=(_,_)=>{_chromeSource=HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);_chromeSource?.AddHook(RecordingChromeMessage);};
        _input = new QuickWindowInput(this, _editor, monitorOutsideClicks: false);
        SizeChanged += (_, _) => QueuePlacement();
        Loaded += (_, _) => QueuePlacement();
        DpiChanged += (_, _) => QueuePlacement();
        PreviewKeyDown += (_, args) => { if (args.Key == Key.Escape) { Close(); args.Handled = true; } };
        Closed += (_, _) =>
        {
            _closed = true; _timer.Stop(); _cancellation.Cancel();
            _microphone?.Dispose(); _microphone = null;
            _chromeSource?.RemoveHook(RecordingChromeMessage);_chromeSource=null;
            _editor.Clear(); _input.Dispose();
            if (!_processing) _cancellation.Dispose();
        };
        _status.Text = text["VoicePreparing"];
    }

    private FrameworkElement ActionContent(string label,string icon,bool primary)
    {
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        var glyph=new Path{Data=(Geometry)FindResource(icon),Width=13,Height=13,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center};glyph.SetResourceReference(Shape.FillProperty,primary?"OnGradient":"Ink");
        var text=new TextBlock{Text=label,FontSize=12,VerticalAlignment=VerticalAlignment.Center};text.SetResourceReference(TextBlock.ForegroundProperty,primary?"OnGradient":"Ink");row.Children.Add(glyph);row.Children.Add(text);return row;
    }
    private void ShowRecordingState(){_status.Text=_text["VoiceRecordingState"];_recordingDot.Visibility=Visibility.Visible;_recordingPanel.Visibility=Visibility.Visible;_clock.Visibility=Visibility.Visible;UpdateRecordingDisplay(0,0);}
    private void UpdateRecordingDisplay(double seconds,float level)
    {
        var elapsed=TimeSpan.FromSeconds(Math.Clamp(seconds,0,MemoryMicrophone.MaximumSeconds));_elapsed.Text=elapsed.ToString(@"mm\:ss");_remaining.Text=string.Format(_text["VoiceRemaining"],TimeSpan.FromSeconds(MemoryMicrophone.MaximumSeconds)-elapsed);
        Array.Copy(_levels,1,_levels,0,_levels.Length-1);_levels[^1]=float.IsFinite(level)?Math.Clamp(level,0,1):0;
        for(int i=0;i<_bars.Length;i++)_bars[i].Height=3+64*_levels[i];
    }
    private nint RecordingChromeMessage(nint hwnd,int message,nint wParam,nint lParam,ref bool handled)
    {
        // Acrylic needs a composited frame, but recording must never enter resize/maximize mode.
        if(message==0x0112 && _editor.Visibility!=Visibility.Visible && ((int)wParam&0xFFF0) is 0xF000 or 0xF030){handled=true;return 0;}
        return 0;
    }
    internal bool IsReview=>_editor.Visibility==Visibility.Visible;
    internal void ApplyCorners(bool acrylic)
    {
        bool custom=!acrylic&&WindowAppearance.UseCustomCorners(this);
        BackdropSurface.CornerRadius=new CornerRadius(custom?20:0);
        if(!custom)WindowAppearance.UseSystemCorners(this);
        if(acrylic)BackdropSurface.Background=null;
    }
    private void QueuePlacement()
    {
        if (_closed || !IsVisible || _placementPending) return;
        _placementPending = true;
        Dispatcher.BeginInvoke(() =>
        {
            _placementPending = false;
            if (!_closed && IsVisible)WindowPlacement.ClampToWorkArea(this);
        }, DispatcherPriority.Loaded);
    }

    public async Task StartAsync()
    {
        if (_closed || _recording || _processing) return;
        _processing = true; _stop.IsEnabled = false;
        try
        {
            if (!System.Runtime.Intrinsics.X86.Avx2.IsSupported || !System.Runtime.Intrinsics.X86.Fma.IsSupported)
                throw new PlatformNotSupportedException();
            await Task.Run(() => _module.ValidateAsync(_cancellation.Token));
            if (_closed) return;
            _microphone = new MemoryMicrophone(_settings.VoiceDeviceName);
            _recording = true; _stop.IsEnabled = true; _timer.Start();
            ShowRecordingState();
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { if (!_closed) _status.Text = _text["VoiceStartFailed"]; }
        finally { _processing = false; if (_closed) _cancellation.Dispose(); }
    }

    public async Task StopAsync()
    {
        if (!_recording || _processing || _microphone is null) return;
        _recording = false; _processing = true; _timer.Stop(); _stop.IsEnabled = false;
        float[] samples = [];
        try
        {
            samples = _microphone.Stop(); _microphone.Dispose(); _microphone = null;
            _recordingPanel.Visibility=Visibility.Collapsed;_recordingDot.Visibility=Visibility.Collapsed; _status.Text = _text["VoiceTranscribing"];
            string result = await Task.Run(() => _module.TranscribeAsync(samples, _settings.VoiceLanguage, _cancellation.Token));
            if (_closed) return;
            if (_settings.VoiceQuickInsert && result.Length > 0 && await _insert(result)) { Close(); return; }
            ShowReview(result);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { if (!_closed) _status.Text = _text["VoiceRecognitionFailed"]; }
        finally
        {
            Array.Clear(samples); _microphone?.Dispose(); _microphone = null;
            _processing = false; if (_closed) _cancellation.Dispose();
        }
    }

    private void ShowReview(string result)
    {
        _recordingPanel.Visibility=Visibility.Collapsed;_recordingDot.Visibility=Visibility.Collapsed;_clock.Visibility=Visibility.Collapsed; _status.Text = _text[result.Length == 0 ? "VoiceNoSpeech" : "VoiceReadyTitle"];
        _editor.Text = result; _editor.Visibility = Visibility.Visible;
        // The result must scroll inside the editor instead of growing off-screen.
        SizeToContent = SizeToContent.Manual;
        MaxWidth=MaxHeight=double.PositiveInfinity;MinWidth=340;MinHeight=240;
        ResizeMode = ResizeMode.CanResize;
        WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=50,ResizeBorderThickness=new Thickness(5),GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0)});
        Width=Math.Max(Width,600); Height = 460;
        _actions.Children.Clear();
        var add = new Button { Content = _text["VoiceSave"], Margin = new Thickness(0, 0, 8, 0) };
        add.Click += (_, _) => { if (_save(_editor.Text)) { add.IsEnabled = false; _status.Text = _text["VoiceSaved"]; } else _status.Text = _text["VoiceSaveFailed"]; };
        var insert = new Button { Content = _text["VoiceInsert"], Style = (Style)FindResource("PrimaryButton") };
        insert.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_editor.Text)) return;
            insert.IsEnabled = false;
            if (await _insert(_editor.Text)) Close();
            else { _status.Text = _text["VoiceInsertFailed"]; insert.IsEnabled = true; }
        };
        if(_copy is not null){var copyButton=new Button{Content=_text["CopyItem"],Margin=new Thickness(0,0,8,0)};copyButton.Click+=async(_,_)=>{copyButton.IsEnabled=false;bool success=await _copy(_editor.Text);if(!_closed){copyButton.Content=_text[success?"RecognizedTextCopied":"ClipboardWriteFailed"];copyButton.IsEnabled=true;}};_actions.Children.Add(copyButton);}
        _actions.Children.Add(add); _actions.Children.Add(insert);
        _editor.PreviewKeyDown+=async(_,e)=>{if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;if(!string.IsNullOrWhiteSpace(_editor.Text)&&await _insert(_editor.Text))Close();}};
        ThemeService.ApplyWindow(this);
        _input.ActivateSearch();
        UpdateLayout(); QueuePlacement();
    }

}



