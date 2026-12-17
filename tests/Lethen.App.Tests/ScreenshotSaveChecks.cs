using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;

internal static partial class Program
{
    private static async Task CheckScreenshotSave(App app)
    {
        int count=0;
        void Check(bool condition,string label)
        {
            if(!condition)throw new Exception(label);
            count++;Console.WriteLine("PASS "+label);
        }
        string directory=Directory.CreateTempSubdirectory("Lethen-save-test-").FullName;
        string path=Path.Combine(directory,"Снимок.png");
        var document=new ScreenshotDocument(ScreenshotFixture(240,160));
        ScreenshotWindow.PngDestination? destination=null;
        int prompts=0,requests=0,transfers=0;
        string suggestedName="";
        bool allowClose=false;
        var window=new ScreenshotWindow(document,app.Text,
            _=>{transfers++;return Task.FromResult(true);},_=>{transfers++;return true;},
            _=>Task.FromResult(false),_=>Task.CompletedTask,_=>Task.FromResult(false),()=>"Test editor",
            ()=>{prompts++;return allowClose;},choosePngDestination:name=>{requests++;suggestedName=name;return destination;})
            {Left=20000,Top=20000,Width=780,Height=500,ShowActivated=false,ShowInTaskbar=false};
        window.Show();window.UpdateLayout();
        try
        {
            Button Button(string key)=>Visuals<Button>(window).Single(control=>AutomationProperties.GetName(control)==app.Text[key]);
            void Click(string key)=>Button(key).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            async Task WaitForSave()
            {
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
                while(!Button("ShotSaveAs").IsEnabled)await Task.Delay(20,timeout.Token);
            }
            BitmapSource ReadPng()
            {
                using var stream=File.OpenRead(path);
                return new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
            }

            Click("ShotCanvasBounds");
            var canvas=window.Viewport;
            canvas.SetComposition(new Rect(-10,0,250,160));
            Click("ShotDone");
            window.ChooseTool(ScreenshotTool.Black);
            canvas.BeginStroke(new(20,10));canvas.CompleteStroke(new(90,60),false);
            Click("ShotSaveAs");
            Check(requests==1&&suggestedName.StartsWith("Lethen ")&&suggestedName.EndsWith(".png")&&
                suggestedName.IndexOfAny(Path.GetInvalidFileNameChars())<0,
                "The visible Save as button opens the chooser with a Windows-safe PNG filename");
            Check(!File.Exists(path)&&canvas.HasShapeDraft&&document.Edits.Count==1,
                "Canceling the chooser keeps the draft and does not write a file");
            window.Close();
            Check(window.IsVisible&&prompts==1,"Canceling the chooser leaves the tab unsaved");

            destination=new(path,false);
            canvas.ZoomAt(.6,canvas.ImageToView(new(125,80)));
            Check(window.HandleEditorShortcut(Key.S,ModifierKeys.Control),"Ctrl+S uses the same save route");
            await WaitForSave();
            var output=ReadPng();
            var expected=Pixels(await document.RenderAsync(0,null,CancellationToken.None));
            Check(window.IsVisible&&document.Edits.Count==2&&!canvas.HasShapeDraft&&File.Exists(path),
                "Saving commits the draft and keeps the tab open");
            Check(output.PixelWidth==250&&output.PixelHeight==160&&Pixels(output).SequenceEqual(expected)&&transfers==0,
                "The disk PNG uses the full canvas and includes its final edits without copying or writing to history");
            Check(Visuals<TextBlock>(window).Any(block=>block.Text==app.Text["ShotFileSaved"]),"Successful save reports completion");
            var originalFile=File.ReadAllBytes(path);

            window.ChooseTool(ScreenshotTool.Arrow);
            canvas.BeginStroke(new(150,80));canvas.CompleteStroke(new(225,135),false);
            canvas.BeginSegmentDrag(canvas.ImageToView(new(12,120)));
            window.Close();
            Check(window.IsVisible&&prompts==2,"A new edit after saving requires confirmation again");
            window.HandleEditorShortcut(Key.S,ModifierKeys.Control);
            await WaitForSave();
            Check(File.ReadAllBytes(path).SequenceEqual(originalFile)&&Directory.GetFiles(directory).Length==1&&
                Visuals<TextBlock>(window).Any(block=>block.Text==app.Text["ShotFileSaveFailed"]),
                "A collision without approval preserves the existing file and leaves no temporary output");
            window.Close();
            Check(window.IsVisible&&prompts==3,"A failed save does not mark the edits as saved");

            destination=new(path,true);
            Click("ShotSaveAs");
            await WaitForSave();
            expected=Pixels(await document.RenderAsync(0,null,CancellationToken.None));
            Check(!File.ReadAllBytes(path).SequenceEqual(originalFile)&&Pixels(ReadPng()).SequenceEqual(expected)&&
                Directory.GetFiles(directory).Length==1,"An approved replacement writes the edited PNG cleanly");
            window.HandleEditorShortcut(Key.Z,ModifierKeys.Control);
            window.Close();
            Check(window.IsVisible&&prompts==4,"Undoing a saved edit makes the current revision unsaved");
            window.HandleEditorShortcut(Key.Y,ModifierKeys.Control);
            window.Close();
            Check(!window.IsVisible&&prompts==4,"Returning to the saved revision closes without a discard prompt");
        }
        finally
        {
            allowClose=true;
            if(window.IsVisible)window.Close();
            File.Delete(path);
            Directory.Delete(directory);
        }
        Console.WriteLine($"SCREENSHOT_SAVE_RESULT {count} checks passed; synthetic images and local test files");
    }
}
