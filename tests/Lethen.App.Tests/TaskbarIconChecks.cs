using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;

internal static partial class Program
{
    private static async Task CheckTaskbarIcons(App app)
    {
        var library=app.Windows.OfType<LibraryWindow>().Single();
        library.Left=20000;library.Top=20000;
        int visibilityChanges=0;
        var source=HwndSource.FromHwnd(new WindowInteropHelper(library).Handle);
        nint WatchStyle(nint hwnd,int message,nint wParam,nint lParam,ref bool handled)
        {
            if(message==0x7d&&wParam==-16)
            {
                int before=Marshal.ReadInt32(lParam),after=Marshal.ReadInt32(lParam,4);
                if(((before^after)&0x10000000)!=0)visibilityChanges++;
            }
            return 0;
        }
        source.AddHook(WatchStyle);
        byte[]? previous=null;
        foreach(string accent in new[]{"#E5484D","#30A46C","#6E56CF"})
        {
            ThemeService.Apply(app.Settings with{Theme="Dark",Accent=accent});
            await Task.Delay(100);
            if(visibilityChanges!=0)throw new Exception("Updating the icon toggled WS_VISIBLE; taskbar can miss the new icon");
            nint hwnd=new WindowInteropHelper(library).Handle;
            foreach(int size in new[]{0,1})
            {
                nint icon=TaskbarSendMessage(hwnd,0x7f,size,0);
                if(icon==0)throw new Exception("Missing native window icon: "+size);
                var bitmap=Imaging.CreateBitmapSourceFromHIcon(icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                var pixels=new byte[bitmap.PixelWidth*bitmap.PixelHeight*4];bitmap.CopyPixels(pixels,bitmap.PixelWidth*4,0);
                if(size==1)
                {
                    if(previous is not null&&previous.SequenceEqual(pixels))throw new Exception("Native large icon retained the old accent");
                    previous=pixels;
                }
                Console.WriteLine($"PASS native icon size={size}, accent={accent}, {bitmap.PixelWidth}x{bitmap.PixelHeight}");
            }
        }
        source.RemoveHook(WatchStyle);
        library.UpdateLayout();
        if(Visuals<TextBlock>(library).Any(text=>text.Text=="Lethen · preview"))throw new Exception("Preview footer remains visible");
        var footer=Visuals<StackPanel>(library).Single(panel=>Grid.GetRow(panel)==3&&panel.Children.OfType<Button>().Count()==3);
        var sidebar=(Border)((Grid)footer.Parent).Parent;
        var bounds=footer.TransformToAncestor(sidebar).TransformBounds(new Rect(footer.RenderSize));
        if(Math.Abs(sidebar.ActualHeight-bounds.Bottom-sidebar.Padding.Bottom)>.5)throw new Exception("Sidebar footer lost its normal bottom padding");
        Console.WriteLine("PASS sidebar footer has three actions, no preview label and the original bottom padding");
        var fresh=new LibraryWindow{Left=20000,Top=20000,ShowActivated=false};
        ThemeService.ApplyWindow(fresh); // Track before the native window exists, too.
        fresh.Show();
        ThemeService.Apply(app.Settings with{Theme="Light",Accent="#E5484D"});
        await Task.Delay(50);
        if(TaskbarSendMessage(new WindowInteropHelper(fresh).Handle,0x7f,1,0)==0)throw new Exception("New window has no native icon");
        fresh.Close();
        Console.WriteLine("PASS icon tracking also supports a newly created window and light theme");
    }
    [DllImport("user32.dll",EntryPoint="SendMessageW")]
    private static extern nint TaskbarSendMessage(nint hwnd,uint message,nint wParam,nint lParam);
}
