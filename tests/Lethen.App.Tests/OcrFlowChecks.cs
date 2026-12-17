using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;
using Lethen.Core;
using Lethen.Windows;

internal static partial class Program
{
 private static async Task CheckOcrFlow(App app)
 {
  void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
  var module=await PrepareOcr(app);double progress=0;await module.InstallAsync(new Progress<double>(x=>progress=x),CancellationToken.None);await Task.Delay(30);Check(progress==1,"An already installed OCR module is verified without another download");
  Check(!new AppSettings().OcrEnabled&&new AppSettings().OcrHotkeyModifiers==3&&new AppSettings().OcrHotkeyKey==0x54,"OCR is optional with a configurable Ctrl+Alt+T default");
  var normalized=(new AppSettings{OcrHotkeyModifiers=0,OcrHotkeyKey=0}).Normalize();Check(normalized.OcrHotkeyModifiers==3&&normalized.OcrHotkeyKey==0x54,"Invalid OCR shortcut normalizes to the supported default");
  Check(!app.ApplySettings(app.Settings with{OcrEnabled=true,OcrHotkeyModifiers=app.Settings.HotkeyModifiers,OcrHotkeyKey=app.Settings.HotkeyKey},out var conflict)&&conflict==app.Text["OcrShortcutConflict"]&&!app.Settings.OcrEnabled,"OCR conflicts do not replace the existing Quick View shortcut");
  var shell=(NativeShell)typeof(App).GetField("_shell",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(app)!;int requests=0;Action observed=()=>requests++;shell.OcrRequested+=observed;
  try
  {
   bool registered=false;for(uint key=0x80;key<=0x87&&!registered;key++)registered=shell.TrySetOcrHotkey(true,7,key);Check(registered,"OCR shortcut can be registered independently of Quick View and dictation");
   int id=(int)typeof(NativeShell).GetField("_ocrHotkeyId",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(shell)!;
   object[] message={IntPtr.Zero,0x0312,(nint)id,IntPtr.Zero,false};typeof(NativeShell).GetMethod("WndProc",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(shell,message);
   Check(requests==1&&(bool)message[4],"OCR hotkey dispatch reaches its dedicated action");
  }
  finally{shell.TrySetOcrHotkey(false,3,0x54);shell.OcrRequested-=observed;}
  await app.ToggleOcrAsync();Check(!app.Windows.OfType<OcrSelectionOverlay>().Any(),"The test host cannot start a real desktop capture through the OCR command");
  app.ShowSettings();var settings=app.Windows.OfType<SettingsWindow>().Single();settings.UpdateLayout();Check(settings.FindName("DownloadOcrButton") is Button&&settings.FindName("DeleteOcrButton") is Button&&settings.FindName("StartOcrButton") is Button,"OCR download, removal and selection controls exist in local modules");settings.Close();
  using(var selection=new OcrSelection())
  {
   var task=selection.SelectAsync([]);selection.Begin(120,80);selection.Move(-50,-20);Check(selection.Area==new ScreenArea(-50,-20,170,100),"Selection uses physical coordinates including negative monitor origins and reverse dragging");selection.Finish(-50,-20);Check(await task==new ScreenArea(-50,-20,170,100),"Selected physical area is returned after overlays close");
  }
  using(var canceled=new OcrSelection()){var task=canceled.SelectAsync([]);canceled.Cancel();Check(await task is null,"Canceled selection produces no capture area");}
  using(var selection=new OcrSelection())
  {
   var task=selection.SelectAsync([new ScreenArea(20000,20000,500,300)]);await Task.Delay(30);var overlay=app.Windows.OfType<OcrSelectionOverlay>().Single();overlay.UpdateLayout();
   Check(overlay.Cursor is not null&&overlay.Cursor!=Cursors.Cross&&!overlay.ShowActivated&&overlay.ResizeMode==ResizeMode.NoResize,"Selection overlay has a crosshair and does not activate or resize");
   ThemeService.ApplyWindow(overlay);Check(overlay.Background==Brushes.Transparent&&overlay.AllowsTransparency,"Theme changes cannot replace the transparent selection overlay background");selection.Cancel();await task;
  }
  var fixture=new Window{Width=1000,Height=250,Left=100,Top=100,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,ShowActivated=false,Topmost=true,Background=Brushes.White,Content=new TextBlock{Text="Проверка Windows: mixed language 42",Foreground=Brushes.Black,FontSize=24,Margin=new Thickness(24)}};
  fixture.Show();fixture.UpdateLayout();await Task.Delay(150);
  try
  {
   var transform=PresentationSource.FromVisual(fixture)!.CompositionTarget!.TransformToDevice;int width=(int)(fixture.ActualWidth*transform.M11),height=(int)(fixture.ActualHeight*transform.M22);
   var nativePixels=OcrScreen.CaptureOwnWindow(new WindowInteropHelper(fixture).Handle,width,height);string captured=await module.RecognizeAsync(nativePixels,CancellationToken.None);Array.Clear(nativePixels.Rgb);
   Check(captured.Contains("Windows")&&captured.Contains("Проверка")&&captured.Contains("42"),"Native capture reads only our synthetic window and produces recognizable RGB pixels");
  }
  finally{fixture.Close();}
  int copied=0,saved=0,inserted=0;string? received=null;
  var result=new OcrResultWindow(app.Text,text=>{copied++;received=text;return Task.FromResult(true);},text=>{saved++;received=text;return true;},text=>{inserted++;received=text;return Task.FromResult(true);});
  result.Left=20000;result.Top=20000;result.Show();ThemeService.ApplyWindow(result);
  var pixels=RenderOcrFixture("Проверка Windows: mixed language 42",false,24);await result.RecognizeAsync(module,pixels);result.UpdateLayout();
  var editor=Visuals<TextBox>(result).Single();Check(editor.Text.Contains("Windows")&&editor.Text.Contains("Проверка")&&copied==0&&saved==0&&inserted==0,"OCR review is editable and does not automatically copy, insert or save recognized text");
  Check(pixels.Rgb.All(x=>x==0),"Captured pixel bytes are released from the session buffer after recognition");
  editor.Text="Edited mixed text: готово 42";
  Visuals<Button>(result).Single(x=>Equals(x.Content,app.Text["CopyItem"])).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(20);
  Check(copied==1&&received==editor.Text,"Copy explicitly receives the edited result");
  Visuals<Button>(result).Single(x=>Equals(x.Content,app.Text["VoiceSave"])).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(saved==1&&received==editor.Text,"History receives text only through the explicit save action");
  result.Close();Check(!result.IsVisible,"A completed OCR result closes without a disposed-cancellation error");
  var cancelled=new OcrResultWindow(app.Text,_=>Task.FromResult(false),_=>false,_=>Task.FromResult(false));cancelled.Show();var canceledPixels=RenderOcrFixture("Canceled recognition fixture",false,24);cancelled.Close();await cancelled.RecognizeAsync(module,canceledPixels);Check(canceledPixels.Rgb.All(x=>x==0),"Closing during OCR cancels recognition and clears pixels");
  try{new OcrPixels(12000,12000,[]).Validate();throw new Exception("Oversized area accepted");}catch(System.IO.InvalidDataException){Console.WriteLine("PASS Oversized selections are rejected before native OCR");}
  await module.RemoveAsync(CancellationToken.None);Check(module.IsRemovalPending&&!module.IsInstalled,"Loaded OCR libraries are disabled and scheduled for safe removal on restart");
 }
}
