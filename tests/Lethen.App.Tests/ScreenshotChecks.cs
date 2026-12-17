using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;
using Lethen.Core;
using Lethen.Windows;

internal static partial class Program
{
    private static async Task CheckScreenshot(App app)
    {
        int passed=0;void Check(bool condition,string message){if(!condition)throw new Exception(message);passed++;Console.WriteLine("PASS "+message);}
        var left=new ScreenArea(-4,-1,4,4);
        var right=new ScreenArea(0,0,5,4);
        byte tone=51;
        using(var frame=new FrozenDesktop([left,right],screen=>
        {
            var data=Enumerable.Repeat(screen==left?tone:(byte)155,screen.Width*screen.Height*4).ToArray();
            return BitmapSource.Create(screen.Width,screen.Height,96,96,PixelFormats.Bgr32,null,data,screen.Width*4);
        }))
        {
            tone=255;
            var crop=frame.Crop(new ScreenArea(-2,-1,5,4));
            var rgb=ScreenshotDocument.ToOcrPixels(crop);
            Check(rgb.Rgb[0]==51&&rgb.Rgb[6]==0&&rgb.Rgb[21]==155&&rgb.Rgb[^1]==155,"Frozen cross-monitor crop preserves frame, offsets and gaps in OCR");
            frame.Dispose();
            Check(crop.PixelWidth==5&&ScreenshotDocument.ToOcrPixels(crop).Rgb[0]==51,"Editor keeps only the cropped image after release");
        }
        await CheckMarkerSmoothing(Check);
        var original=ScreenshotFixture(240,160);var doc=new ScreenshotDocument(original);
        var shotDefault=new AppSettings();Check(shotDefault.ScreenshotEnabled&&shotDefault.ScreenshotHotkeyModifiers==3&&shotDefault.ScreenshotHotkeyKey==0x50,"Screenshot shortcut has a dedicated configurable Ctrl+Alt+P default");
        var normal=(shotDefault with{ScreenshotHotkeyModifiers=0,ScreenshotHotkeyKey=0,ImageEditorPath="relative.exe"}).Normalize();Check(normal.ScreenshotHotkeyKey==0x50&&normal.ImageEditorPath=="","Invalid screenshot preferences normalize without a relative executable");
        var before=app.Settings;Check(!app.ApplySettings(before with{ScreenshotEnabled=true,ScreenshotHotkeyModifiers=before.HotkeyModifiers,ScreenshotHotkeyKey=before.HotkeyKey},out _),"Conflicting screenshot hotkey does not replace Quick View");
        await app.ToggleScreenshotAsync();Check(!app.Windows.OfType<OcrSelectionOverlay>().Any(),"Isolated test host refuses real desktop capture");
        var shell=(NativeShell)typeof(App).GetField("_shell",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(app)!;int dispatch=0;Action observed=()=>dispatch++;shell.ScreenshotRequested+=observed;
        try
        {
            shell.TrySetScreenshotHotkey(false,before.ScreenshotHotkeyModifiers,before.ScreenshotHotkeyKey);Check(shell.TrySetScreenshotHotkey(true,7,0x76),"Screenshot hotkey registers separately from voice and OCR");
            int id=(int)typeof(NativeShell).GetField("_screenshotHotkeyId",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(shell)!;object[] values=[(nint)0,0x0312,(nint)id,(nint)0,false];typeof(NativeShell).GetMethod("WndProc",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(shell,values);Check(dispatch==1,"Native shortcut dispatch reaches screenshot action");
        }
        finally{shell.TrySetScreenshotHotkey(before.ScreenshotEnabled,before.ScreenshotHotkeyModifiers,before.ScreenshotHotkeyKey);shell.ScreenshotRequested-=observed;}
        var baseline=Pixels(await doc.RenderAsync(0,null,CancellationToken.None));
        var redaction=new ScreenshotEdit(ScreenshotTool.Black,new Point(20.2,20.2),new Point(80.8,70.8),Colors.Black);
        Check(doc.Add(redaction),"Redaction command is admitted without modifying the source");
        var black=await doc.RenderAsync(0,null,CancellationToken.None);var bytes=Pixels(black);
        bool hidden=true;for(int y=20;y<71;y++)for(int x=20;x<81;x++){int i=(y*240+x)*4;hidden&=bytes[i]==0&&bytes[i+1]==0&&bytes[i+2]==0&&bytes[i+3]==255;}
        Check(hidden,"Black redaction replaces every covered pixel with fully opaque black, including fractional edges");
        var png=ScreenshotDocument.EncodePng(black);using(var stream=new MemoryStream(png,false)){
            var decoder=new PngBitmapDecoder(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);Check(decoder.Frames.Count==1&&Pixels(decoder.Frames[0]).SequenceEqual(bytes),"Exported PNG contains exactly the flattened visible image");}
        var cropped=await doc.RenderAsync(0,new Rect(24,24,40,30),CancellationToken.None);var ocrImage=ScreenshotDocument.ToOcrPixels(cropped);Check(ocrImage.Width==40&&ocrImage.Height==30&&ocrImage.Rgb.All(x=>x==0),"OCR receives only the selected processed fragment and cannot read redacted pixels");Array.Clear(ocrImage.Rgb);
        try{ScreenshotDocument.EncodePng(original,1024);throw new Exception("Encoded quota ignored");}catch(InvalidDataException e)when(e.Message=="ShotEncodedTooLarge"){Check(true,"PNG encoding stops at its byte quota with an actionable error");}
        var dib=ScreenshotClipboardPayload.CreateDib(png);Check(ClipboardPayloadValidator.TryImage("CF_DIB",dib,out int dw,out int dh)&&dw==240&&dh==160,"Screenshot transfer supplies a standard bitmap fallback as well as PNG");
        doc.Undo();Check(Pixels(await doc.RenderAsync(0,null,CancellationToken.None)).SequenceEqual(baseline),"Undo returns the complete original raster without a saved bitmap per edit");doc.Redo();Check(Pixels(await doc.RenderAsync(0,null,CancellationToken.None)).SequenceEqual(bytes),"Redo restores the same flattened redaction");doc.Undo();
        var focus=new ScreenshotEdit(ScreenshotTool.Focus,new Point(70,45),new Point(160,110),Colors.Red,Blur:5,Saturation:0,Brightness:-.5);doc.Add(focus);var focused=Pixels(await doc.RenderAsync(0,null,CancellationToken.None));
        bool inside=true,gray=true;for(int y=0;y<160;y++)for(int x=0;x<240;x++){int p=(y*240+x)*4;if(x>=70&&x<160&&y>=45&&y<110)inside&=focused.AsSpan(p,4).SequenceEqual(baseline.AsSpan(p,4));else gray&=focused[p]==focused[p+1]&&focused[p+1]==focused[p+2];}
        Check(inside&&gray&&!focused.SequenceEqual(baseline),"Spotlight combines blur, desaturation and dimming while preserving the selected area");doc.Undo();
        doc.Add(new(ScreenshotTool.Marker,new Point(20,100),new Point(200,100),Colors.Gold,18,Points:[new(20,100),new(200,100)]));var marked=Pixels(await doc.RenderAsync(0,null,CancellationToken.None));Check(!marked.SequenceEqual(baseline)&&marked[(100*240+100)*4+3]==255,"Colored highlighter blends into the image without creating transparency in the exported screenshot");doc.Undo();
        foreach(var tool in new[]{ScreenshotTool.Arrow,ScreenshotTool.Frame,ScreenshotTool.Line,ScreenshotTool.Pixelate,ScreenshotTool.Blur})
        {
            doc.Add(new(tool,new(25,25),new(190,120),Colors.Red,3,Blur:6));Check(!Pixels(await doc.RenderAsync(0,null,CancellationToken.None)).SequenceEqual(baseline),tool+" changes the resulting image");doc.Undo();
        }
        using(var cancel=new CancellationTokenSource()){cancel.Cancel();try{await doc.RenderAsync(0,null,cancel.Token);throw new Exception("Canceled rendering ran");}catch(OperationCanceledException){Check(true,"Canceled image processing produces no result");}}
        var limited=new ScreenshotDocument(original);for(int i=0;i<ScreenshotDocument.MaximumEdits;i++)limited.Add(new(ScreenshotTool.Line,new(1,1),new(5,5),Colors.Red));Check(!limited.Add(redaction),"Command history has an explicit bound");
        int copies=0,saves=0,inserts=0,external=0;OcrPixels? received=null;
        bool copySucceeds=true,saveSucceeds=true;byte[]? copiedPng=null,savedPng=null;
        var window=new ScreenshotWindow(doc,app.Text,png=>{copies++;copiedPng=png.ToArray();return Task.FromResult(copySucceeds);},png=>{saves++;savedPng=png.ToArray();return saveSucceeds;},_=>{inserts++;return Task.FromResult(true);},image=>{received=image;return Task.CompletedTask;},_=>{external++;return Task.FromResult(true);},()=>"Synthetic editor");
        window.Left=20000;window.Top=20000;window.Show();ThemeService.ApplyWindow(window);window.UpdateLayout();await Task.Delay(60);
        try
        {
            Check(window.Title==app.Text["ShotTitle"]&&window.ResizeMode==ResizeMode.CanResize,"Editor uses the agreed title and resizable native window");
            Check(copies+saves+inserts+external==0,"Opening an editor never writes Clipboard, history or files");
            window.Width=800;window.Height=520;window.UpdateLayout();Check(window.Viewport.ActualWidth>600&&window.Viewport.ActualHeight>100,"The editor leaves a usable viewport at its compact supported size");
            var viewport=window.Viewport;viewport.Fit();var anchor=new Point(viewport.ActualWidth/2,viewport.ActualHeight/2);var imagePoint=viewport.ToImage(anchor);viewport.ZoomAt(4,anchor);Check((viewport.ToImage(anchor)-imagePoint).Length<.001,"Wheel zoom keeps the image point beneath the cursor stable");
            viewport.ActualPixels();Check(Math.Abs(viewport.ZoomPercent-100)<.0001,"Actual-size control restores one image pixel per physical display pixel");
            viewport.ZoomAt(5,anchor);var initial=viewport.ImageToView(new Point(120,80));viewport.Pan(new Vector(20,10));var moved=viewport.ImageToView(new Point(120,80));Check((moved-initial-new Vector(20,10)).Length<.001,"Panning changes only the viewport, not screenshot coordinates");
            await window.RecognizeAreaAsync(new Rect(20,20,50,40));Check(received is {Width:50,Height:40}&&received.Rgb.All(x=>x==0),"Editor OCR dispatch is selection-only and releases pixels after the callback");
            window.ChooseTool(ScreenshotTool.Focus);
            void DrawFocus(){viewport.BeginStroke(focus.Start);viewport.CompleteStroke(focus.End,false);}
            int editCount=doc.Edits.Count;DrawFocus();
            var sliders=Visuals<Slider>(window).ToArray();
            Check(viewport.RectangleBounds==focus.Area&&sliders.Length==4&&sliders.All(s=>s.IsEnabled),"Spotlight opens an editable frame with four independent effect sliders");
            foreach(var slider in sliders)slider.Value=slider.Maximum/2;
            viewport.BeginRectangleDrag(viewport.ImageToView(new Point(220,140)));
            await Task.Delay(180);Check(doc.Edits.Count==editCount+1&&doc.Edits[^1].Blur>0&&doc.Edits[^1].Saturation<1&&doc.Edits[^1].Brightness>0,"Spotlight confirms combined settings as one undoable command");
            DrawFocus();window.HandleEditorShortcut(System.Windows.Input.Key.Z,System.Windows.Input.ModifierKeys.Control);await Task.Delay(50);Check(doc.Edits.Count==editCount+1,"Canceling spotlight settings does not change the document");
            var export=typeof(ScreenshotWindow).GetMethod("ExportAsync",BindingFlags.Instance|BindingFlags.NonPublic)!;
            await(Task)export.Invoke(window,["copy"])!;await(Task)export.Invoke(window,["external"])!;
            Check(copies==1&&saves==1&&external==1&&inserts==0&&copiedPng is not null&&savedPng is not null&&copiedPng.SequenceEqual(savedPng),"Copy dispatches the same flattened PNG to Clipboard and Library exactly once; external export stays separate");
            Check(!Visuals<Button>(window).Any(b=>System.Windows.Automation.AutomationProperties.GetName(b)==app.Text["VoiceSave"]),"Screenshot editor has no redundant history-only action");
            saveSucceeds=false;await(Task)export.Invoke(window,["copy"])!;
            Check(copies==2&&saves==2&&Visuals<TextBlock>(window).Any(t=>t.Text==app.Text["ShotCopiedNotSaved"]),"History rejection reports partial success without claiming that the image was saved");
            copySucceeds=false;await(Task)export.Invoke(window,["copy"])!;
            Check(copies==3&&saves==2&&Visuals<TextBlock>(window).Any(t=>t.Text==app.Text["ShotActionFailed"]),"Failed Clipboard copy does not add an unexpected history entry");
        }
        finally{while(doc.CanUndo)doc.Undo();window.Close();}
        Check(!ExternalImageEditor.IsUsable(@"\\server\share\editor.exe")&&!ExternalImageEditor.IsUsable("relative.exe"),"External editor paths cannot invoke a relative program or UNC executable");
        var large=new ScreenshotDocument(ScreenshotFixture(5000,2400));var timer=System.Diagnostics.Stopwatch.StartNew();var preview=await large.RenderAsync(1800,null,CancellationToken.None);Check(preview.PixelWidth<=1800&&large.Width==5000&&large.Height==2400,"Large screenshots fit a bounded preview without resizing the original");
        var largePng=ScreenshotDocument.EncodePng(large.Source);Check(ClipboardPayloadValidator.TryImage("PNG",largePng,out int lw,out int lh)&&lw==5000&&lh==2400,"Validated compressed screenshots can exceed the old four-megapixel limit");
        var thumb=ClipboardPayloadValidator.CreateImagePreview("PNG",largePng);Check(thumb is not null&&thumb.PixelWidth<=320&&thumb.PixelHeight<=320,"Library thumbnails decode at preview size rather than retaining the large raster");
        var raw=ScreenshotClipboardPayload.CreateDib(largePng);Check(raw.Length==40+5000*3*2400,"Large-image Clipboard fallback retains full source resolution");Array.Clear(raw);Array.Clear(largePng);
        double largeTransferMs=timer.Elapsed.TotalMilliseconds;timer.Restart();large.Add(new(ScreenshotTool.Focus,new(1000,500),new(2500,1500),Colors.Red,Blur:5,Saturation:.4,Brightness:-.4));
        var largeFiltered=await large.RenderAsync(0,null,CancellationToken.None);Check(largeFiltered.PixelWidth==5000&&largeFiltered.PixelHeight==2400,"Full-quality combined spotlight retains large screenshot dimensions");Console.WriteLine($"SCREENSHOT_FILTERED_12MP {timer.Elapsed.TotalMilliseconds:F0}ms");
        Console.WriteLine($"SCREENSHOT_LARGE 12MP preview+PNG+validation+thumbnail+DIB {largeTransferMs:F0}ms");
        try{new ScreenArea(0,0,8000,4001).Validate(ScreenshotDocument.MaximumPixels);throw new Exception("Oversized capture allowed");}catch(InvalidOperationException){Check(true,"Screen selection rejects captures over the 32MP budget");}
        var module=await PrepareOcr(app);var visual=new DrawingVisual();using(var drawing=visual.RenderOpen()){
            drawing.DrawRectangle(Brushes.White,null,new Rect(0,0,1500,300));drawing.DrawText(new FormattedText("Screenshot editor: Windows example",System.Globalization.CultureInfo.GetCultureInfo("en-US"),FlowDirection.LeftToRight,new Typeface("Segoe UI"),26,Brushes.Black,1),new Point(25,25));
            drawing.DrawText(new FormattedText("Excluded lower line",System.Globalization.CultureInfo.GetCultureInfo("en-US"),FlowDirection.LeftToRight,new Typeface("Segoe UI"),26,Brushes.Black,1),new Point(25,160));}
        var textImage=new RenderTargetBitmap(1500,300,96,96,PixelFormats.Pbgra32);textImage.Render(visual);textImage.Freeze();var textDocument=new ScreenshotDocument(textImage);
        var selectedText=ScreenshotDocument.ToOcrPixels(await textDocument.RenderAsync(0,new Rect(0,0,1500,100),CancellationToken.None));
        try{string recognized=await module.RecognizeAsync(selectedText,CancellationToken.None);Check(recognized.Contains("Screenshot")&&recognized.Contains("Windows")&&!recognized.Contains("Excluded"),"Tesseract recognizes the chosen screenshot fragment without importing text outside the selection");}finally{Array.Clear(selectedText.Rgb);}
        Console.WriteLine($"SCREENSHOT_RESULT {passed} checks passed; no user Clipboard, screenshots, microphone or external process accessed");
    }
    private static byte[] Pixels(BitmapSource source){var image=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);var bytes=new byte[source.PixelWidth*source.PixelHeight*4];image.CopyPixels(bytes,source.PixelWidth*4,0);return bytes;}
    private static BitmapSource ScreenshotFixture(int width,int height)
    {
        var bytes=new byte[width*height*4];for(int y=0;y<height;y++)for(int x=0;x<width;x++){int p=(y*width+x)*4;bytes[p]=(byte)(x%31*8);bytes[p+1]=(byte)(y%29*8);bytes[p+2]=(byte)((x+y)%23*10);bytes[p+3]=255;}
        var image=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,bytes,width*4);image.Freeze();Array.Clear(bytes);return image;
    }
}
