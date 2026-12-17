using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;

internal static partial class Program
{
    private static async Task CheckScreenshotPolish(App app)
    {
        int count=0;void Check(bool ok,string name){if(!ok)throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
        var source=ScreenshotFixture(240,160);var baseline=Pixels(await new ScreenshotDocument(source).RenderAsync(0,null,CancellationToken.None));
        var region=new Rect(70,40,100,70);
        foreach(double brightness in new[]{-1d,0d,1d})
        {
            var doc=new ScreenshotDocument(source);doc.Add(new(ScreenshotTool.Focus,region.TopLeft,region.BottomRight,Colors.Red,Brightness:brightness));var raster=Pixels(await doc.RenderAsync(0,null,CancellationToken.None));bool correct=true;
            for(int y=0;y<160;y++)for(int x=0;x<240;x++){int p=(y*240+x)*4;if(region.Contains(new Point(x+.5,y+.5))||brightness==0)correct&=raster.AsSpan(p,4).SequenceEqual(baseline.AsSpan(p,4));else correct&=raster[p]==(brightness<0?0:255)&&raster[p+1]==raster[p]&&raster[p+2]==raster[p]&&raster[p+3]==255;}
            Check(correct,$"Surround brightness {brightness:+0;-0;0}: exact black/neutral/white outside, selected area unchanged");
        }
        var arrow=new ScreenshotDocument(source);arrow.Add(new(ScreenshotTool.Arrow,new(20,80),new(160,80),Colors.Red,12));var arrowPixels=Pixels(await arrow.RenderAsync(0,null,CancellationToken.None));
        bool clean=true;for(int y=72;y<89;y++)for(int x=162;x<168;x++){int p=(y*240+x)*4;clean&=arrowPixels.AsSpan(p,4).SequenceEqual(baseline.AsSpan(p,4));}Check(clean,"Arrow shaft does not leave a rounded cap beyond the arrow tip");
        using(var stream=Application.GetResourceStream(new Uri("/Lethen;component/Assets/Cursors/grabbing.cur",UriKind.Relative))!.Stream){var header=new byte[6];stream.ReadExactly(header);Check(stream.Length==326&&header[2]==2,"Ready-made grabbing cursor is embedded as a valid CUR resource");}
        foreach(var configuration in new[]{("Dark","ru","Solid"),("Light","en","Solid"),("Dark","ru","Acrylic")})
        {
            app.Text.Apply(configuration.Item2);
            ThemeService.Apply(app.Settings with{Theme=configuration.Item1,WindowMaterial=configuration.Item3});
            var document=new ScreenshotDocument(source);var window=new ScreenshotWindow(document,app.Text,_=>Task.FromResult(false),_=>false,_=>Task.FromResult(false),_=>Task.CompletedTask,_=>Task.FromResult(false),()=>"Synthetic editor"){Left=20000,Top=20000,ShowActivated=false,ShowInTaskbar=false,Width=800,Height=560};window.Show();ThemeService.ApplyWindow(window);window.UpdateLayout();await Task.Delay(30);
            string theme=configuration.Item1+"/"+configuration.Item3+"/"+configuration.Item2;
            try
            {
                Check(WindowChrome.GetWindowChrome(window).CaptionHeight==34,"Caption uses the existing 34-DIP title-bar grid: "+theme);
                var captions=Visuals<Button>(window).Where(WindowChrome.GetIsHitTestVisibleInChrome).ToArray();
                Check(captions.Length==3&&captions.All(b=>b.Width==44&&b.Height==34)&&captions.Count(b=>ReferenceEquals(b.Style,window.FindResource("CloseCaptionButton")))==1&&captions.Count(b=>ReferenceEquals(b.Style,window.FindResource("CaptionButton")))==2,"Caption buttons reuse existing Library styles and dimensions: "+theme);
                foreach(var button in Visuals<Button>(window).Where(b=>b.Content is Grid))
                {
                    var label=Visuals<TextBlock>(button).Single();double labelY=label.TranslatePoint(new Point(0,label.ActualHeight/2),button).Y;
                    Check(Math.Abs(labelY-button.ActualHeight/2)<=1,"Action text is vertically centered: "+label.Text+" / "+theme);
                }
                foreach(var tool in new[]{ScreenshotTool.Black,ScreenshotTool.Pixelate,ScreenshotTool.Blur,ScreenshotTool.Arrow,ScreenshotTool.Frame,ScreenshotTool.Line,ScreenshotTool.Marker,ScreenshotTool.Focus,ScreenshotTool.Ocr})
                {
                    window.ChooseTool(tool);window.UpdateLayout();
                    string? key=tool is ScreenshotTool.Black or ScreenshotTool.Pixelate or ScreenshotTool.Blur?"ShotMask":tool==ScreenshotTool.Focus?"ShotFocus":tool==ScreenshotTool.Ocr?null:"ShotMarks";
                    var selected=Visuals<Button>(window).Where(b=>b.Tag is true&&ReferenceEquals(b.Style,window.FindResource("ScreenshotToolButton"))).ToArray();
                    Check(selected.Length==(key is null?0:1),"Only the selected tool group is highlighted: "+tool+" / "+theme);
                    if(key is not null)
                    {
                        var button=selected.Single();var label=Visuals<TextBlock>(button).Single();var surface=(Border)button.Template.FindName("ButtonSurface",button);
                        Check(label.Text==app.Text[key]&&label.Foreground.ToString()==window.FindResource("ShotSelectedInk").ToString()&&surface.Background.ToString()==window.FindResource("ShotSelectedFill").ToString()&&surface.BorderBrush.ToString()==window.FindResource("ShotSelectedBorder").ToString()&&surface.BorderThickness==new Thickness(1)&&button.Height==40,"Selected tool uses readable neutral fill, ink and border, without an accent stripe: "+tool+" / "+theme);
                    }
                }
                foreach(string key in new[]{"ShotUndo","ShotRedo"})
                {
                    var button=Visuals<Button>(window).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)==app.Text[key]);var icon=Visuals<System.Windows.Shapes.Path>(button).Single();var bounds=icon.RenderedGeometry.Bounds;
                    Check(!bounds.IsEmpty&&bounds.Left>=-.01&&bounds.Top>=-.01&&bounds.Right<=icon.ActualWidth+.01&&bounds.Bottom<=icon.ActualHeight+.01,"Lucide icon fits the 16px button slot without clipping: "+key+" / "+theme);
                }
                window.ChooseTool(ScreenshotTool.Arrow);window.UpdateLayout();
                var fit=Visuals<Button>(window).Single(b=>Visuals<TextBlock>(b).Any(t=>t.Text==app.Text["ShotFit"]));
                Check(fit.ToolTip?.ToString()==app.Text["ShotFitTip"]&&ToolTipService.GetInitialShowDelay(fit)==600&&ToolTipService.GetBetweenShowDelay(fit)==0,"Fit-to-window description is a delayed hover tooltip: "+theme);
                var actual=Visuals<Button>(window).Single(b=>Visuals<TextBlock>(b).Any(t=>t.Text==app.Text["ShotActual"]));Check(actual.ToolTip?.ToString()==app.Text["ShotActualTip"],"Original-size description stays in its tooltip: "+theme);
                var viewport=window.Viewport;viewport.BeginPan(new Point(10,10));Check(ReferenceEquals(viewport.Cursor,ScreenshotCursors.ClosedHand)&&!ReferenceEquals(viewport.Cursor,Cursors.Hand),"Middle-button panning uses a closed hand, not a link pointer: "+theme);viewport.EndPan();Check(ReferenceEquals(viewport.Cursor,Cursors.Cross),"Releasing pan restores the tool cursor: "+theme);
                var palette=window.CreateColorPicker();var content=(FrameworkElement)palette.Content;content.Measure(new Size(348,double.PositiveInfinity));content.Arrange(new Rect(0,0,348,content.DesiredSize.Height));content.UpdateLayout();
                try
                {
                    var swatches=Visuals<Button>(content).Where(b=>ReferenceEquals(b.Style,palette.FindResource("AccentSwatch"))).ToArray();
                    Check(swatches.Length==7&&swatches.All(b=>b.Padding==new Thickness(0)&&b.Background is SolidColorBrush&&b.Content is null&&b.ActualWidth==32&&b.ActualHeight==32),"Palette uses full solid-color swatches with no inset content clipping: "+theme);
                }
                finally{palette.Close();}
                var menu=window.BuildToolMenu(fit,[(ScreenshotTool.Black,"ShotBlack","ShotIconBlack"),(ScreenshotTool.Pixelate,"ShotPixel","ShotIconPixels"),(ScreenshotTool.Blur,"ShotBlur","ShotIconBlur")]);
                Check(ReferenceEquals(menu.Style,window.FindResource("TrayContextMenuStyle"))&&menu.Items.Cast<MenuItem>().All(m=>ReferenceEquals(m.Style,window.FindResource("TrayMenuItemStyle"))),"Tool menu reuses the program's established menu chrome: "+theme);
                double? firstLabelX=null;
                foreach(var item in menu.Items.Cast<MenuItem>())
                {
                    var header=(Grid)item.Header;header.Measure(new Size(220,24));header.Arrange(new Rect(0,0,220,24));header.UpdateLayout();var label=Visuals<TextBlock>(header).Single();double left=label.TranslatePoint(new Point(),header).X;firstLabelX??=left;
                    Check(Math.Abs(left-firstLabelX.Value)<.1&&Math.Abs(label.TranslatePoint(new Point(0,label.ActualHeight/2),header).Y-12)<1,"Tool-menu label shares icon spacing and vertical center: "+label.Text+" / "+theme);
                }
                string[] masks=["ShotIconBlack","ShotIconPixels","ShotIconBlur"];
                Check(menu.Items.Cast<MenuItem>().Select((item,index)=>((Grid)item.Header).Children[0] is
                    System.Windows.Shapes.Path path && Equals(path.Data,window.FindResource(masks[index])) && !path.Data.Bounds.IsEmpty).All(x=>x),
                    "Mask menu shows paint-roller, opacity and droplets from Lucide: "+theme);
                CheckScreenshotControlAppearance(window,app,Check);
                await CheckScreenshotBounds(window,app,Check);
                if(configuration.Item3=="Solid")
                {
                    await Task.Delay(150);
                    var drawing=(DrawingGroup)((DrawingBrush)window.Background).Drawing;
                    var image=(BitmapSource)drawing.Children.OfType<ImageDrawing>().Single().ImageSource;
                    var top=new byte[4];var bottom=new byte[4];image.CopyPixels(new Int32Rect(0,0,1,1),top,4,0);image.CopyPixels(new Int32Rect(0,image.PixelHeight-1,1,1),bottom,4,0);
                    Check(Enumerable.Range(0,3).Any(i=>Math.Abs(top[i]-bottom[i])>2),"Editor uses the same diagonal accent backdrop as voice input: "+theme);
                }
                window.ChooseTool(ScreenshotTool.Focus);window.UpdateLayout();var sliders=Visuals<Slider>(window).ToArray();
                Check(sliders.Length==4&&sliders.All(s=>s.TickFrequency==1&&s.IsSnapToTickEnabled&&s.SmallChange==1&&s.LargeChange==1)&&sliders[0].Minimum==0&&sliders[0].Maximum==10&&sliders[1].Maximum==10&&sliders[2].Minimum==-10&&sliders[2].Maximum==10&&sliders[3].Minimum==2&&sliders[3].Maximum==10,"Spotlight uses integer effect and edge levels: "+theme);
                Check(sliders[0].Value==0&&sliders[1].Value==10&&sliders[2].Value==0&&sliders[3].Value==4,"Spotlight opens with neutral effects and default edge softness: "+theme);
                var lefts=sliders.Select(s=>s.TranslatePoint(new Point(),window).X).ToArray();Check(Math.Abs(lefts[0]-lefts[1])<.1&&Math.Abs(lefts[2]-lefts[3])<.1&&sliders.All(s=>s.ActualWidth>60),"Spotlight slider tracks align within each column: "+theme);
                var rows=sliders.Select(s=>(Grid)s.Parent).ToArray();var rights=rows.Select(row=>{var value=(TextBlock)row.Children[1];return value.TranslatePoint(new Point(value.ActualWidth,0),window).X;}).ToArray();Check(Math.Abs(rights[0]-rights[1])<.1&&Math.Abs(rights[2]-rights[3])<.1&&rows.All(row=>((TextBlock)row.Children[1]).TextAlignment==TextAlignment.Right),"Spotlight values align within each column: "+theme);
                sliders[2].Value=3;Check(((TextBlock)rows[2].Children[1]).Text=="+3","Positive surround-brightness levels show an explicit plus sign: "+theme);
                var beforeAccent=(SolidColorBrush)window.FindResource("Accent");
                ThemeService.Apply(app.Settings with{Theme=configuration.Item1,WindowMaterial=configuration.Item3,Accent="#1989C8"});
                window.UpdateLayout();
                var afterAccent=(SolidColorBrush)window.FindResource("Accent");
                Check((SystemParameters.HighContrast||beforeAccent.Color!=afterAccent.Color)&&sliders.All(s=>UsesEditorSlider(s,window)),
                    "Existing sliders follow a live accent change: "+theme);
                document.Add(new(ScreenshotTool.Line,new(1,1),new(10,10),Colors.Red));Check(window.HandleEditorShortcut(Key.Z,ModifierKeys.Control)&&document.CanRedo,"Ctrl+Z undoes the last edit: "+theme);
                Check(window.HandleEditorShortcut(Key.Z,ModifierKeys.Control|ModifierKeys.Shift)&&document.CanUndo&&!document.CanRedo,"Ctrl+Shift+Z redoes the last edit: "+theme);
            }
            finally{while(document.CanUndo)document.Undo();window.Close();}
        }
        Console.WriteLine($"SCREENSHOT_POLISH_RESULT {count} checks passed; synthetic images only, no Clipboard or user capture");
    }

    private static bool UsesEditorSlider(Slider slider,ScreenshotWindow window)
    {
        var track=(Track?)slider.Template.FindName("PART_Track",slider);
        var ellipse=track is null?null:Visuals<System.Windows.Shapes.Ellipse>(track.Thumb).SingleOrDefault();
        return ReferenceEquals(slider.Style,window.FindResource("ScreenshotSlider"))&&
            ReferenceEquals(track?.DecreaseRepeatButton.Background,window.FindResource("Accent"))&&
            ReferenceEquals(ellipse?.Fill,window.FindResource("Accent"))&&ellipse?.ActualHeight==14;
    }

    private static void CheckScreenshotControlAppearance(ScreenshotWindow window,App app,Action<bool,string> check)
    {
        ButtonBase ButtonByKey(string key)=>Visuals<ButtonBase>(window).Single(b=>AutomationProperties.GetName(b)==app.Text[key]);
        void CheckGaps(params string[] keys)
        {
            window.UpdateLayout();
            var buttons=keys.Select(ButtonByKey).ToArray();
            var bounds=buttons.Select(b=>b.TransformToAncestor(window).TransformBounds(new Rect(b.RenderSize))).ToArray();
            check(bounds.Zip(bounds.Skip(1)).All(pair=>Math.Abs(pair.Second.Left-pair.First.Right-8)<1),
                "Editor buttons keep an even 8-DIP gap: "+string.Join(", ",keys));
        }
        void CheckSliders(int count)
        {
            window.UpdateLayout();
            var sliders=Visuals<Slider>(window).ToArray();
            check(sliders.Length==count&&sliders.All(slider=>UsesEditorSlider(slider,window)),
                "All sliders share the accent track and fully visible thumb: "+window.SelectedTool);
        }

        foreach(var tool in new[]{ScreenshotTool.Arrow,ScreenshotTool.Frame,ScreenshotTool.Line,ScreenshotTool.Marker,
            ScreenshotTool.Pencil,ScreenshotTool.Pixelate,ScreenshotTool.Blur,ScreenshotTool.Focus})
        {
            window.ChooseTool(tool);
            CheckSliders(tool==ScreenshotTool.Focus?4:tool==ScreenshotTool.Blur?2:1);
        }
        CheckGaps("ShotSaveAs","CopyItem","VoiceInsert");
        window.ChooseTool(ScreenshotTool.Text);
        window.BeginTextAt(new Point(35,30),1);
        CheckSliders(1);
        CheckGaps("ShotTextBold","ShotTextItalic","ShotColor","ShotDone","Cancel");
        window.HandleEditorShortcut(Key.Z,ModifierKeys.Control);

        window.ChooseTool(ScreenshotTool.Step);
        var point=new Point(60,60);
        window.BeginStepAt(point,1);
        window.BeginStepAt(point,2);
        CheckSliders(1);
        CheckGaps("ShotColor","ShotDone","Cancel");
        window.HandleEditorShortcut(Key.Z,ModifierKeys.Control);
        window.HandleEditorShortcut(Key.Z,ModifierKeys.Control);

        ButtonByKey("ShotCanvasBounds").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        CheckGaps("ShotDone","Cancel");
        window.HandleEditorShortcut(Key.Z,ModifierKeys.Control);
    }
}


