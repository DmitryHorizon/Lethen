using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;

internal static partial class Program
{
    private static async Task CheckScreenshotText(App app)
    {
        int checks=0;
        void Check(bool condition,string label)
        {
            if(!condition)throw new Exception(label);
            checks++;Console.WriteLine("PASS "+label);
        }
        var source=ScreenshotFixture(240,160);
        var document=new ScreenshotDocument(source);
        async Task<byte[]> Render()=>Pixels(await document.RenderAsync(0,null,CancellationToken.None));
        var baseline=await Render();
        var text=new ScreenshotText("Текст",new Point(20,20),24,Colors.Red);
        Check(document.AddText(text)&&!(await Render()).SequenceEqual(baseline),"Segoe UI text is rasterized into the screenshot");
        Check(document.Add(new(ScreenshotTool.Black,new Point(0,0),new Point(180,70),Colors.Black)),"A covering mask stays later in the document history");
        var masked=await Render();
        Check(document.AddText(text with{Value="Другой текст",Color=Colors.Lime},0)&&(await Render()).SequenceEqual(masked),
            "Editing an existing caption keeps it under later masks");
        Check(document.AddText(text with{Position=new Point(80,85)},0)&&!(await Render()).SequenceEqual(masked),"Moving text changes its position without leaving a duplicate");
        var moved=await Render();
        document.Undo();Check((await Render()).SequenceEqual(masked),"Undo restores the preceding text and position");
        document.Redo();Check((await Render()).SequenceEqual(moved),"Redo restores the edited raster exactly");
        Check(document.ResizeCanvas(new Rect(-8,-5,248,165))&&document.TextPlacements().Single().OnCanvas.Position==new Point(88,90),
            "Text selection follows the annotation after canvas expansion");
        Check(document.AddText(text with{Value=""},0)&&document.TextPlacements().Count==0,"Clearing an existing caption removes it as an undoable edit");
        document.Undo();Check(document.TextPlacements().Count==1,"Undo restores a cleared caption");
        var formattedText=new ScreenshotDocument(source);
        formattedText.AddText(text);
        var regular=Pixels(await formattedText.RenderAsync(0,null,CancellationToken.None));
        formattedText.AddText(text with{Bold=true},0);
        var bold=Pixels(await formattedText.RenderAsync(0,null,CancellationToken.None));
        formattedText.AddText(text with{Bold=true,Italic=true},0);
        var boldItalic=Pixels(await formattedText.RenderAsync(0,null,CancellationToken.None));
        Check(!regular.SequenceEqual(bold)&&!bold.SequenceEqual(boldItalic),"Bold and italic each change the flattened image");
        formattedText.Undo();
        Check(Pixels(await formattedText.RenderAsync(0,null,CancellationToken.None)).SequenceEqual(bold),"Undo reverts italic without reverting bold");

        var ui=new ScreenshotDocument(source);
        var copied=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var window=new ScreenshotWindow(ui,app.Text,bytes=>{copied.TrySetResult(bytes.ToArray());return Task.FromResult(true);},
            _=>true,_=>Task.FromResult(false),_=>Task.CompletedTask,_=>Task.FromResult(false),()=>"Test editor",()=>true)
            {Left=20000,Top=20000,Width=780,Height=500,ShowActivated=false,ShowInTaskbar=false};
        window.Show();window.UpdateLayout();
        void Click(string key)
        {
            window.UpdateLayout();
            Visuals<Button>(window).Single(button=>AutomationProperties.GetName(button)==app.Text[key]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        TextBox Input()=>Visuals<TextBox>(window).Single(box=>AutomationProperties.GetName(box)==app.Text["ShotText"]);
        ToggleButton FormatButton(string key)=>Visuals<ToggleButton>(window).Single(button=>AutomationProperties.GetName(button)==app.Text[key]);
        bool paletteLayoutChecked=false;
        void ChooseCustom(Func<Window,Color,Color?> picker)
        {
            var palette=window.CreateColorPicker(picker);
            palette.Left=20000;palette.Top=20000;palette.WindowStartupLocation=WindowStartupLocation.Manual;palette.ShowActivated=false;
            palette.Show();palette.UpdateLayout();
            try
            {
                if(!paletteLayoutChecked)
                {
                    var panel=(FrameworkElement)palette.Content;
                    var hexField=Visuals<TextBox>(palette).Single();
                    var swatches=Visuals<Button>(palette).Where(button=>AutomationProperties.GetName(button).StartsWith('#')).ToArray();
                    double Left(FrameworkElement element)=>element.TranslatePoint(new Point(),panel).X;
                    double Right(FrameworkElement element)=>Left(element)+element.ActualWidth;
                    Check(swatches.Length==7&&Math.Abs(Left(swatches[0])-Left(hexField))<1&&Math.Abs(Right(swatches[^1])-Right(hexField))<1,
                        "The first and last swatches align with the HEX field edges");
                    var gaps=swatches.Zip(swatches.Skip(1),(first,second)=>Left(second)-Right(first)).ToArray();
                    Check(gaps.Min()>0&&gaps.Max()-gaps.Min()<=1.1&&swatches.All(button=>
                        button.Template.FindName("SwatchSurface",button) is Border border&&border.BorderThickness==new Thickness(1)),
                        "Swatches have even spacing and a one-DIP border");
                    paletteLayoutChecked=true;
                }
                Visuals<Button>(palette).Single(button=>Equals(button.Content,app.Text["AccentCustom"])).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                palette.UpdateLayout();
            }
            finally{if(palette.IsVisible)palette.Close();}
        }
        try
        {
            Click("ShotText");window.BeginTextAt(new Point(25,30),1);window.UpdateLayout();
            Check(window.SelectedTool==ScreenshotTool.Text&&Input().Text==""&&window.Viewport.ActualHeight>100,
                "Clicking the image opens text controls at compact window size");
            Input().Text="Шаг 1\nОткройте файл";
            var size=Visuals<Slider>(window).Single(slider=>AutomationProperties.GetName(slider)==app.Text["ShotTextSize"]);
            size.Value=32;
            Check(FormatButton("ShotTextBold").Content is TextBlock boldGlyph&&boldGlyph.FontFamily.Source=="Georgia"&&
                FormatButton("ShotTextItalic").Content is TextBlock italicGlyph&&italicGlyph.FontFamily.Source=="Georgia"&&italicGlyph.FontStyle==FontStyles.Italic,
                "Both formatting icons use serif glyphs and the italic icon keeps its slant");
            FormatButton("ShotTextBold").IsChecked=true;
            FormatButton("ShotTextItalic").IsChecked=true;
            ChooseCustom((owner,initial)=>Colors.Gold);
            Click("ShotDone");
            Check(ui.Edits.Count==1&&ui.Edits[0].Text is {Value:"Шаг 1\nОткройте файл",Size:32,Bold:true,Italic:true} saved&&saved.Color==Colors.Gold,
                "A multiline caption keeps the custom color, size and both styles as one undo action");
            Check(window.BeginTextAt(new Point(27,33),1),"A click on existing text starts a drag instead of creating a duplicate");
            window.MoveText(new Vector(45,22));Click("ShotDone");
            Check(ui.TextPlacements().Single().OnCanvas.Position==new Point(70,52),"Moving a caption keeps only its new placement");
            window.BeginTextAt(new Point(72,54),2);window.UpdateLayout();
            Check(Input().Text=="Шаг 1\nОткройте файл","Double-click reopens the existing caption for editing");
            Check(FormatButton("ShotTextBold").IsChecked==true&&FormatButton("ShotTextItalic").IsChecked==true,
                "Reopening text restores both style buttons as checked");
            FormatButton("ShotTextItalic").IsChecked=false;
            Input().Text="Шаг 2";
            Check(window.HandleEditorShortcut(Key.C,ModifierKeys.Control),"Screenshot copy applies a pending caption before export");
            var png=await copied.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Check(png.Length>0&&ui.TextPlacements().Single().Text is {Value:"Шаг 2",Bold:true,Italic:false},"Copy includes the edited caption and selected style in the flattened PNG");
            foreach(var tool in new[]{ScreenshotTool.Arrow,ScreenshotTool.Frame,ScreenshotTool.Line,ScreenshotTool.Marker})
            {
                window.ChooseTool(tool);
                var prior=window.Viewport.Template.Color;
                ChooseCustom((owner,initial)=>
                {
                    Check(owner.Owner==window&&initial==prior,"The custom picker receives the current color and palette owner for "+tool);
                    return null;
                });
                Check(window.Viewport.Template.Color==prior,"Cancel preserves the tool color for "+tool);
                var expected=Color.FromRgb((byte)(20+(int)tool),130,177);
                ChooseCustom((owner,initial)=>expected);
                Check(window.Viewport.Template.Color==expected,"Confirmed custom color applies to "+tool);
            }
        }
        finally{window.Close();}
        Console.WriteLine($"SCREENSHOT_TEXT_RESULT {checks} checks passed; synthetic images and clipboard callbacks");
    }
}
