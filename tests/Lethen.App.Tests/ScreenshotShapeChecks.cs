using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;

internal static partial class Program
{
    private static async Task CheckScreenshotShapes(App app)
    {
        int count=0;
        void Check(bool condition,string label)
        {
            if(!condition)throw new Exception(label);
            count++;Console.WriteLine("PASS "+label);
        }

        var doc=new ScreenshotDocument(ScreenshotFixture(240,160));
        var original=Pixels(doc.Source);
        var window=new ScreenshotWindow(doc,app.Text,_=>Task.FromResult(false),_=>false,_=>Task.FromResult(false),
            _=>Task.CompletedTask,_=>Task.FromResult(false),()=>"Test editor",()=>true)
            {Left=20000,Top=20000,Width=780,Height=500,ShowActivated=false,ShowInTaskbar=false};
        window.Show();window.UpdateLayout();
        try
        {
            var canvas=window.Viewport;
            void Draw(Point a,Point b){canvas.BeginStroke(a);canvas.CompleteStroke(b,false);}
            foreach(var tool in new[]{ScreenshotTool.Line,ScreenshotTool.Frame})
            {
                window.ChooseTool(tool);
                window.UpdateLayout();
                Draw(new(30,40),new(200,110));
                var picker=Visuals<ComboBox>(window).Single(b=>AutomationProperties.GetName(b)==app.Text["ShotStrokeStyle"]);
                Check(picker.Items.Cast<Lethen.App.ViewModels.Choice>().All(choice=>!string.IsNullOrWhiteSpace(choice.Label))&&
                    Visuals<TextBlock>(picker).Any(block=>block.Text.Contains(app.Text["ShotStrokeSolid"])),
                    "The stroke picker renders a visible sample and label for "+tool);
                picker.SelectedIndex=(int)ScreenshotStroke.Dotted;
                var draft=canvas.SegmentPreview??canvas.RectanglePreview;
                Check(draft?.Stroke==ScreenshotStroke.Dotted,"The editable "+tool+" preview updates when the stroke picker changes");
                var images=new List<int>();
                foreach(var style in Enum.GetValues<ScreenshotStroke>())
                {
                    var rendered=new ScreenshotDocument(doc.Source);
                    rendered.Add(draft! with{Start=new(30,60),End=tool==ScreenshotTool.Line?new(200,60):new(200,110),Stroke=style,Color=Colors.Magenta,Thickness=4});
                    var pixels=Pixels(await rendered.RenderAsync(0,null,CancellationToken.None));
                    images.Add(Enumerable.Range(36,155).Count(x=>pixels.AsSpan((60*240+x)*4,4).SequenceEqual(new byte[]{255,0,255,255})));
                }
                Check(images[0]>images[1]&&images[1]>images[2]&&images[2]>0,"Export renders distinct solid, dashed and dotted "+tool+" strokes");
                if(tool==ScreenshotTool.Frame)
                {
                    var corners=new ScreenshotDocument(doc.Source);
                    corners.Add(draft! with{Start=new(40,40),End=new(203,117),Stroke=ScreenshotStroke.Dashed,Color=Colors.Magenta,Thickness=4});
                    var pixels=Pixels(await corners.RenderAsync(0,null,CancellationToken.None));
                    byte Ink(int x,int y)=>pixels[(y*240+x)*4+1];
                    Check(new[]{Ink(45,40),Ink(198,40),Ink(45,116),Ink(198,116),Ink(40,45),Ink(202,45),Ink(40,112),Ink(202,112)}.All(value=>value==0),
                        "Each dashed corner has both legs even when the side lengths are different");
                }
                picker.SelectedIndex=(int)ScreenshotStroke.Solid;
                canvas.CancelDraft();
            }
            void DragRectangle(Point a,Point b)
            {
                canvas.BeginRectangleDrag(canvas.ImageToView(a));
                canvas.EndRectangleDrag(canvas.ImageToView(b));
            }
            void DragSegment(Point a,Point b)
            {
                canvas.BeginSegmentDrag(canvas.ImageToView(a));
                canvas.EndSegmentDrag(canvas.ImageToView(b));
            }
            static bool Near(Point a,Point b)=>(a-b).Length<.001;
            var marks=Visuals<Button>(window).Single(b=>AutomationProperties.GetName(b)==app.Text["ShotMarks"]);
            void SelectMark(string key)
            {
                marks.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                marks.ContextMenu.Items.OfType<MenuItem>().Single(i=>AutomationProperties.GetName(i)==app.Text[key])
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                marks.ContextMenu.IsOpen=false;
                window.UpdateLayout();
            }

            SelectMark("ShotFrame");
            Draw(new(30,35),new(150,100));
            Check(canvas.RectanglePreview is {Tool:ScreenshotTool.Frame}&&!doc.CanUndo,
                "A frame is editable after drawing from Marks");
            DragRectangle(new(150,100),new(180,125));
            DragRectangle(new(30,80),new(20,80));
            var thickness=Visuals<Slider>(window).Single(s=>AutomationProperties.GetName(s)==app.Text["ShotThickness"]);
            thickness.Value=5;
            var frame=canvas.RectanglePreview!;
            Check(frame.Area==new Rect(20,35,160,90)&&frame.Thickness==5,"Frame corner, edge and thickness all remain editable");
            canvas.BeginRectangleDrag(canvas.ImageToView(new(210,130)));
            var framed=Pixels(await doc.RenderAsync(0,null,CancellationToken.None));
            Check(!canvas.HasShapeDraft&&doc.Edits.Count==1&&doc.Edits[0]==frame&&
                !framed.SequenceEqual(original),"Applying the frame renders one edit with the final dimensions");
            int center=(80*240+100)*4;
            Check(framed.AsSpan(center,4).SequenceEqual(original.AsSpan(center,4)),"The frame has an unfilled center");

            SelectMark("ShotLine");
            Draw(new(50,55),new(190,75));
            Check(canvas.SegmentPreview is {Tool:ScreenshotTool.Line,ArrowCurve:null}&&doc.Edits.Count==1,
                "Line is editable after drawing and has no curve controls");
            DragSegment(new(190,75),new(210,95));
            DragSegment(new(120,72.5),new(130,82.5));
            var line=canvas.SegmentPreview!;
            Check(Near(line.Start,new(60,65))&&Near(line.End,new(220,105))&&line.ArrowCurve is null,
                "Dragging an endpoint changes length and direction, and dragging the shaft moves both ends");
            window.HandleEditorShortcut(Key.Z,ModifierKeys.Control);
            Check(!canvas.HasShapeDraft&&doc.Edits.Count==1,"Undo cancels a pending line without affecting the applied frame");
            Draw(new(50,55),new(190,75));
            DragSegment(new(50,55),new(35,45));
            canvas.BeginSegmentDrag(canvas.ImageToView(new(220,140)));
            var painted=Pixels(await doc.RenderAsync(0,null,CancellationToken.None));
            Check(doc.Edits.Count==2&&doc.Edits[^1].Tool==ScreenshotTool.Line&&!painted.SequenceEqual(framed),
                "Clicking outside applies the adjusted straight line");
            window.HandleEditorShortcut(Key.Z,ModifierKeys.Control);
            Check(Pixels(await doc.RenderAsync(0,null,CancellationToken.None)).SequenceEqual(framed),
                "One undo removes the entire applied line");
        }
        finally{window.Close();}
        Console.WriteLine($"SCREENSHOT_SHAPES_RESULT {count} checks passed; synthetic images only");
    }
}
