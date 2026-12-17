using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lethen.App.Services;
using Lethen.Core;
namespace Lethen.App.ViewModels;
public sealed class SymbolTile(LocalSymbol entry,string name,bool favorite,bool russian):INotifyPropertyChanged
{
 public LocalSymbol Entry{get;}=entry;
 public string Value=>Entry.Value;
 public bool IsEmoji=>Entry.Id.StartsWith('e');
 private ImageSource? _preview;private bool _previewLoaded;
 public ImageSource? Preview
 {
  get{
   if(!IsEmoji||_previewLoaded)return _preview;_previewLoaded=true;
   var resource=Application.GetResourceStream(new Uri($"/Lethen;component/Assets/Emoji/{Entry.Id}.png",UriKind.Relative));
   if(resource is null)return null;
   using var stream=resource.Stream;var image=new BitmapImage();image.BeginInit();image.StreamSource=stream;image.CacheOption=BitmapCacheOption.OnLoad;image.DecodePixelWidth=32;image.EndInit();image.Freeze();return _preview=image;
  }
 }
 public string Name{get;private set;}=name;
 public bool IsFavorite{get;private set;}=favorite;
 private bool _russian=russian;
 public string FavoriteAction=>_russian?(IsFavorite?$"Убрать «{Name}» из избранного":$"Добавить «{Name}» в избранное"):(IsFavorite?$"Remove {Name} from favorites":$"Add {Name} to favorites");
 internal void Update(string name,bool favorite,bool russian)
 {
  if(Name==name&&IsFavorite==favorite&&_russian==russian)return;
  Name=name;IsFavorite=favorite;_russian=russian;
  foreach(var property in new[]{nameof(Name),nameof(IsFavorite),nameof(FavoriteAction)})PropertyChanged?.Invoke(this,new(property));
 }
 public event PropertyChangedEventHandler? PropertyChanged;
}
public sealed class SymbolCommand(Action<SymbolTile> action):ICommand
{
 public bool CanExecute(object? value)=>value is SymbolTile;
 public void Execute(object? value){if(value is SymbolTile tile)action(tile);}
 public event EventHandler? CanExecuteChanged{add{}remove{}}
}
public sealed record SymbolRow(IReadOnlyList<SymbolTile> Tiles);
public sealed class SymbolsViewModel:INotifyPropertyChanged
{
 private readonly Action<string> _transfer;
 private readonly Action<string[],string[]>? _save;
 private string _kind="",_query="",_group="all",_mode="all",_language="ru";
 private List<string> _recent=[];private HashSet<string> _favorites=[];
 public bool EmojiEnabled{get;private set;}=true;
 public bool SymbolsEnabled{get;private set;}=true;
 public bool IsEmojiActive=>_kind=="emoji";
 public bool IsSymbolsActive=>_kind=="symbols";
 private void NotifyTabs(){Changed(nameof(IsEmojiActive));Changed(nameof(IsSymbolsActive));}
 public bool IsOpen=>_kind.Length>0;
 public string Title=>Label(_kind=="emoji"?"EmojiTab":"SymbolsTab");
 public string Query{get=>_query;set{_query=value;Refresh();Changed();}}
 public string SelectedGroup{get=>_group;set{_group=value??"all";Refresh();Changed();}}
 public string SelectedMode{get=>_mode;set{_mode=value??"all";Refresh();Changed();}}
 public ObservableCollection<SymbolTile> Items{get;}=[];
 public IReadOnlyList<Choice> Groups{get;private set;}=[];
 public IReadOnlyList<Choice> Modes=>new[]{new Choice("all",Label("SymbolAll")),new Choice("recent",Label("SymbolRecent")),new Choice("favorites",Label("SymbolFavorites"))};
 public bool IsEmpty=>Items.Count==0;
 public string ModeLabel=>_language=="ru"?"Показать символы":"Show symbols";
 public string GroupLabel=>_language=="ru"?"Категория символов":"Symbol category";
 public event Action? SearchResetRequested;
 public ICommand OpenEmoji{get;}public ICommand OpenSymbols{get;}public ICommand Close{get;}
 public ICommand Select{get;}public ICommand ToggleFavorite{get;}
 public SymbolsViewModel(Action<string>? transfer=null,Action<string[],string[]>? save=null)
 {
  _transfer=transfer??(_=>{});_save=save;
  OpenEmoji=new UiCommand(()=>Open("emoji"),()=>EmojiEnabled);OpenSymbols=new UiCommand(()=>Open("symbols"),()=>SymbolsEnabled);
  Close=new UiCommand(()=>{if(!IsOpen)return;_kind="";Items.Clear();SearchResetRequested?.Invoke();Changed(nameof(IsOpen));Changed(nameof(IsEmpty));NotifyTabs();});
  Select=new SymbolCommand(tile=>{
   if(!IsOpen||!LocalSymbolCatalog.Get(_kind).Any(x=>x.Id==tile.Entry.Id))return;
   _transfer(LocalSymbolCatalog.Get(_kind).First(x=>x.Id==tile.Entry.Id).Value);_recent.Remove(tile.Entry.Id);_recent.Insert(0,tile.Entry.Id);_recent=_recent.Take(32).ToList();Save();Refresh();
  });
  ToggleFavorite=new SymbolCommand(tile=>{if(!IsOpen||!LocalSymbolCatalog.Get(_kind).Any(x=>x.Id==tile.Entry.Id))return;if(!_favorites.Add(tile.Entry.Id))_favorites.Remove(tile.Entry.Id);Save();Refresh();});
 }
 public void Configure(AppSettings settings)
 {
  EmojiEnabled=settings.EnableEmoji;SymbolsEnabled=settings.EnableSymbols;
  _recent=settings.SymbolRecentIds.ToList();_favorites=settings.SymbolFavoriteIds.ToHashSet();_language=settings.Language;
  if(_kind=="emoji"&&!EmojiEnabled||_kind=="symbols"&&!SymbolsEnabled)Close.Execute(null);
  if(IsOpen)BuildGroups();Refresh();
  foreach(var name in new[]{nameof(EmojiEnabled),nameof(SymbolsEnabled),nameof(Title),nameof(Modes),nameof(ModeLabel),nameof(GroupLabel)})Changed(name);
  CommandManager.InvalidateRequerySuggested();
 }
 private void Open(string kind){_kind=kind;NotifyTabs();SearchResetRequested?.Invoke();_query="";_group="all";_mode="all";BuildGroups();Refresh();foreach(var name in new[]{nameof(IsOpen),nameof(Title),nameof(Query),nameof(SelectedGroup),nameof(SelectedMode),nameof(Modes)})Changed(name);}
 private void BuildGroups()
 {
  var selected=_group;
  // Publish the complete list at once. Clearing a bound collection transiently
  // resets SelectedValue in both windows and can leave the category blank.
  Groups=[new("all",Label("SymbolAllGroups")),..LocalSymbolCatalog.Get(_kind).Select(x=>x.Group).Distinct().Select(group=>new Choice(group,Label("SymbolGroup_"+group)))];
  _group=Groups.Any(x=>x.Value==selected)?selected:"all";
  Changed(nameof(Groups));Changed(nameof(SelectedGroup));
 }
 private void Refresh()
 {
  if(!IsOpen){Items.Clear();Changed(nameof(IsEmpty));return;}
  IEnumerable<LocalSymbol> entries=LocalSymbolCatalog.Get(_kind);
  if(_group!="all")entries=entries.Where(x=>x.Group==_group);
  if(_mode=="recent")entries=entries.Where(x=>_recent.Contains(x.Id)).OrderBy(x=>_recent.IndexOf(x.Id));
  else if(_mode=="favorites")entries=entries.Where(x=>_favorites.Contains(x.Id));
  string query=_query.Trim();if(query.Length>0)entries=entries.Where(x=>x.Russian.Contains(query,StringComparison.OrdinalIgnoreCase)||x.English.Contains(query,StringComparison.OrdinalIgnoreCase)||x.Value.Contains(query,StringComparison.Ordinal));
  var wanted=entries.ToArray();var ids=wanted.Select(x=>x.Id).ToHashSet();
  for(int index=Items.Count-1;index>=0;index--)if(!ids.Contains(Items[index].Entry.Id))Items.RemoveAt(index);
  for(int index=0;index<wanted.Length;index++)
  {
   var entry=wanted[index];int current=-1;
   for(int candidate=index;candidate<Items.Count;candidate++)if(Items[candidate].Entry.Id==entry.Id){current=candidate;break;}
   string name=(_language=="ru"?entry.Russian:entry.English).Split('|')[0].Trim();
   if(current<0)Items.Insert(index,new(entry,name,_favorites.Contains(entry.Id),_language=="ru"));
   else{if(current!=index)Items.Move(current,index);Items[index].Update(name,_favorites.Contains(entry.Id),_language=="ru");}
  }
  Changed(nameof(Items));Changed(nameof(IsEmpty));
 }
 private void Save()=>_save?.Invoke(_recent.ToArray(),_favorites.OrderBy(x=>x,StringComparer.Ordinal).ToArray());
 private static string Label(string key)=>System.Windows.Application.Current.TryFindResource(key) as string??key;
 public event PropertyChangedEventHandler? PropertyChanged;
 private void Changed([CallerMemberName]string? name=null)=>PropertyChanged?.Invoke(this,new(name));
}
