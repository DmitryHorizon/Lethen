using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using Lethen.App;
using Lethen.App.Views;
using Lethen.Windows;

internal static partial class Program
{
    private static async Task CheckScreenshotBounds(ScreenshotWindow window,App app,Action<bool,string> check)
    {
        foreach(var item in new[]{
            (new Rect(0,0,1920,1080),new Rect(0,40,1920,1000),new Rect(0,40,1920,1000)),
            (new Rect(-1920,-200,1920,1080),new Rect(-1920,-152,1920,984),new Rect(0,48,1920,984)),
            (new Rect(1920,0,2560,1440),new Rect(1980,64,2500,1316),new Rect(60,64,2500,1316))})
            check(WindowMaximization.CalculateBounds(item.Item1,item.Item2)==item.Item3,"Maximized bounds use current monitor work area, including top/left reserved bars and negative monitor origins");

        // Query the installed HWND hook without maximizing on or capturing the user's desktop.
        nint hwnd=new WindowInteropHelper(window).Handle;var info=new BoundsMonitor{Size=Marshal.SizeOf<BoundsMonitor>()};
        if(!BoundsGetMonitorInfo(BoundsMonitorFromWindow(hwnd,2),ref info))throw new Exception("Test monitor query failed");
        nint buffer=Marshal.AllocHGlobal(Marshal.SizeOf<BoundsLimits>());
        try
        {
            Marshal.StructureToPtr(new BoundsLimits(),buffer,false);BoundsSendMessage(hwnd,0x0024,0,buffer);
            var actual=Marshal.PtrToStructure<BoundsLimits>(buffer);
            check(actual.Position.X==info.Work.Left-info.Monitor.Left&&actual.Position.Y==info.Work.Top-info.Monitor.Top&&actual.Size.X==info.Work.Right-info.Work.Left&&actual.Size.Y==info.Work.Bottom-info.Work.Top,"Native WM_GETMINMAXINFO hook returns monitor work area, not full-screen bounds");
            double scale=VisualTreeHelper.GetDpi(window).DpiScaleX;
            check(actual.Minimum.X==Math.Min(actual.Size.X,Math.Ceiling(window.MinWidth*scale))&&actual.Minimum.Y==Math.Min(actual.Size.Y,Math.Ceiling(window.MinHeight*scale)),"Native maximize hook preserves DPI-scaled editor minimum size");
        }
        finally{Marshal.FreeHGlobal(buffer);}

        foreach(var size in new[]{new Size(780,560),new Size(800,560),new Size(1920,1000),new Size(1280,660)})
        {
            window.Width=size.Width;window.Height=size.Height;window.UpdateLayout();await Task.Delay(25);window.UpdateLayout();
            var root=(FrameworkElement)window.Content;
            Button Find(string key)=>Visuals<Button>(window).Single(b=>AutomationProperties.GetName(b)==app.Text[key]);
            foreach(string key in new[]{"OcrTitle","ShotExternal","ShotSaveAs","CopyItem","VoiceInsert","CloseWindow","MaximizeWindow"})
            {
                var button=Find(key);var rect=button.TransformToAncestor(root).TransformBounds(new Rect(button.RenderSize));
                check(button.IsVisible&&rect.Width>0&&rect.Height>0&&rect.Left>=-.5&&rect.Top>=-.5&&rect.Right<=root.ActualWidth+.5&&rect.Bottom<=root.ActualHeight+.5,"Editor action remains inside client area: "+key+" / "+size);
            }
            var paste=Find("VoiceInsert");double right=paste.TranslatePoint(new Point(paste.ActualWidth,0),root).X;
            double left=Find("OcrTitle").TranslatePoint(new Point(),root).X;
            check(Math.Abs(root.ActualWidth-right-left)<1,"Footer left and right actions have equal outer insets: "+size);
            var view=window.Viewport;
            check(view.Clip is RectangleGeometry clip&&clip.RadiusX==11&&clip.RadiusY==11&&!clip.FillContains(new Point(.1,.1))&&clip.FillContains(new Point(view.ActualWidth/2,view.ActualHeight/2))&&Math.Abs(clip.Rect.Width-view.ActualWidth)<.1&&Math.Abs(clip.Rect.Height-view.ActualHeight)<.1,"Drawing surface keeps rounded clipping after resize: "+size);
            Rect? stableViewport=null;
            foreach(var tool in Enum.GetValues<Lethen.App.Services.ScreenshotTool>())
            {
                window.ChooseTool(tool);window.UpdateLayout();
                if(tool==Lethen.App.Services.ScreenshotTool.None)
                {
                    var idleBounds=view.TransformToAncestor(root).TransformBounds(new Rect(view.RenderSize));
                    check(stableViewport.HasValue&&idleBounds.Height>stableViewport.Value.Height&&view.Cursor==System.Windows.Input.Cursors.Arrow,
                        "Neutral mode uses the options space for the image and restores the pointer: "+size);
                    continue;
                }
                var title=(TextBlock)typeof(ScreenshotWindow).GetField("_mode",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window)!;var options=(Panel)title.Parent;var panel=(Border)options.Parent;
                var bounds=view.TransformToAncestor(root).TransformBounds(new Rect(view.RenderSize));stableViewport??=bounds;
                check(panel.ActualHeight==64&&bounds==stableViewport.Value,"Parameter panel and image viewport stay fixed when switching tools: "+tool+" / "+size);
                var texts=Visuals<TextBlock>(options).ToArray();double center=title.TranslatePoint(new Point(0,title.ActualHeight/2),options).Y;
                if(tool==Lethen.App.Services.ScreenshotTool.Focus)
                {
                    var rows=texts.Where(t=>t!=title).Select(t=>t.TranslatePoint(new Point(0,t.ActualHeight/2),options).Y).ToArray();
                    check(rows.Length==8&&rows.Count(y=>Math.Abs(y-center-11.5)<1)==4&&rows.Count(y=>Math.Abs(y-center+11.5)<1)==4,
                        "Spotlight parameters fit two rows around the title: "+size);
                }
                else
                {
                    var displaced=texts.Where(t=>Math.Abs(t.TranslatePoint(new Point(0,t.ActualHeight/2),options).Y-center)>1.01)
                        .Select(t=>$"{t.Text} at {t.TranslatePoint(new Point(0,t.ActualHeight/2),options).Y:F2}, expected {center:F2}").ToArray();
                    check(displaced.Length==0,"Mode, parameters, values and explanation share a vertical center: "+
                        tool+" / "+size+(displaced.Length==0?"":" / "+string.Join("; ",displaced)));
                }
            }
        }
        window.Width=800;window.Height=560;window.UpdateLayout();
    }
    [StructLayout(LayoutKind.Sequential)]private struct BoundsPoint{public int X,Y;}
    [StructLayout(LayoutKind.Sequential)]private struct BoundsRect{public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]private struct BoundsMonitor{public int Size;public BoundsRect Monitor,Work;public uint Flags;}
    [StructLayout(LayoutKind.Sequential)]private struct BoundsLimits{public BoundsPoint Reserved,Size,Position,Minimum,Maximum;}
    [DllImport("user32.dll",EntryPoint="MonitorFromWindow")]private static extern nint BoundsMonitorFromWindow(nint hwnd,uint flags);
    [DllImport("user32.dll",EntryPoint="GetMonitorInfoW")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool BoundsGetMonitorInfo(nint monitor,ref BoundsMonitor info);
    [DllImport("user32.dll",EntryPoint="SendMessageW")]private static extern nint BoundsSendMessage(nint hwnd,int message,nint wParam,nint lParam);
}
