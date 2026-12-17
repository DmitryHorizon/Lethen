using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.ViewModels;
using Lethen.App.Views;
using Lethen.Core;
using Lethen.Windows;
internal static partial class Program
{
    private static async Task CheckNotesLayout(App app)
    {
        void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
        using(var history=new MemoryHistoryStore())
        {
            var collection=history.CreateCollection("Atomic note target");int changes=0;bool outside=true;
            history.Changed+=()=>{changes++;outside&=Task.Run(()=>history.Entries.Count).Wait(TimeSpan.FromSeconds(1));};
            Check(history.CreatePinnedNote("Manual note fixture",collection.Id,out var id)==TextEditResult.Success,"Manual note creation succeeds");
            var note=history.Entries.Single();Check(note.Id==id&&note.Kind=="Text"&&note.IsPinned&&note.CollectionIds.Contains(collection.Id)&&note.SourcePath is null&&changes==1&&outside,"Note is pinned and assigned atomically, event outside lock");
            Check(history.CreatePinnedNote(note.Text,null,out var duplicate)==TextEditResult.Duplicate&&duplicate==Guid.Empty&&changes==1,"Duplicate note cannot mutate existing record");
            foreach(string invalid in new[]{"  ","bad\0note","bad\uD800note"})Check(history.CreatePinnedNote(invalid,null,out _)==TextEditResult.InvalidText,"Invalid text rejected without mutation");
            Check(history.CreatePinnedNote("Deleted collection fixture",Guid.NewGuid(),out _)==TextEditResult.NotFound&&history.Entries.Count==1,"Missing collection cannot create a partial note");
        }
        using(var quota=new MemoryHistoryStore())
        {
            for(int i=0;i<MemoryHistoryStore.MaximumEntries;i++)if(quota.CreatePinnedNote("Pinned quota fixture "+i,null,out _)!=TextEditResult.Success)throw new Exception("Quota fixture setup");
            var ids=quota.Entries.Select(x=>x.Id).ToArray();Check(quota.CreatePinnedNote("Over capacity",null,out _)==TextEditResult.CapacityExceeded&&quota.Entries.Select(x=>x.Id).SequenceEqual(ids),"Creating a note at capacity never evicts saved content");
        }
        app.ShowLibrary();var library=app.Windows.OfType<LibraryWindow>().Single();var model=(ShellViewModel)library.DataContext;
        var group=app.History.CreateCollection("Notes collection");await Task.Delay(40);model.SelectedLibraryScope=model.LibraryScopes.Single(x=>x.Id==group.Id.ToString());
        int clipboardEdits=0;model.TextEdited+=(_,_)=>clipboardEdits++;
        model.BeginNewNote.Execute(null);await Task.Delay(50);library.UpdateLayout();var editor=(TextBox)library.FindName("NewNoteEditor");
        Check(model.IsCreatingNote&&editor.IsVisible,"Note button opens a dedicated text editor");
        editor.Text="Created in Library fixture";await Task.Delay(30);Check(model.NewNoteText==editor.Text,"Note editor updates draft binding");model.CreateNote.Execute(null);await Task.Delay(50);
        var created=app.History.Entries.Single();Check(!model.IsCreatingNote&&created.IsPinned&&created.CollectionIds.Contains(group.Id)&&model.LibrarySelected?.Id==created.Id&&clipboardEdits==0,"Saving note selects a pinned collection record without Clipboard editing event");
        model.BeginNewNote.Execute(null);model.NewNoteText="Canceled draft fixture";model.CancelNewNote.Execute(null);Check(app.History.Entries.Count==1&&model.NewNoteText=="","Cancel releases draft without saving");
        model.BeginNewNote.Execute(null);model.NewNoteText=created.Text;model.CreateNote.Execute(null);Check(model.IsCreatingNote&&model.NewNoteMessage.Length>0&&app.History.Entries.Count==1,"Duplicate keeps editor open with useful error");model.CancelNewNote.Execute(null);
        model.SelectedLibraryScope=model.LibraryScopes.Single(x=>x.Id=="all");model.Query="no matching note";model.SelectedKind="Image";model.BeginNewNote.Execute(null);model.NewNoteText="Visible new fixture";model.CreateNote.Execute(null);await Task.Delay(40);
        Check(model.Query==""&&model.SelectedKind=="All"&&model.LibrarySelected?.Entry.Text=="Visible new fixture"&&!model.LibraryItems.IsEmpty,"New note becomes visible despite earlier search/type filters");
        for(int i=0;i<12;i++)app.History.Add(new((uint)(11000+i),null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("layout scroll fixture "+i+"\0")}}));
        library.UpdateLayout();await Task.Delay(40);
        double Left(FrameworkElement e,Visual ancestor)=>e.TransformToAncestor(ancestor).Transform(new Point()).X;
        var title=(TextBlock)library.FindName("LibraryTitle");var search=(TextBox)library.FindName("SearchBox");var actions=(FrameworkElement)library.FindName("LibraryActions");
        Check(Math.Abs(Left(title,library)-Left(search,library))<1&&Math.Abs(Left(actions,library)-Left(search,library))<1,"Library heading, search and actions share one left guide");
        Check(title.Inlines.OfType<Run>().Count()==3&&title.Inlines.All(x=>x.BaselineAlignment==BaselineAlignment.Baseline),"Mixed-size heading uses one typographic baseline");
        Check(Visuals<Button>(library).Any(x=>Equals(x.Content,"Quick View")),"Quick View name is unchanged");
        var scopes=(ListBox)library.FindName("CollectionList");scopes.UpdateLayout();var scope=(ListBoxItem)scopes.ItemContainerGenerator.ContainerFromItem(model.LibraryScopes[0]);
        var scopeSurface=Visuals<Border>(scope).Single(x=>x.Name=="ScopeSurface");
        var createCollection=(Button)library.FindName("AddCollectionButton");var createSurface=(Border)((DockPanel)createCollection.Parent).Parent;
        Console.WriteLine($"GEOMETRY Sidebar row x={Left(scopeSurface,library):F1} width={scopeSurface.ActualWidth:F1}; create x={Left(createSurface,library):F1} width={createSurface.ActualWidth:F1}");
        Check(Math.Abs(Left(scopeSurface,library)-Left(createSurface,library))<1&&Math.Abs(scopeSurface.ActualWidth-createSurface.ActualWidth)<2,"Sidebar items and add-collection field fill the same width");
        var collectionBox=(TextBox)library.FindName("NewCollectionBox");collectionBox.Text="Created with inline plus";await Task.Delay(20);model.CreateCollection.Execute(null);Check(app.History.Collections.Any(x=>x.Name=="Created with inline plus"),"Inline plus retains collection creation");
        model.SelectedLibraryScope=model.LibraryScopes.Single(x=>x.Id=="all");await Task.Delay(30);library.UpdateLayout();
        var list=(ListBox)library.FindName("HistoryList");var scroll=FindScroll(list)!;var bar=(FrameworkElement)scroll.Template.FindName("PART_VerticalScrollBar",scroll);
        var item=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);var surface=Visuals<Border>(item).Single(x=>x.Name=="RecordSurface");
        Console.WriteLine($"GEOMETRY Library title={Left(title,library):F1} card={Left(surface,library):F1} rightInset={library.ActualWidth-Left(surface,library)-surface.ActualWidth:F1} scrollRight={library.ActualWidth-Left(bar,library)-bar.ActualWidth:F1} sidebarWidth={scopeSurface.ActualWidth:F1}");
        Check(Math.Abs(Left(surface,library)-Left(search,library))<=1.1&&library.ActualWidth-Left(bar,library)-bar.ActualWidth>=4&&library.ActualWidth-Left(bar,library)-bar.ActualWidth<=8,"Cards follow content guide; scrollbar has outer breathing room");
        var quick=new QuickWindow(false){DataContext=model,AllowClose=true};quick.Show();ThemeService.ApplyWindow(quick);await Task.Delay(50);quick.UpdateLayout();var quickList=(ListBox)quick.FindName("HistoryList");var quickItem=(ListBoxItem)quickList.ItemContainerGenerator.ContainerFromIndex(0);var quickSurface=Visuals<Border>(quickItem).Single(x=>x.Name=="RecordSurface");
        var quickScroll=FindScroll(quickList)!;var quickBar=(FrameworkElement)quickScroll.Template.FindName("PART_VerticalScrollBar",quickScroll);
        Check(quick.ActualWidth-Left(quickBar,quick)-quickBar.ActualWidth is >=4 and <=8,"Quick View scrollbar stays close to the window edge");
        void CheckScrollRoom(ScrollViewer viewer,string label)
        {
            viewer.UpdateLayout();var scrollbar=(System.Windows.Controls.Primitives.ScrollBar)viewer.Template.FindName("PART_VerticalScrollBar",viewer);scrollbar.ApplyTemplate();var track=(System.Windows.Controls.Primitives.Track)scrollbar.Template.FindName("PART_Track",scrollbar);var thumb=track.Thumb!;thumb.ApplyTemplate();var ink=(Border)thumb.Template.FindName("ThumbBar",thumb);
            ink.Width=9;viewer.UpdateLayout();double x=Left(ink,thumb);
            Check(x>=2&&x+ink.ActualWidth<=thumb.ActualWidth-2&&scrollbar.Margin.Left>=8&&scrollbar.ActualWidth>=16,label+" widened thumb fits without clipping");
        }
        Check(Visuals<Button>(library).Single(x=>Equals(x.Content,"Quick View")).FocusVisualStyle is null,"Quick View button cannot add an extra focus outline");CheckScrollRoom(scroll,"Library");CheckScrollRoom(quickScroll,"Quick View");quick.Close();
        foreach(var box in new[]{search,collectionBox,editor})Check(box.FocusVisualStyle is null,"Text inputs do not add a second keyboard-focus border");
        model.BeginNewNote.Execute(null);editor.Focus();editor.Text=string.Join("\n",Enumerable.Repeat("Long editable note fixture",100));await Task.Delay(40);library.UpdateLayout();
        var editorScroll=(ScrollViewer)editor.Template.FindName("PART_ContentHost",editor);var editBar=Visuals<System.Windows.Controls.Primitives.ScrollBar>(editorScroll).First(x=>x.Orientation==Orientation.Vertical);
        Check(editBar.Template==app.Resources["VerticalScrollTemplate"]&&editBar.ActualWidth>=16,"Multiline editor uses the same roomy vertical scrollbar");model.CancelNewNote.Execute(null);
        Check(app.ApplySettings(app.Settings with{HotkeyModifiers=7,HotkeyKey=0x86},out _),"Settings test shortcut isolated");app.ShowSettings();var settings=app.Windows.OfType<SettingsWindow>().Single();await Task.Delay(60);settings.UpdateLayout();var settingsScroll=(ScrollViewer)settings.FindName("SettingsScroll");
        Check(settingsScroll.Style==app.Resources["HistoryScrollViewer"]&&settingsScroll.Padding.Right==10,"Settings shares Library scrollbar and reserves a separate content gap");
        var settingsBar=(FrameworkElement)settingsScroll.Template.FindName("PART_VerticalScrollBar",settingsScroll);Check(settingsBar.Style==app.Resources["HistoryScrollBar"],"Settings uses transparent Library scrollbar without native track/buttons");
        CheckScrollRoom(settingsScroll,"Settings");settingsScroll.ScrollToEnd();await Task.Delay(60);Check(settingsScroll.VerticalOffset>0,"Settings still scrolls with the shared scrollbar template");settings.Close();
        string root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Lethen-new-note-test-"+Guid.NewGuid().ToString("N"));System.IO.Directory.CreateDirectory(root);Guid saved;
        using(var history=new MemoryHistoryStore())using(var persistence=new HistoryPersistence(history,root,ClipboardPayloadValidator.TryValidateAndDescribe))
        {persistence.Configure(new AppSettings());history.CreatePinnedNote("Persistent manual fixture",null,out saved);await persistence.FlushAsync();Check(persistence.Error is null,"Manual note saved through ordinary history persistence");}
        using(var history=new MemoryHistoryStore())using(var persistence=new HistoryPersistence(history,root,ClipboardPayloadValidator.TryValidateAndDescribe))
        {persistence.Configure(new AppSettings());await persistence.FlushAsync();Check(history.Entries.Single() is {IsPinned:true} note&&note.Id==saved&&note.Text=="Persistent manual fixture","Manual note survives session-mode restart");}
        foreach(var entry in app.History.Entries.ToArray())if(entry.IsPinned)app.History.TogglePin(entry.Id);foreach(var collection in app.History.Collections.ToArray())app.History.DeleteCollection(collection.Id);app.History.Clear(true);
    }
}
