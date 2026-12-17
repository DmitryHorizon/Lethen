using System.Collections;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.ViewModels;
using Lethen.App.Views;
using Lethen.Core;
using Lethen.Windows;

internal static partial class Program
{
    private static async Task CheckCollectionEditor(App app)
    {
        void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
        app.ShowLibrary();var window=app.Windows.OfType<LibraryWindow>().Single();
        var model=(ShellViewModel)window.DataContext;
        var first=app.History.CreateCollection("Design fixture");var other=app.History.CreateCollection("Another collection");
        app.History.Add(new(9910,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("synthetic editor membership\0")}}));
        var note=app.History.Entries.Single();app.History.SetCollectionMembership(note.Id,first.Id,true);
        await Task.Delay(60);
        var ids=app.History.Collections.Select(x=>x.Id).ToArray();
        LibraryScopeChoice Scope()=>model.LibraryScopes.Single(x=>x.Id==first.Id.ToString());
        var picker=(CollectionIconPicker)window.FindName("CollectionIcons");
        model.ManageCollection(Scope(),false);await Task.Delay(60);window.UpdateLayout();
        Check(model.CollectionDialogTitle==app.Text["EditCollection"],"Edit action opens collection editor");
        Check(((FrameworkElement)picker.Parent).IsVisible,"Icon picker always visible while editing");
        model.CollectionDraft="Renamed fixture";picker.SetCurrentValue(CollectionIconPicker.IconProperty,"work");await Task.Delay(30);
        Check(model.CollectionDraftIcon=="work","Picker selection updates draft through binding");
        model.SaveCollectionChange.Execute(null);await Task.Delay(40);
        Check(app.History.Collections.Single(x=>x.Id==first.Id) is {Name:"Renamed fixture",Icon:"work"},"Name and stock icon saved together");
        Check(app.History.Collections.Select(x=>x.Id).SequenceEqual(ids)&&note.CollectionIds.Contains(first.Id),"Editing preserves IDs, order and membership");
        model.ManageCollection(Scope(),false);model.CollectionDraft="Canceled name";model.CollectionDraftIcon="heart";model.CancelCollectionChange.Execute(null);
        Check(app.History.Collections.Single(x=>x.Id==first.Id) is {Name:"Renamed fixture",Icon:"work"},"Cancel preserves original name and icon");
        model.ManageCollection(Scope(),false);model.CollectionDraft=other.Name;model.CollectionDraftIcon="camera";model.SaveCollectionChange.Execute(null);
        Check(model.IsCollectionDialogOpen&&app.History.Collections.Single(x=>x.Id==first.Id) is {Name:"Renamed fixture",Icon:"work"},"Duplicate name cannot partially save an icon");model.CancelCollectionChange.Execute(null);
        model.ManageCollection(Scope(),false);await Task.Delay(30);
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var entries=(ICollection)typeof(CollectionIconPicker).GetField("_emoji",flags)!.GetValue(picker)!;
        Check(entries.Count==1594&&CollectionIconAssets.Builtins.Count==24,"All bundled emoji and 24 stock icons available");
        var categories=(WrapPanel)picker.FindName("Categories");Check(categories.Children.Count==9,"Nine theme categories available");
        typeof(CollectionIconPicker).GetMethod("Emoji_Click",flags)!.Invoke(picker,[picker,new RoutedEventArgs()]);
        var tiles=(ListBox)picker.FindName("Tiles");window.UpdateLayout();
        var rows=tiles.Items.Cast<IReadOnlyList<CollectionIconTile>>().ToArray();
        Check(rows.SelectMany(x=>x).All(x=>x.Group=="faces"),"Emoji category limits displayed tiles");
        var people=categories.Children.OfType<Button>().Single(b=>Equals(b.Tag,"people"));people.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(30);
        Check(tiles.Items.Cast<IReadOnlyList<CollectionIconTile>>().SelectMany(x=>x).All(x=>x.Group=="people"),"Category icon switches visible group");
        var search=(TextBox)picker.FindName("IconSearchBox");search.Text="пицца";await Task.Delay(180);
        Check(tiles.Items.Cast<IReadOnlyList<CollectionIconTile>>().SelectMany(x=>x).Any(x=>x.Keywords.Contains("пицца")),"Search finds emoji outside selected category");
        window.UpdateLayout();var choice=Visuals<Button>(tiles).First(b=>b.DataContext is CollectionIconTile);var chosen=(CollectionIconTile)choice.DataContext;choice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(20);
        Check(model.CollectionDraftIcon==chosen.Id&&chosen.IsSelected,"Click selects emoji and highlights current choice");
        search.Clear();await Task.Delay(150);window.UpdateLayout();
        Check(Visuals<CollectionGlyph>(tiles).Count()<120,"Only viewport emoji rows are realized");
        var emoji=LocalSymbolCatalog.Get("emoji").First();model.CollectionDraftIcon="emoji:"+emoji.Id;model.SaveCollectionChange.Execute(null);await Task.Delay(30);window.UpdateLayout();
        Check(Scope().Icon=="emoji:"+emoji.Id&&CollectionIconAssets.Image(Scope().Icon) is not null,"Bundled color emoji becomes sidebar icon");
        model.ManageCollection(Scope(),false);typeof(CollectionIconPicker).GetMethod("Default_Click",flags)!.Invoke(picker,[picker,new RoutedEventArgs()]);model.SaveCollectionChange.Execute(null);
        Check(Scope().Icon=="folder","Default restores folder icon");
        Check(CollectionIconAssets.Builtins.All(x=>app.TryFindResource("CollectionIcon_"+x.Id) is Geometry{Bounds.IsEmpty:false}),"All saved collection IDs resolve to visible Lucide geometry");
        Check(app.ApplySettings(app.Settings with{Language="en",HotkeyModifiers=7,HotkeyKey=0x87},out _),"Test language change applied");
        model.ManageCollection(Scope(),false);await Task.Delay(50);
        var builtin=(IEnumerable<CollectionIconTile>)typeof(CollectionIconPicker).GetField("_icons",flags)!.GetValue(picker)!;
        Check(builtin.First().Name=="Folder"&&model.CollectionDialogTitle=="Edit collection","Editor labels update after changing language");model.CancelCollectionChange.Execute(null);
        model.ManageCollection(Scope(),false);window.Height=480;window.UpdateLayout();await Task.Delay(30);
        var overlay=(Grid)window.FindName("CollectionDialogOverlay");
        var panel=Visuals<Border>(overlay).First(b=>b.Width==510);
        Check(panel.ActualHeight<=window.ActualHeight&&Visuals<ScrollViewer>(overlay).Any(v=>v.ScrollableHeight>0),"Small Library window keeps editor scrollable");model.CancelCollectionChange.Execute(null);
        string root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Lethen-editor-persistence-"+Guid.NewGuid().ToString("N"));System.IO.Directory.CreateDirectory(root);Guid persistedId;
        using(var history=new MemoryHistoryStore())
        using(var persistence=new HistoryPersistence(history,root,ClipboardPayloadValidator.TryValidateAndDescribe))
        {
            persistence.Configure(new AppSettings());var collection=history.CreateCollection("Persistent icon fixture");persistedId=collection.Id;
            history.Add(new(1,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("synthetic icon restart\0")}}));history.SetCollectionMembership(history.Entries.Single().Id,collection.Id,true);
            history.EditCollection(collection.Id,"Saved emoji","emoji:"+emoji.Id);await persistence.FlushAsync();Check(persistence.Error is null,"Icon edit saved through normal persistence pipeline");
        }
        using(var history=new MemoryHistoryStore())
        using(var persistence=new HistoryPersistence(history,root,ClipboardPayloadValidator.TryValidateAndDescribe))
        {
            persistence.Configure(new AppSettings());await persistence.FlushAsync();Check(history.Collections.Single() is {Name:"Saved emoji"} stored&&stored.Id==persistedId&&stored.Icon=="emoji:"+emoji.Id&&history.Entries.Single().CollectionIds.Contains(persistedId),"Restart restores edited name, emoji and collection membership");
        }
        foreach(var group in app.History.Collections.ToArray())app.History.DeleteCollection(group.Id);
        app.History.Clear(true);
    }
}
