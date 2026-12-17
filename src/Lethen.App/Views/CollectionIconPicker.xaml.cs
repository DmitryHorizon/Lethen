using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Lethen.App.Services;

namespace Lethen.App.Views;

public sealed class CollectionIconTile(string id,string name,string keywords,string group):INotifyPropertyChanged
{
    public string Id{get;}=id;public string Name{get;}=name;public string Keywords{get;}=keywords;public string Group{get;}=group;
    private bool _selected;public bool IsSelected{get=>_selected;set{if(value==_selected)return;_selected=value;PropertyChanged?.Invoke(this,new(nameof(IsSelected)));}}
    public event PropertyChangedEventHandler? PropertyChanged;
}
public partial class CollectionIconPicker:UserControl
{
    public static readonly DependencyProperty IconProperty=DependencyProperty.Register(nameof(Icon),typeof(string),typeof(CollectionIconPicker),new FrameworkPropertyMetadata("folder",FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,Icon_Changed));
    public string Icon{get=>(string)GetValue(IconProperty);set=>SetValue(IconProperty,value);}
    private readonly List<CollectionIconTile> _icons=[];
    private readonly List<CollectionIconTile> _emoji=[];
    private readonly Dictionary<string,CollectionIconTile> _byId=[];
    private readonly DispatcherTimer _searchTimer=new(){Interval=TimeSpan.FromMilliseconds(100)};
    private CollectionIconTile? _selected;
    private bool _emojiMode;
    private string _group="faces";
    private bool _russian;
    public CollectionIconPicker()
    {
        InitializeComponent();BuildChoices();
        foreach(var group in new[]{"faces","people","nature","food","travel","activities","objects","signs","flags"})
        {
            var glyph=new System.Windows.Shapes.Path{Style=(Style)FindResource("VectorIcon")};
            glyph.SetResourceReference(System.Windows.Shapes.Path.DataProperty,"EmojiCategory_"+group);
            var button=new Button{Style=(Style)FindResource("IconButton"),Width=36,Height=32,Margin=new Thickness(0,0,4,0),Tag=group,ToolTip=Label("SymbolGroup_"+group),Content=glyph};
            System.Windows.Automation.AutomationProperties.SetName(button,(string)button.ToolTip);
            button.Click+=(_,_)=>{_group=(string)button.Tag;IconSearchBox.Clear();Refresh();};Categories.Children.Add(button);
        }
        _searchTimer.Tick+=(_,_)=>{_searchTimer.Stop();Refresh();};Unloaded+=(_,_)=>_searchTimer.Stop();
        Loaded+=(_,_)=>{UpdateSelection();Refresh();};IsVisibleChanged+=(_,_)=>{if(IsVisible)BeginEdit();};UpdateSelection();Refresh();
    }
    private void BeginEdit()
    {
        _emojiMode=Icon?.StartsWith("emoji:",StringComparison.Ordinal)==true;
        if(_emojiMode&&_byId.TryGetValue(Icon!,out var tile))_group=tile.Group;
        IconSearchBox.Clear();Refresh();
        if(_selected is not null&&Tiles.Items.Cast<IReadOnlyList<CollectionIconTile>>().FirstOrDefault(row=>row.Contains(_selected)) is {} selectedRow)Tiles.ScrollIntoView(selectedRow);
    }
    private void BuildChoices()
    {
        _russian=(Application.Current as App)?.Settings.Language!="en";_icons.Clear();_emoji.Clear();_byId.Clear();
        foreach(var entry in CollectionIconAssets.Builtins)_icons.Add(new(entry.Id,_russian?entry.Russian:entry.English,entry.Russian+" "+entry.English,""));
        foreach(var entry in LocalSymbolCatalog.Get("emoji"))
        {
            var words=(_russian?entry.Russian:entry.English).Split('|');
            _emoji.Add(new("emoji:"+entry.Id,(words.Length>1?words[1]:words[0]).Trim(),entry.Value+" "+entry.Russian+" "+entry.English,entry.Group=="gestures"?"people":entry.Group));
        }
        foreach(var tile in _icons.Concat(_emoji))_byId.Add(tile.Id,tile);
    }
    private string Label(string key)=>Application.Current.TryFindResource(key) as string??key;
    private static void Icon_Changed(DependencyObject owner,DependencyPropertyChangedEventArgs args)=>((CollectionIconPicker)owner).UpdateSelection();
    private void UpdateSelection(){if(_selected is not null)_selected.IsSelected=false;_byId.TryGetValue(Icon??"folder",out _selected);if(_selected is not null)_selected.IsSelected=true;}
    private void Icons_Click(object sender,RoutedEventArgs args){_emojiMode=false;IconSearchBox.Clear();Refresh();}
    private void Emoji_Click(object sender,RoutedEventArgs args){_emojiMode=true;IconSearchBox.Clear();Refresh();}
    private void Default_Click(object sender,RoutedEventArgs args)=>SetCurrentValue(IconProperty,"folder");
    private void Tile_Click(object sender,RoutedEventArgs args){if(sender is Button {DataContext:CollectionIconTile tile})SetCurrentValue(IconProperty,tile.Id);}
    private void Search_Changed(object sender,TextChangedEventArgs args){if(IconSearchBox is null)return;RefreshHint();_searchTimer.Stop();_searchTimer.Start();}
    private void Search_FocusChanged(object sender,KeyboardFocusChangedEventArgs args)=>RefreshHint();
    private void RefreshHint(){if(SearchHint is not null)SearchHint.Visibility=IconSearchBox.Text.Length==0&&!IconSearchBox.IsKeyboardFocusWithin?Visibility.Visible:Visibility.Collapsed;}
    private void Refresh()
    {
        if(Tiles is null)return;
        if(_russian!=((Application.Current as App)?.Settings.Language!="en")){BuildChoices();UpdateSelection();}
        IconsTab.SetResourceReference(BackgroundProperty,_emojiMode?"ControlFill":"AccentSoft");EmojiTab.SetResourceReference(BackgroundProperty,_emojiMode?"AccentSoft":"ControlFill");
        Categories.Visibility=_emojiMode?Visibility.Visible:Visibility.Collapsed;
        var query=IconSearchBox.Text.Trim();
        var visible=(_emojiMode?_emoji:_icons).Where(x=>query.Length>0?x.Keywords.Contains(query,StringComparison.OrdinalIgnoreCase):!_emojiMode||x.Group==_group).ToArray();
        Tiles.ItemsSource=visible.Chunk(8).Select(x=>(IReadOnlyList<CollectionIconTile>)x).ToArray();
        SmoothScrollBehavior.ScrollToStart(Tiles);
        CategoryName.Text=query.Length>0?Label("CollectionSearchResults"):_emojiMode?Label("SymbolGroup_"+_group):Label("CollectionIcons");
        foreach(Button button in Categories.Children){button.ToolTip=Label("SymbolGroup_"+button.Tag);System.Windows.Automation.AutomationProperties.SetName(button,(string)button.ToolTip);button.SetResourceReference(BackgroundProperty,query.Length==0&&Equals(button.Tag,_group)?"AccentSoft":"ControlFill");}
        EmptyMessage.Visibility=visible.Length==0?Visibility.Visible:Visibility.Collapsed;RefreshHint();
    }
}
