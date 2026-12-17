using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Lethen.App;
using Lethen.App.Views;
using Lethen.App.ViewModels;

internal static partial class Program
{
    private static async Task CheckDragScroll(App app)
    {
        app.ShowLibrary();var window=app.Windows.OfType<LibraryWindow>().Single();window.Height=530;
        for(int i=0;i<28;i++)app.History.Add(new((uint)(8000+i),null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("Synthetic scroll card "+i+"\nLine two\nLine three\0")}}));
        await Task.Delay(70);window.UpdateLayout();
        var list=(ListBox)window.FindName("HistoryList");var scroll=FindScroll(list)!;
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var moving=typeof(LibraryWindow).GetField("_movingEntry",flags)!;
        moving.SetValue(window,app.History.Entries[0].Id);
        var over=typeof(LibraryWindow).GetMethod("HistoryList_DragOver",flags)!;
        var leave=typeof(LibraryWindow).GetMethod("HistoryList_DragLeave",flags)!;
        var drop=typeof(LibraryWindow).GetMethod("HistoryList_Drop",flags)!;
        var constructor=typeof(DragEventArgs).GetConstructors(flags).Single(x=>x.GetParameters().Length==5);
        DragEventArgs Args(Point point,RoutedEvent routed)
        {
            var args=(DragEventArgs)constructor.Invoke([new DataObject("Lethen.Library.Reorder",app.History.Entries[0].Id.ToString()),DragDropKeyStates.LeftMouseButton,DragDropEffects.Move,list,point]);
            args.RoutedEvent=routed;args.Source=list;return args;
        }
        var viewport=Visuals<ScrollContentPresenter>(list).First();
        Point At(double y)=>viewport.TranslatePoint(new Point(20,y),list);
        try
        {
            scroll.ScrollToVerticalOffset(0);window.UpdateLayout();
            over.Invoke(window,[list,Args(At(viewport.ActualHeight-3),DragDrop.DragOverEvent)]);
            await Task.Delay(340);double first=scroll.VerticalOffset;await Task.Delay(250);
            if(first<20||scroll.VerticalOffset<=first+20)throw new Exception("Stationary bottom drag does not keep scrolling");
            Console.WriteLine($"PASS stationary drag scrolls continuously downward {first:F0}->{scroll.VerticalOffset:F0}");
            over.Invoke(window,[list,Args(At(viewport.ActualHeight/2),DragDrop.DragOverEvent)]);
            await Task.Delay(50);double middle=scroll.VerticalOffset;await Task.Delay(160);
            if(Math.Abs(scroll.VerticalOffset-middle)>1)throw new Exception("Center does not stop scrolling");
            over.Invoke(window,[list,Args(At(3),DragDrop.DragOverEvent)]);await Task.Delay(260);
            if(scroll.VerticalOffset>=middle-15)throw new Exception("Top drag does not scroll upward");
            Console.WriteLine("PASS top edge scrolls upward; center stops scrolling");
            leave.Invoke(window,[list,Args(new Point(-20,-20),DragDrop.DragLeaveEvent)]);await Task.Delay(50);double left=scroll.VerticalOffset;await Task.Delay(150);
            if(Math.Abs(scroll.VerticalOffset-left)>1)throw new Exception("Drag leave does not stop timer");
            over.Invoke(window,[list,Args(At(viewport.ActualHeight-3),DragDrop.DragOverEvent)]);await Task.Delay(100);
            drop.Invoke(window,[list,Args(At(viewport.ActualHeight/2),DragDrop.DropEvent)]);await Task.Delay(50);double end=scroll.VerticalOffset;await Task.Delay(150);
            if(Math.Abs(scroll.VerticalOffset-end)>1)throw new Exception("Drop does not stop timer");
            Console.WriteLine("PASS leaving viewport and dropping stop autoscroll");
        }
        finally
        {
            typeof(LibraryWindow).GetField("_historyAutoScroll",flags)!.GetValue(window)!.GetType().GetMethod("Stop")!.Invoke(typeof(LibraryWindow).GetField("_historyAutoScroll",flags)!.GetValue(window),null);
            moving.SetValue(window,null);app.History.Clear(true);
        }
    }
}
