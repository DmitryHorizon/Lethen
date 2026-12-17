using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.ViewModels;
using Lethen.App.Views;
using Lethen.Core;
using Lethen.Windows;
internal static partial class Program
{
    private static async Task CheckCollectionDrop(App app)
    {
        void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
        app.ShowLibrary();var window=app.Windows.OfType<LibraryWindow>().Single();var model=(ShellViewModel)window.DataContext;
        var first=app.History.CreateCollection("First collection");var target=app.History.CreateCollection("Target collection");
        app.History.Add(new(10001,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("synthetic dragged note\0")}}));var entry=app.History.Entries.Single();app.History.TogglePin(entry.Id);app.History.SetCollectionMembership(entry.Id,first.Id,true);
        var order=app.History.Entries.Select(x=>x.Id).ToArray();var groups=app.History.Collections.Select(x=>x.Id).ToArray();
        await Task.Delay(50);window.UpdateLayout();var list=(ListBox)window.FindName("CollectionList");
        ListBoxItem Row(string id){list.UpdateLayout();return (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(model.LibraryScopes.Single(x=>x.Id==id));}
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;var moving=typeof(LibraryWindow).GetField("_movingEntry",flags)!;
        var over=typeof(LibraryWindow).GetMethod("CollectionList_DragOver",flags)!;var drop=typeof(LibraryWindow).GetMethod("CollectionList_Drop",flags)!;var leave=typeof(LibraryWindow).GetMethod("CollectionList_DragLeave",flags)!;
        var constructor=typeof(DragEventArgs).GetConstructors(flags).Single(x=>x.GetParameters().Length==5);
        DragEventArgs Args(ListBoxItem row,RoutedEvent routed,Point? point=null){var args=(DragEventArgs)constructor.Invoke([new DataObject("Lethen.Library.Reorder",entry.Id.ToString()),DragDropKeyStates.LeftMouseButton,DragDropEffects.Move|DragDropEffects.Copy,row,point??new Point(5,5)]);args.RoutedEvent=routed;args.Source=row;return args;}
        var targetRow=Row(target.Id.ToString());var foreign=Args(targetRow,DragDrop.DropEvent);drop.Invoke(window,[list,foreign]);Check(foreign.Effects==DragDropEffects.None&&!entry.CollectionIds.Contains(target.Id),"External data cannot assign a collection");
        moving.SetValue(window,(Guid?)entry.Id);
        try
        {
            var hover=Args(targetRow,DragDrop.DragOverEvent);over.Invoke(window,[list,hover]);
            Check(hover.Effects==DragDropEffects.Copy&&Equals(targetRow.Tag,"EntryCollectionTarget")&&!entry.CollectionIds.Contains(target.Id),"Hover highlights target without changing membership");
            var exit=Args(targetRow,DragDrop.DragLeaveEvent,new Point(-100,-100));leave.Invoke(window,[list,exit]);Check(targetRow.Tag is null,"Leaving target clears highlight");
            var args=Args(targetRow,DragDrop.DropEvent);drop.Invoke(window,[list,args]);
            Check(args.Effects==DragDropEffects.Copy&&entry.CollectionIds.Contains(target.Id)&&entry.CollectionIds.Contains(first.Id)&&entry.IsPinned,"Drop adds membership without removing other collections or pin");
            Check(app.History.Entries.Select(x=>x.Id).SequenceEqual(order)&&app.History.Collections.Select(x=>x.Id).SequenceEqual(groups),"Drop preserves both record and collection order");
            targetRow=Row(target.Id.ToString());int changes=0;Action changed=()=>changes++;app.History.Changed+=changed;drop.Invoke(window,[list,Args(targetRow,DragDrop.DropEvent)]);app.History.Changed-=changed;Check(changes==0,"Repeated drop is idempotent");
            var all=Args(Row("all"),DragDrop.DropEvent);drop.Invoke(window,[list,all]);Check(all.Effects==DragDropEffects.None,"All-items navigation is not a collection target");
        }
        finally{moving.SetValue(window,null);typeof(LibraryWindow).GetMethod("ClearEntryCollectionTarget",flags)!.Invoke(window,null);}
        string path=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Lethen-drop-test-"+Guid.NewGuid().ToString("N"));System.IO.Directory.CreateDirectory(path);
        Guid saved;
        using(var history=new MemoryHistoryStore())
        using(var persistence=new HistoryPersistence(history,path,ClipboardPayloadValidator.TryValidateAndDescribe))
        {
            persistence.Configure(new AppSettings());var collection=history.CreateCollection("Drop destination");saved=collection.Id;history.Add(new(1,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("synthetic persistent drop\0")}}));
            using var isolatedModel=new ShellViewModel(history,()=>{},()=>{},()=>{},()=>{},()=>{},()=>{},()=>{},()=>{},()=>{});
            Check(isolatedModel.AddEntryToCollection(history.Entries.Single().Id,collection.Id),"Drop uses normal membership operation");await persistence.FlushAsync();Check(persistence.Error is null,"Drop membership persists without storage errors");
        }
        using(var history=new MemoryHistoryStore())
        using(var persistence=new HistoryPersistence(history,path,ClipboardPayloadValidator.TryValidateAndDescribe))
        {persistence.Configure(new AppSettings());await persistence.FlushAsync();Check(history.Entries.Single().CollectionIds.Contains(saved),"Dropped record remains in collection after restart");}
        app.History.TogglePin(entry.Id);foreach(var collection in app.History.Collections.ToArray())app.History.DeleteCollection(collection.Id);app.History.Clear(true);
    }
}
