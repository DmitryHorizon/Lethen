using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Lethen.Core;
using Lethen.App.Services;
namespace Lethen.App.ViewModels;

public sealed class UiCommand(Action action,Func<bool>? allowed=null):ICommand
{
 public bool CanExecute(object? p)=>allowed?.Invoke()??true;
 public void Execute(object? p){if(CanExecute(p))action();}
 public event EventHandler? CanExecuteChanged {add=>CommandManager.RequerySuggested+=value;remove=>CommandManager.RequerySuggested-=value;}
}
public sealed class CardCommand(Action<HistoryCard> action,Func<HistoryCard,bool>? allowed=null):ICommand
{
 public bool CanExecute(object? p)=>p is HistoryCard card&&(allowed?.Invoke(card)??true);
 public void Execute(object? p){if(p is HistoryCard card&&CanExecute(card))action(card);}
 public event EventHandler? CanExecuteChanged {add=>CommandManager.RequerySuggested+=value;remove=>CommandManager.RequerySuggested-=value;}
}
public sealed class HistoryCard(HistoryEntry entry,ThumbnailCache thumbnails,Action<Guid,bool>? markChanged=null,FileSizeCache? fileSizes=null,IReadOnlyDictionary<Guid,string>? collections=null):INotifyPropertyChanged
{
 private bool _marked;
 private DateTimeOffset _copiedUntil;
 public bool IsCopied=>DateTimeOffset.UtcNow<_copiedUntil;
 public async void ShowCopied(){var until=DateTimeOffset.UtcNow.AddMilliseconds(1200);_copiedUntil=until;PropertyChanged?.Invoke(this,new(nameof(IsCopied)));await Task.Delay(1250);if(_copiedUntil==until){_copiedUntil=default;PropertyChanged?.Invoke(this,new(nameof(IsCopied)));}}
 public bool IsMarked{get=>_marked;set{if(_marked==value)return;_marked=value;PropertyChanged?.Invoke(this,new(nameof(IsMarked)));markChanged?.Invoke(Id,value);}}
 public event PropertyChangedEventHandler? PropertyChanged;
 public HistoryEntry Entry{get;}=entry;
 public bool HasVisualContent{get;}=entry.Kind=="Image"||FileImagePreview.HasImageReferences(entry);
 public Guid Id=>Entry.Id;
 public string Kind=>System.Windows.Application.Current.TryFindResource("Kind"+Entry.Kind) as string??Entry.Kind;
 public string Preview=>Entry.Kind=="Files"?FileName(Entry.Preview):Entry.Preview;
 public string SecondaryText=>Entry.Kind=="Files"?Entry.Preview:"";
 public IReadOnlyList<string> CollectionNames{get;}=entry.CollectionIds.Where(id=>collections?.ContainsKey(id)==true).Select(id=>collections![id]).ToArray();
 public DateTimeOffset DisplayTime{get;}=entry.LastSeenUtc;
 public string Detail=>Entry.LastSeenUtc.ToLocalTime().ToString("g")+" · "+SizeDescription;
 private string SizeDescription {
  get {
   if(Entry.Kind=="Files"){
    if(fileSizes is null)return Label("FileSizeUnavailable");
    return fileSizes.TryGet(Entry,out var size)?size is {} bytes?FormatBytes(bytes):Label("FileSizeUnavailable"):Label("FileSizeLoading");
   }
   return (Entry.Kind=="Image"?Label("ClipboardDataSize")+" ":"")+FormatBytes(Entry.ByteCount);
  }
 }
 private static string Label(string key)=>System.Windows.Application.Current.TryFindResource(key) as string??key;
 private static string FormatBytes(long bytes)=>bytes<1024?bytes+" B":bytes<1024*1024?(bytes/1024d).ToString("0.#")+" KB":(bytes/(1024d*1024)).ToString("0.#")+" MB";
 public void RefreshFileSize()=>PropertyChanged?.Invoke(this,new(nameof(Detail)));
 public bool IsPinned=>Entry.IsPinned;
 public bool IsFavorite=>Entry.IsFavorite;
 public BitmapSource? Thumbnail=>thumbnails.Get(Entry);
 private static string FileName(string text){var line=text.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()??text;try{return System.IO.Path.GetFileName(line);}catch{return line;}}
}
public sealed record LibraryScopeChoice(string Id,string Name,string Group="",string Icon="folder")
{
 public bool IsCollection=>Guid.TryParse(Id,out _);
}
public sealed record KindChoice(string Value,string Label);
public sealed class CollectionChoice:INotifyPropertyChanged
{
 private bool? _included; private readonly Action<bool> _change;
 public Guid Id{get;} public string Name{get;}
 public bool? IsIncluded{get=>_included;set{if(_included==value)return;bool next=_included is null||value==true;_included=next;PropertyChanged?.Invoke(this,new(nameof(IsIncluded)));_change(next);}}
 public CollectionChoice(Guid id,string name,bool? included,Action<bool> change){Id=id;Name=name;_included=included;_change=change;}
 public event PropertyChangedEventHandler? PropertyChanged;
}
public sealed class ShellViewModel:INotifyPropertyChanged,IDisposable
{
 private readonly MemoryHistoryStore _history;
 private readonly Dispatcher _dispatcher=Dispatcher.CurrentDispatcher;
 private readonly ThumbnailCache _thumbnails=new();
 private readonly FileSizeCache _fileSizes=new();
 private readonly ObservableCollection<HistoryCard> _cards=new();
 private readonly HashSet<Guid> _marked=[];
 private Guid[] _pendingDelete=[];
 private bool _isCreatingNote;
 private Guid? _noteCollection;
 private string _noteText="",_noteError="";
 public bool IsCreatingNote=>_isCreatingNote;
 public string NewNoteText{get=>_noteText;set{_noteText=value;_noteError="";Changed();Changed(nameof(NewNoteMessage));CommandManager.InvalidateRequerySuggested();}}
 public string NewNoteMessage=>_noteError.Length==0?"":Label(_noteError);
 public ICommand BeginNewNote{get;}public ICommand CreateNote{get;}public ICommand CancelNewNote{get;}
 private HistoryEntry? _editingEntry;
 private HistoryCard? _detailsCard;
 private CancellationTokenSource? _detailsCancellation;
 public ObservableCollection<DetailProperty> DetailProperties{get;}=new();
 public bool DetailsLoading{get;private set;}
 public HistoryCard? DetailsCard=>_detailsCard;
 public bool IsDetailsOpen=>_detailsCard is not null;
 public ICommand OpenDetails{get;} public ICommand CloseDetails{get;}
 public ICommand OpenCardDetails{get;}
 private string _editText="",_editMessageKey="";
 public bool IsEditing=>_editingEntry is not null;
 public bool CanEditText=>!IsEditing&&LibrarySelected?.Entry.Kind is "Text" or "Url" or "RichText";
 public string EditText{get=>_editText;set{_editText=value;_editMessageKey="";Changed();Changed(nameof(EditMessage));CommandManager.InvalidateRequerySuggested();}}
 public string EditMessage=>_editMessageKey.Length==0?"":Label(_editMessageKey);
 public ICommand BeginEdit{get;} public ICommand SaveEdit{get;} public ICommand CancelEdit{get;}
 public int MarkedCount=>_marked.Count;
 public bool DeleteConfirmationVisible=>_pendingDelete.Length>0;
 public ICommand SelectVisible{get;} public ICommand ClearMarked{get;}
 public ICommand PinMarked{get;} public ICommand UnpinMarked{get;}
 public ICommand RequestDeleteMarked{get;} public ICommand ConfirmDeleteMarked{get;} public ICommand CancelDeleteMarked{get;}
 private bool _disposed,_paused;
 private string _status="",_shortcut="Ctrl + Alt + V",_query="",_pauseLabel="";
 private HistoryCard? _selected;
 private HistoryCard? _librarySelected;
 public HistoryCard? LibrarySelected{get=>_librarySelected;set{_librarySelected=value;Changed();Changed(nameof(CanEditText));Changed(nameof(CanAssignCollection));RebuildMembership();if(_libraryActive){_selected=value;Changed(nameof(Selected));CommandManager.InvalidateRequerySuggested();}}}
 private bool _libraryActive,_rebuilding;
 private string _selectedKind="All",_newCollectionName="";
 private LibraryScopeChoice? _scope;
 private bool _collectionMenuOpen;
 private Guid[] _collectionTargets=[];
 public ICollectionView GroupedScopes{get;}
 public ICollectionView CollectionMenuItems{get;}
 public bool CollectionMenuOpen{get=>_collectionMenuOpen;set{_collectionMenuOpen=value;if(value){_collectionTargets=TargetIds();RebuildMembership();}else _collectionTargets=[];Changed();}}
 public bool CanAssignCollection=>MarkedCount>0||LibrarySelected is not null;
 public string LibraryHeading=>Label("Library")+" • "+(_scope?.Name??Label("AllItems"));
 private string _historyMode="";
 public string HistoryMode{get=>_historyMode;set{_historyMode=value;Changed();}}
 private Guid? _managedCollection;
 private bool _deleteCollection;
 private string _collectionDraft="",_collectionError="";
 public bool IsCollectionDialogOpen=>_managedCollection.HasValue;
 public bool IsRenamingCollection=>IsCollectionDialogOpen&&!_deleteCollection;
 public string CollectionDialogTitle=>Label(_deleteCollection?"DeleteCollection":"EditCollection");
 public string CollectionSaveLabel=>Label(_deleteCollection?"DeleteCollection":"SaveEditedText");
 private string _collectionDraftIcon="folder";
 public string CollectionDraftIcon{get=>_collectionDraftIcon;set{_collectionDraftIcon=CollectionIconAssets.Exists(value??"")?value??"folder":"folder";Changed();}}
 public string CollectionDraft{get=>_collectionDraft;set{_collectionDraft=value;_collectionError="";Changed();Changed(nameof(CollectionError));CommandManager.InvalidateRequerySuggested();}}
 public string CollectionError=>_collectionError;
 public ICommand SaveCollectionChange{get;} public ICommand CancelCollectionChange{get;}
 public void ManageCollection(LibraryScopeChoice scope,bool delete)
 {
  if(!Guid.TryParse(scope.Id,out var id)||!_history.Collections.Any(c=>c.Id==id))return;
  Symbols.Close.Execute(null);CloseEditor();CollectionMenuOpen=false;_managedCollection=id;_deleteCollection=delete;CollectionDraft=scope.Name;CollectionDraftIcon=scope.Icon;NotifyCollectionDialog();
 }
 private void NotifyCollectionDialog(){Changed(nameof(IsCollectionDialogOpen));Changed(nameof(IsRenamingCollection));Changed(nameof(CollectionDialogTitle));Changed(nameof(CollectionSaveLabel));}
 private Guid[] TargetIds()=>_marked.Count>0?_marked.ToArray():LibrarySelected is {} card?[card.Id]:[];
 private KindChoice[] _kindChoices=[];
 public ICollectionView LibraryItems{get;}
 public ObservableCollection<LibraryScopeChoice> LibraryScopes{get;}=new();
 public ObservableCollection<CollectionChoice> CollectionChoices{get;}=new();
 public IReadOnlyList<KindChoice> KindChoices=>_kindChoices;
 public LibraryScopeChoice? SelectedLibraryScope{get=>_scope;set{if(_rebuilding)return;CollectionMenuOpen=false;Symbols.Close.Execute(null);_scope=value;RefreshLibrary();Changed();Changed(nameof(LibraryHeading));}}
 public string SelectedKind{get=>_selectedKind;set{if(_rebuilding)return;CollectionMenuOpen=false;Symbols.Close.Execute(null);_selectedKind=value??"All";RefreshLibrary();Changed();}}
 public string NewCollectionName{get=>_newCollectionName;set{_newCollectionName=value;Changed();CommandManager.InvalidateRequerySuggested();}}
 public ICommand CreateCollection{get;}
 public SymbolsViewModel Symbols{get;}
 public bool IsHistoryVisible=>!Symbols.IsOpen;
 public string SearchPrompt=>Label(Symbols.IsOpen?"SymbolSearch":"SearchNotes");
 public void ConfigureModules(AppSettings settings){Symbols.Configure(settings);Changed(nameof(SearchPrompt));}
 public ICollectionView Items{get;}
 public string Status{get=>_status;set{_status=value;Changed();}}
 public string Shortcut{get=>_shortcut;set{_shortcut=value;Changed();}}
 public string Query{get=>_query;set{CollectionMenuOpen=false;_query=value;Symbols.Query=value;Items.Refresh();LibraryItems.Refresh();EnsureSelection();TrimMarks();Changed();Changed(nameof(IsEmpty));}}
 public string PauseLabel{get=>_pauseLabel;set{_pauseLabel=value;Changed();}}
 public bool IsPaused{get=>_paused;set{_paused=value;Changed();}}
 public bool IsEmpty=>Items.IsEmpty;
 public bool HasClearableItems=>_cards.Any(c=>!c.Entry.IsProtected);
 private string _quickPasteMessage="";
 public string QuickPasteMessage{get=>_quickPasteMessage;set{_quickPasteMessage=value;Changed();}}
 public HistoryCard? Selected{get=>_selected;set{_selected=value;Changed();RebuildMembership();CommandManager.InvalidateRequerySuggested();}}
 public ICommand OpenQuick{get;} public ICommand OpenLibrary{get;} public ICommand OpenSettings{get;} public ICommand Exit{get;}
 public ICommand Copy{get;} public ICommand Paste{get;} public ICommand PastePlain{get;} public ICommand Delete{get;} public ICommand Pin{get;} public ICommand Pause{get;} public ICommand Clear{get;}
 public ICommand CopyCard{get;} public ICommand PinCard{get;} public ICommand DeleteCard{get;} public ICommand PasteCard{get;}
 public event Action? ScrollToTopRequested;
 public event Action<HistoryEntry,HistoryEntry>? TextEdited;
 public void ConfirmCopied(Guid id){_cards.FirstOrDefault(c=>c.Id==id)?.ShowCopied();}
 public ShellViewModel(MemoryHistoryStore history,Action quick,Action library,Action settings,Action exit,Action copy,Action paste,Action plain,Action pause,Action clear,Action<string>? insertSymbol=null,Action<string[],string[]>? saveSymbols=null)
 {
  Symbols=new SymbolsViewModel(insertSymbol,saveSymbols);Symbols.SearchResetRequested+=()=>Query="";Symbols.PropertyChanged+=(_,e)=>{if(e.PropertyName==nameof(Symbols.IsOpen)){Changed(nameof(SearchPrompt));Changed(nameof(IsHistoryVisible));}};
  _history=history;
  Items=new ListCollectionView(_cards); LibraryItems=new ListCollectionView(_cards); LibraryItems.Filter=o=>o is HistoryCard card&&MatchesLibrary(card);
  GroupedScopes=new ListCollectionView(LibraryScopes);GroupedScopes.GroupDescriptions.Add(new PropertyGroupDescription(nameof(LibraryScopeChoice.Group)));
  CollectionMenuItems=new ListCollectionView(CollectionChoices);
  Items.Filter=o=>o is HistoryCard card&&(string.IsNullOrWhiteSpace(_query)||card.Entry.Text.Contains(_query,StringComparison.OrdinalIgnoreCase));
  OpenQuick=new UiCommand(quick);OpenLibrary=new UiCommand(library);OpenSettings=new UiCommand(settings);Exit=new UiCommand(exit);
  Copy=new UiCommand(copy,()=>Selected is not null);Paste=new UiCommand(paste,()=>Selected is not null);
  PastePlain=new UiCommand(plain,()=>Selected is not null&&(Selected.Entry.HasFormat("UnicodeText")||Selected.Entry.HasFormat("HTML Format")||Selected.Entry.HasFormat("Rich Text Format")));
  Delete=new UiCommand(()=>{if(Selected is not null)_history.Remove(Selected.Id);},()=>Selected is {IsPinned:false});
  Pin=new UiCommand(()=>{if(Selected is not null)_history.TogglePin(Selected.Id);},()=>Selected is not null);
  Pause=new UiCommand(pause);Clear=new UiCommand(clear,()=>HasClearableItems);
  CopyCard=new CardCommand(c=>{Selected=c;Copy.Execute(null);});PinCard=new CardCommand(c=>_history.TogglePin(c.Id));
  DeleteCard=new CardCommand(c=>_history.Remove(c.Id),c=>!c.IsPinned);PasteCard=new CardCommand(c=>{Selected=c;Paste.Execute(null);});
  CreateCollection=new UiCommand(()=>{
   var created=_history.CreateCollection(NewCollectionName);
   NewCollectionName="";
   _scope=LibraryScopes.FirstOrDefault(x=>x.Id==created.Id.ToString());
   Changed(nameof(SelectedLibraryScope));Changed(nameof(LibraryHeading));RefreshLibrary();
  },()=>!string.IsNullOrWhiteSpace(NewCollectionName)&&NewCollectionName.Trim().Length<=64&&_history.Collections.Count<MemoryHistoryStore.MaximumCollections);
  CancelCollectionChange=new UiCommand(()=>{_managedCollection=null;CollectionDraft="";NotifyCollectionDialog();});
  SaveCollectionChange=new UiCommand(()=>{
   if(_managedCollection is not {} id)return;
   bool success=_deleteCollection?_history.DeleteCollection(id):_history.EditCollection(id,CollectionDraft,CollectionDraftIcon);
   if(success||!_history.Collections.Any(c=>c.Id==id))CancelCollectionChange.Execute(null);
   else{_collectionError=Label("CollectionNameConflict");Changed(nameof(CollectionError));}
  },()=>IsCollectionDialogOpen&&(_deleteCollection||!string.IsNullOrWhiteSpace(CollectionDraft)&&CollectionDraft.Trim().Length<=64));

  CancelEdit=new UiCommand(CloseEditor);
  OpenDetails=new UiCommand(()=>{
   CloseEditor();_detailsCard=LibrarySelected;
   if(_detailsCard?.Entry.Kind is "Text" or "Url" or "RichText"){
    _editingEntry=_detailsCard.Entry;EditText=_editingEntry.Text;
   }
   CancelPendingDelete();CollectionMenuOpen=false;Changed(nameof(IsEditing));Changed(nameof(CanEditText));Changed(nameof(DetailsCard));Changed(nameof(IsDetailsOpen));LoadDetails();
  },()=>LibrarySelected is not null&&!IsEditing);
  BeginEdit=new UiCommand(()=>OpenDetails.Execute(null),()=>CanEditText);
  CloseDetails=new UiCommand(CloseEditor);
  OpenCardDetails=new CardCommand(c=>{LibrarySelected=c;OpenDetails.Execute(null);});
  SaveEdit=new UiCommand(()=>{
   var original=_editingEntry;if(original is null)return;
   var result=_history.EditText(original,EditText);
   if(result==TextEditResult.Success){var updated=_history.Entries.FirstOrDefault(e=>e.Id==original.Id);if(updated is not null)TextEdited?.Invoke(original,updated);CloseEditor();return;}
   _editMessageKey="Edit"+result;Changed(nameof(EditMessage));
  },()=>IsEditing&&!string.IsNullOrWhiteSpace(EditText));
  SelectVisible=new UiCommand(()=>{foreach(var card in LibraryItems.Cast<HistoryCard>())card.IsMarked=true;},()=>!LibraryItems.IsEmpty);
  ClearMarked=new UiCommand(()=>{foreach(var card in _cards)card.IsMarked=false;},()=>MarkedCount>0);
  PinMarked=new UiCommand(()=>_history.SetPinned(_marked.ToArray(),true),()=>MarkedCount>0);
  UnpinMarked=new UiCommand(()=>_history.SetPinned(_marked.ToArray(),false),()=>MarkedCount>0);
  RequestDeleteMarked=new UiCommand(()=>{_pendingDelete=_cards.Where(c=>c.IsMarked&&!c.IsPinned).Select(c=>c.Id).ToArray();Changed(nameof(DeleteConfirmationVisible));},()=>_cards.Any(c=>c.IsMarked&&!c.IsPinned));
  CancelDeleteMarked=new UiCommand(CancelPendingDelete);
  ConfirmDeleteMarked=new UiCommand(()=>{var ids=_pendingDelete;CancelPendingDelete();_history.RemoveMany(ids);},()=>DeleteConfirmationVisible);
  CancelNewNote=new UiCommand(()=>{_isCreatingNote=false;_noteCollection=null;NewNoteText="";Changed(nameof(IsCreatingNote));});
  BeginNewNote=new UiCommand(()=>{
   Symbols.Close.Execute(null);CancelCollectionChange.Execute(null);CloseEditor();CollectionMenuOpen=false;CancelPendingDelete();
   _noteCollection=_scope is {IsCollection:true} scope?Guid.Parse(scope.Id):null;NewNoteText="";_isCreatingNote=true;Changed(nameof(IsCreatingNote));
  });
  CreateNote=new UiCommand(()=>{
   var result=_history.CreatePinnedNote(NewNoteText,_noteCollection,out var id);
   if(result!=TextEditResult.Success){_noteError="Edit"+result;Changed(nameof(NewNoteMessage));return;}
   _query="";_selectedKind="All";Changed(nameof(Query));Changed(nameof(SelectedKind));LibraryItems.Refresh();Items.Refresh();
   CancelNewNote.Execute(null);LibrarySelected=_cards.FirstOrDefault(x=>x.Id==id);Selected=LibrarySelected;RequestScrollToTop();
  },()=>IsCreatingNote&&!string.IsNullOrWhiteSpace(NewNoteText));
  _history.Changed+=HistoryChanged;_thumbnails.Ready+=Refresh;_fileSizes.Ready+=RefreshFileSizes;Refresh();
 }
 private void HistoryChanged(){if(_disposed)return;if(_dispatcher.CheckAccess())Refresh();else _dispatcher.BeginInvoke(()=>{if(!_disposed)Refresh();});}
 public void Refresh()
 {
  if(_disposed)return;
  var old=Selected?.Id;var libraryId=LibrarySelected?.Id;var current=_history.Entries;
  if(_editingEntry is not null&&!current.Any(x=>ReferenceEquals(x,_editingEntry)))CloseEditor();
  bool added=current.Any(x=>!_cards.Any(c=>c.Id==x.Id));

  var collectionNames=_history.Collections.ToDictionary(c=>c.Id,c=>c.Name);
  _cards.Clear();foreach(var entry in current)_cards.Add(new HistoryCard(entry,_thumbnails,MarkChanged,_fileSizes,collectionNames){IsMarked=_marked.Contains(entry.Id)});
  if(_detailsCard is not null){var previous=_detailsCard;var detailsId=_detailsCard.Id;_detailsCard=_cards.FirstOrDefault(x=>x.Id==detailsId);if(_detailsCard is null)HideDetails();else if(!ReferenceEquals(previous.Entry,_detailsCard.Entry)||previous.DisplayTime!=_detailsCard.DisplayTime)LoadDetails();Changed(nameof(DetailsCard));Changed(nameof(IsDetailsOpen));}
  _thumbnails.Retain(current.Select(x=>x.Id).ToHashSet());
  _fileSizes.Retain(current.Select(x=>x.Id).ToHashSet());
  if(added)_query="";
  RebuildScopes();
  Items.Refresh();LibraryItems.Refresh();
  LibrarySelected=added?null:_cards.FirstOrDefault(c=>c.Id==libraryId&&LibraryItems.Contains(c));
  Selected=added?null:_cards.FirstOrDefault(c=>c.Id==old&&Items.Contains(c));EnsureSelection();
  TrimMarks();
  RebuildMembership();Changed(nameof(CanAssignCollection));
  Changed(nameof(Query));Changed(nameof(IsEmpty));Changed(nameof(HasClearableItems));Changed(nameof(EditMessage));CommandManager.InvalidateRequerySuggested();
  if(added)RequestScrollToTop();
 }
 public void RequestScrollToTop()=>ScrollToTopRequested?.Invoke();
 private void EnsureSelection()
 {
  if(_librarySelected is null||!LibraryItems.Contains(_librarySelected))LibrarySelected=LibraryItems.Cast<HistoryCard>().FirstOrDefault();
  if(_libraryActive){Selected=LibrarySelected;return;}
  if(Selected is null||!Items.Contains(Selected))Selected=Items.Cast<HistoryCard>().FirstOrDefault();
 }
 public void ActivateLibrary(){_libraryActive=true;RefreshLibrary();Selected=LibrarySelected;}
 private string Label(string key)=>System.Windows.Application.Current.TryFindResource(key) as string??key;
 private bool MatchesLibrary(HistoryCard card)
 {
  if(!string.IsNullOrWhiteSpace(_query)&&!card.Entry.Text.Contains(_query,StringComparison.OrdinalIgnoreCase))return false;
  if(_selectedKind=="Image"){if(!card.HasVisualContent)return false;}
  else if(_selectedKind=="Text"){if(card.Entry.Kind is not ("Text" or "RichText"))return false;}
  else if(_selectedKind!="All"&&card.Entry.Kind!=_selectedKind)return false;
  string scope=_scope?.Id??"all";
  return scope switch {"all"=>true,"pinned"=>card.IsPinned,_=>Guid.TryParse(scope,out var id)&&card.Entry.CollectionIds.Contains(id)};
 }
 public bool CanAddEntryToCollection(Guid entryId,Guid collectionId)=>_history.Entries.Any(x=>x.Id==entryId)&&_history.Collections.Any(x=>x.Id==collectionId);
 public bool AddEntryToCollection(Guid entryId,Guid collectionId)
 {
  if(!CanAddEntryToCollection(entryId,collectionId))return false;
  _history.SetCollectionMembership(entryId,collectionId,true);
  if(!_history.Entries.Any(x=>x.Id==entryId&&x.CollectionIds.Contains(collectionId)))return false;
  if(_history.Collections.FirstOrDefault(x=>x.Id==collectionId) is {} collection)Status=string.Format(Label("CollectionDropAdded"),collection.Name);
  return true;
 }
 public bool MoveCollection(Guid collectionId,Guid targetId,bool after)=>_history.MoveCollection(collectionId,targetId,after);
 public bool MoveLibraryEntry(Guid entryId, Guid targetId, bool after)
 {
  var visible=LibraryItems.Cast<HistoryCard>().Select(card=>card.Id).ToHashSet();
  return visible.Contains(entryId)&&visible.Contains(targetId)&&_history.Move(entryId,targetId,after);
 }
 private void RefreshLibrary(){LibraryItems.Refresh();EnsureSelection();RebuildMembership();TrimMarks();Changed(nameof(LibraryItems));}
 private void MarkChanged(Guid id,bool marked)
 {
  if(marked)_marked.Add(id);else _marked.Remove(id);
  if(!_collectionMenuOpen)RebuildMembership();CancelPendingDelete();Changed(nameof(MarkedCount));Changed(nameof(CanAssignCollection));CommandManager.InvalidateRequerySuggested();
 }
 private void CancelPendingDelete(){_pendingDelete=[];Changed(nameof(DeleteConfirmationVisible));CommandManager.InvalidateRequerySuggested();}
 private void CloseEditor()
 {
  HideDetails();
  _editingEntry=null;_editText="";_editMessageKey="";
  Changed(nameof(IsEditing));Changed(nameof(CanEditText));Changed(nameof(EditText));Changed(nameof(EditMessage));
  CommandManager.InvalidateRequerySuggested();
 }
 private void HideDetails(){_detailsCancellation?.Cancel();_detailsCancellation?.Dispose();_detailsCancellation=null;_detailsCard=null;DetailProperties.Clear();DetailsLoading=false;Changed(nameof(DetailsLoading));Changed(nameof(DetailsCard));Changed(nameof(IsDetailsOpen));}
 private async void LoadDetails()
 {
  _detailsCancellation?.Cancel();_detailsCancellation?.Dispose();var source=new CancellationTokenSource();_detailsCancellation=source;
  var entry=_detailsCard?.Entry;if(entry is null)return;DetailProperties.Clear();DetailsLoading=true;Changed(nameof(DetailsLoading));
  try{
   var rows=await EntryDetails.LoadAsync(entry,source.Token);
   if(!_disposed&&!source.IsCancellationRequested&&ReferenceEquals(_detailsCard?.Entry,entry)){
    foreach(var row in rows)DetailProperties.Add(row with {Key=Label(row.Key)});
   }
  }catch(OperationCanceledException){}
  finally{if(ReferenceEquals(_detailsCancellation,source)){DetailsLoading=false;Changed(nameof(DetailsLoading));}}
 }
 private void TrimMarks()
 {
  var visible=LibraryItems.Cast<HistoryCard>().Select(x=>x.Id).ToHashSet();
  _marked.IntersectWith(visible);
  foreach(var card in _cards.Where(x=>x.IsMarked&&!visible.Contains(x.Id)))card.IsMarked=false;
  CancelPendingDelete();Changed(nameof(MarkedCount));CommandManager.InvalidateRequerySuggested();
 }
 private void RebuildScopes()
 {
  string old=_scope?.Id??"all";
  _rebuilding=true;
  try{
   LibraryScopes.Clear();
   LibraryScopes.Add(new("all",Label("AllItems")));LibraryScopes.Add(new("pinned",Label("Pinned")));
   foreach(var collection in _history.Collections)LibraryScopes.Add(new(collection.Id.ToString(),collection.Name,Label("CollectionsHeading"),collection.Icon));
   _scope=LibraryScopes.FirstOrDefault(x=>x.Id==old)??LibraryScopes[0];
   _kindChoices=new[]{new KindChoice("All",Label("AllTypes"))}.Concat(new[]{"Text","Url","Image","Files"}.Select(k=>new KindChoice(k,Label("Kind"+k)))).ToArray();
   Changed(nameof(SelectedLibraryScope));Changed(nameof(LibraryHeading));Changed(nameof(KindChoices));Changed(nameof(SelectedKind));
  }finally{_rebuilding=false;}
 }
 private void RebuildMembership()
 {
  CollectionChoices.Clear();var ids=_collectionMenuOpen?_collectionTargets:TargetIds();
  var entries=_history.Entries.Where(x=>ids.Contains(x.Id)).ToArray();
  if(entries.Length==0)return;
  foreach(var collection in _history.Collections){
   var id=collection.Id;int includedCount=entries.Count(x=>x.CollectionIds.Contains(id));
   bool? included=includedCount==entries.Length?true:includedCount==0?false:null;
   CollectionChoices.Add(new(id,collection.Name,included,value=>{
    _history.SetCollectionMembershipMany(ids,id,value);
    // The open menu retains its target snapshot so several collections can be chosen.
    // New operations after closing the menu use a fresh, empty bulk selection.
    ClearMarked.Execute(null);
   }));
  }
  Changed(nameof(CanAssignCollection));
 }
 public void ResetSearch(){Symbols.Close.Execute(null);CancelCollectionChange.Execute(null);CloseEditor();HideDetails();CollectionMenuOpen=false;_libraryActive=false;Query="";Selected=Items.Cast<HistoryCard>().FirstOrDefault();RequestScrollToTop();}
 public event PropertyChangedEventHandler? PropertyChanged;
 private void Changed([CallerMemberName]string? p=null)=>PropertyChanged?.Invoke(this,new(p));
 private void RefreshFileSizes(){foreach(var card in _cards)card.RefreshFileSize();}
 public void Dispose(){_disposed=true;_history.Changed-=HistoryChanged;_thumbnails.Ready-=Refresh;_fileSizes.Ready-=RefreshFileSizes;_fileSizes.Dispose();CloseEditor();_cards.Clear();_marked.Clear();_pendingDelete=[];LibrarySelected=null;Selected=null;_thumbnails.Clear();}
}




