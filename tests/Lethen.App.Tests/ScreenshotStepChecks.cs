using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;

internal static partial class Program
{
    private static async Task CheckScreenshotSteps(App app)
    {
        int count=0;
        void Check(bool condition,string label)
        {
            if(!condition)throw new Exception(label);
            count++;Console.WriteLine("PASS "+label);
        }
        var image=ScreenshotFixture(320,200);
        var document=new ScreenshotDocument(image);
        var first=new ScreenshotStep(1,new Point(40,36),32,Colors.Fuchsia);
        async Task<byte[]> Render()=>Pixels(await document.RenderAsync(0,null,CancellationToken.None));
        var original=await Render();
        Check(document.AddStep(first)&&document.NextStepNumber()==2&&!(await Render()).SequenceEqual(original),
            "A numbered circle is rendered into the image and advances the document counter");
        document.Add(new(ScreenshotTool.Black,new(12,8),new(70,66),Colors.Black));
        var covered=await Render();
        Check(document.AddStep(first with{Number=7,Color=Colors.Gold},0)&&(await Render()).SequenceEqual(covered),
            "Editing a point under a later mask keeps the masked image identical");
        Check(document.AddStep(first with{Center=new(120,80),Size=40},0)&&!(await Render()).SequenceEqual(covered),
            "Moving a point updates its existing layer instead of leaving a second circle");
        document.Undo();Check((await Render()).SequenceEqual(covered),"Undo restores the older point placement");
        document.Redo();
        Check(document.ResizeCanvas(new Rect(-9,-5,329,205))&&document.StepPlacements().Single().OnCanvas.Center==new Point(129,85),
            "Point selection stays aligned after expanding the canvas");

        var alphabet=new ScreenshotDocument(image);
        var uppercase=first with{Number=26,LabelStyle=StepLabelStyle.Uppercase};
        Check(alphabet.AddStep(uppercase)&&alphabet.NextStepNumber(StepLabelStyle.Uppercase)==27&&
            (uppercase with{Number=27}).Label=="AA"&&(uppercase with{Number=27,LabelStyle=StepLabelStyle.Lowercase}).Label=="aa",
            "Alphabetic numbering rolls from Z to AA and preserves case");
        Check(ScreenshotStep.TryParseLabel("aa",out int ordinal,out var style)&&ordinal==27&&style==StepLabelStyle.Lowercase&&
            !ScreenshotStep.TryParseLabel("aA",out _,out _)&&!ScreenshotStep.TryParseLabel("А",out _,out _),
            "Editing recognizes Latin labels and rejects mixed-case or Cyrillic lookalikes");

        const int badgeImageSize=100;
        var white=BitmapSource.Create(badgeImageSize,badgeImageSize,96,96,PixelFormats.Bgra32,null,
            Enumerable.Repeat((byte)255,badgeImageSize*badgeImageSize*4).ToArray(),badgeImageSize*4);
        white.Freeze();
        foreach(var (letter,format) in new (int,StepLabelStyle)[]
        {
            (1,StepLabelStyle.Uppercase),(2,StepLabelStyle.Uppercase),(1,StepLabelStyle.Lowercase),(2,StepLabelStyle.Lowercase),
            (7,StepLabelStyle.Lowercase),(1,StepLabelStyle.Numeric),(27,StepLabelStyle.Uppercase),(999,StepLabelStyle.Numeric)
        })
        {
            var badge=new ScreenshotDocument(white);
            var marker=first with{Number=letter,LabelStyle=format,Center=new Point(50,50),Size=56,Color=Colors.Gold};
            badge.AddStep(marker);
            var pixels=Pixels(await badge.RenderAsync(0,null,CancellationToken.None));
            var ink=new List<Point>();
            for(int y=0;y<badgeImageSize;y++)for(int x=0;x<badgeImageSize;x++)
            {
                int index=(y*badgeImageSize+x)*4;
                if(pixels[index+2]<154&&pixels[index+1]<154)ink.Add(new Point(x+.5,y+.5));
            }
            Check(ink.Count>0&&Math.Abs((ink.Min(p=>p.X)+ink.Max(p=>p.X))/2-50)<=1&&
                Math.Abs((ink.Min(p=>p.Y)+ink.Max(p=>p.Y))/2-50)<=1,
                "Visible glyph pixels are centered in both axes: "+marker.Label);
        }

        var ui=new ScreenshotDocument(image);
        var second=new ScreenshotDocument(ScreenshotFixture(160,120));
        var saved=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var window=new ScreenshotWindow(ui,app.Text,bytes=>{saved.TrySetResult(bytes.ToArray());return Task.FromResult(true);},
            _=>true,_=>Task.FromResult(false),_=>Task.CompletedTask,_=>Task.FromResult(false),()=>"Test editor",()=>true)
            {Left=20000,Top=20000,Width=780,Height=500,ShowActivated=false,ShowInTaskbar=false};
        window.Show();window.UpdateLayout();
        void Click(string key)
        {
            window.UpdateLayout();
            Visuals<Button>(window).Single(button=>AutomationProperties.GetName(button)==app.Text[key]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        TextBox Number()=>Visuals<TextBox>(window).Single(box=>AutomationProperties.GetName(box)==app.Text["ShotStepLabel"]);
        void SelectFormat(StepLabelStyle format)
        {
            window.UpdateLayout();
            Visuals<ComboBox>(window).Single(box=>AutomationProperties.GetName(box)==app.Text["ShotStepFormat"]).SelectedValue=format.ToString();
        }
        try
        {
            Click("ShotStep");
            Check(Visuals<Button>(window).Any(button=>AutomationProperties.GetName(button)==app.Text["ShotColor"]),
                "The color button is visible before the first point is placed");
            var sizePicker=Visuals<Slider>(window).Single(slider=>AutomationProperties.GetName(slider)==app.Text["ShotTextSize"]);
            sizePicker.Value=36;
            var firstColor=window.CreateColorPicker((_,_)=>Colors.RoyalBlue);
            try
            {
                var content=(FrameworkElement)firstColor.Content;
                content.Measure(new Size(348,350));
                content.Arrange(new Rect(0,0,348,350));
                Visuals<Button>(content).Single(button=>Equals(button.Content,app.Text["AccentCustom"])).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            finally{if(firstColor.IsVisible)firstColor.Close();}
            window.BeginStepAt(new Point(42,48),1);window.BeginStepAt(new Point(112,48),1);window.UpdateLayout();
            Check(ui.StepPlacements().Select(item=>item.Step.Number).SequenceEqual([1,2])&&window.Viewport.ActualHeight>100&&
                ui.StepPlacements().All(item=>item.Step.Color==Colors.RoyalBlue&&item.Step.Size==36),
                "The first two numbered points use the color and size selected before drawing");
            Check(window.BeginStepAt(new Point(42,48),1),"A click inside a point selects it for dragging");
            window.MoveStep(new Vector(12,20));Click("ShotDone");
            Check(ui.StepPlacements()[0].OnCanvas.Center==new Point(54,68),"Dragging and confirming moves the existing circle");
            window.BeginStepAt(new Point(54,68),2);window.UpdateLayout();
            Check(Number().Text=="1","Double-click reopens the existing number");
            Number().Text="0";Click("ShotDone");
            Check(ui.StepPlacements()[0].Step.Number==1&&Number().Text=="0","An invalid number cannot overwrite the point");
            Number().Text="8";
            Visuals<Slider>(window).Single(slider=>AutomationProperties.GetName(slider)==app.Text["ShotTextSize"]).Value=44;
            var colors=window.CreateColorPicker((_,_)=>Colors.Gold);
            colors.Left=20000;colors.Top=20000;colors.WindowStartupLocation=WindowStartupLocation.Manual;colors.ShowActivated=false;
            colors.Show();colors.UpdateLayout();
            try{Visuals<Button>(colors).Single(button=>Equals(button.Content,app.Text["AccentCustom"])).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
            finally{if(colors.IsVisible)colors.Close();}
            Click("ShotDone");
            Check(ui.StepPlacements()[0].Step is {Number:8,Size:44} edited&&edited.Color==Colors.Gold,
                "Number, size and custom color update together");
            Check(window.HandleEditorShortcut(Key.Z,ModifierKeys.Control)&&ui.StepPlacements()[0].Step is {Number:1,Size:36},
                "Ctrl+Z reverts edits to a numbered point");
            Check(window.HandleEditorShortcut(Key.Y,ModifierKeys.Control)&&ui.StepPlacements()[0].Step.Number==8,
                "Redo restores the edited point");
            SelectFormat(StepLabelStyle.Uppercase);
            window.BeginStepAt(new Point(178,48),1);window.BeginStepAt(new Point(245,48),1);
            SelectFormat(StepLabelStyle.Lowercase);
            window.BeginStepAt(new Point(178,120),1);window.BeginStepAt(new Point(245,120),1);
            Check(ui.StepPlacements().Select(item=>item.Step.Label).SequenceEqual(["8","2","A","B","a","b"])&&ui.NextStepNumber()==9,
                "The format selector creates independent sequences on the same tab");
            window.BeginStepAt(new Point(178,48),2);window.UpdateLayout();
            Check(Number().Text=="A","Double-click shows the letter label in the field");
            Number().Text="z";Click("ShotDone");
            Check(ui.StepPlacements()[2].Step.Label=="z"&&ui.NextStepNumber(StepLabelStyle.Lowercase)==27,
                "Editing a marker can change its letter and register");
            SelectFormat(StepLabelStyle.Numeric);
            window.AddCapture(second,_=>Task.FromResult(true),_=>true,_=>Task.FromResult(false),_=>Task.CompletedTask);
            window.BeginStepAt(new Point(35,32),1);
            Check(second.StepPlacements().Single().Step.Number==1&&ui.NextStepNumber()==9,"Each tab has an independent point counter");
            window.UpdateLayout();
            Visuals<Button>(window).First(button=>button.Content is TextBlock text&&text.Text.StartsWith("Lethen ",StringComparison.Ordinal))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.HandleEditorShortcut(Key.C,ModifierKeys.Control);
            var png=await saved.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var stream=new MemoryStream(png);
            var imported=BitmapDecoder.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
            var expected=Pixels(await ui.RenderAsync(0,null,CancellationToken.None));
            Check(Pixels(imported).SequenceEqual(expected),
                "Screenshot copy includes the rendered points at the original resolution");
        }
        finally{window.Close();}
        Console.WriteLine($"SCREENSHOT_STEPS_RESULT {count} checks passed; synthetic images and clipboard callbacks");
    }
}
