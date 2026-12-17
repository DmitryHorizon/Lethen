using Localization = Lethen.App.Services.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shell;
using Lethen.App.Services;

namespace Lethen.App.Views;

internal sealed class OcrResultWindow:Window
{
    private readonly TextBox _editor=new(){AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(0,12,0,12)};
    private readonly TextBlock _status=new();
    private readonly StackPanel _buttons=new(){Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
    private readonly ProgressBar _progress=new(){IsIndeterminate=true,Height=3,Margin=new Thickness(0,18,0,18)};
    private readonly CancellationTokenSource _cancel=new();
    private readonly Localization _text;
    private bool _closed,_processing=true;
    public OcrResultWindow(Localization text,Func<string,Task<bool>> copy,Func<string,bool> save,Func<string,Task<bool>> insert)
    {
        _text=text;Title=text["OcrTitle"];Width=600;Height=400;MinWidth=360;MinHeight=240;ShowInTaskbar=false;Topmost=true;WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.CanResize;
        WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=46,ResizeBorderThickness=new Thickness(5),GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0)});
        var panel=new Grid{Margin=new Thickness(20)};panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});panel.RowDefinitions.Add(new RowDefinition());panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var header=new DockPanel();var close=new Button{Style=(Style)FindResource("QuickCloseButton"),Content=new System.Windows.Shapes.Path{Data=(System.Windows.Media.Geometry)FindResource("IconClose"),Style=(Style)FindResource("VectorIcon")},ToolTip=text["CloseWindow"]};close.Click+=(_,_)=>Close();DockPanel.SetDock(close,Dock.Right);WindowChrome.SetIsHitTestVisibleInChrome(close,true);header.Children.Add(close);header.Children.Add(new TextBlock{Text=text["OcrTitle"],FontSize=16,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});panel.Children.Add(header);
        System.Windows.Automation.AutomationProperties.SetName(close,text["CloseWindow"]);
        _status.Text=text["OcrProcessing"];_status.Style=(Style)FindResource("Caption");Grid.SetRow(_status,1);panel.Children.Add(_status);
        Grid.SetRow(_progress,2);panel.Children.Add(_progress);_editor.Visibility=Visibility.Collapsed;Grid.SetRow(_editor,2);panel.Children.Add(_editor);
        var copyButton=new Button{Content=text["CopyItem"],Margin=new Thickness(0,0,8,0)};copyButton.Click+=async(_,_)=>{copyButton.IsEnabled=false;bool ok=await copy(_editor.Text);if(!_closed){copyButton.Content=text[ok?"RecognizedTextCopied":"ClipboardWriteFailed"];copyButton.IsEnabled=true;}};
        var saveButton=new Button{Content=text["VoiceSave"],Margin=new Thickness(0,0,8,0)};saveButton.Click+=(_,_)=>{if(save(_editor.Text)){_status.Text=text["VoiceSaved"];saveButton.IsEnabled=false;}else _status.Text=text["VoiceSaveFailed"];};
        var insertButton=new Button{Content=text["VoiceInsert"],Style=(Style)FindResource("PrimaryButton")};insertButton.Click+=async(_,_)=>{insertButton.IsEnabled=false;if(await insert(_editor.Text))Close();else if(!_closed){_status.Text=text["VoiceInsertFailed"];insertButton.IsEnabled=true;}};
        _buttons.Children.Add(copyButton);_buttons.Children.Add(saveButton);_buttons.Children.Add(insertButton);_buttons.Visibility=Visibility.Collapsed;Grid.SetRow(_buttons,3);panel.Children.Add(_buttons);Content=panel;
        _editor.TextChanged+=(_,_)=>{bool enabled=!string.IsNullOrWhiteSpace(_editor.Text);foreach(var button in _buttons.Children.OfType<Button>())button.IsEnabled=enabled;};
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){Close();e.Handled=true;}};
        Closed+=(_,_)=>{_closed=true;_cancel.Cancel();if(!_processing)_cancel.Dispose();_editor.Clear();};
    }
    internal async Task RecognizeAsync(OcrModule module,OcrPixels pixels)
    {
        try
        {
            string result=await module.RecognizeAsync(pixels,_cancel.Token);if(_closed)return;
            _progress.Visibility=Visibility.Collapsed;_status.Text=_text[result.Length==0?"OcrNoText":"VoiceReadyTitle"];
            _editor.Text=result;_editor.Visibility=Visibility.Visible;_buttons.Visibility=Visibility.Visible;foreach(var button in _buttons.Children.OfType<Button>())button.IsEnabled=result.Length>0;ThemeService.ApplyWindow(this);Activate();_editor.Focus();
        }
        catch(OperationCanceledException){}
        catch(Exception ex)when(ex is not OutOfMemoryException){if(!_closed){_progress.Visibility=Visibility.Collapsed;_status.Text=_text[ex.Message is "OcrFilesChanged" or "OcrRemovalPending" or "OcrNativeUnavailable"?ex.Message:"OcrFailed"];}}
        finally{Array.Clear(pixels.Rgb);_processing=false;if(_closed)_cancel.Dispose();}
    }
}

