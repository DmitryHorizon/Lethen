using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Lethen.App.Services;
using Lethen.App.ViewModels;
namespace Lethen.App.Views;

public partial class QuickWindow : Window
{
    private ShellViewModel? _subscribed;
    private readonly QuickWindowInput _input;
    private readonly PassiveNavigation _navigation;
    public bool AllowClose { get; set; }
    public void AnimateClear(IReadOnlySet<Guid> removed)=>Lethen.App.Services.ClearAnimation.Show(HistoryList,removed);
    public QuickWindow(bool monitorOutsideClicks = true)
    {
        InitializeComponent();
        _input = new QuickWindowInput(this, SearchBox, monitorOutsideClicks);
        _navigation = new PassiveNavigation(this);
        PreviewKeyDown+=OnPreviewKeyDown;
        Deactivated+=(_,_)=> { if(IsVisible) Hide(); };
        Closing+=(_,e)=> { if(!AllowClose) { e.Cancel=true; Hide(); } };
        DataContextChanged+=(_,_)=>Subscribe();
        Closed+=(_,_)=> { Unsubscribe(); _input.Dispose(); _navigation.Dispose(); };
        IsVisibleChanged+=(_,_)=> { if(IsVisible) { Subscribe(); _=Dispatcher.BeginInvoke(()=> { ScrollToTop(); }); } };
    }
    private void Subscribe()
    {
        if(ReferenceEquals(_subscribed,DataContext))return;
        Unsubscribe();_subscribed=DataContext as ShellViewModel;
        if(_subscribed is not null)_subscribed.ScrollToTopRequested+=ScrollToTop;
    }
    private void Unsubscribe(){if(_subscribed is not null)_subscribed.ScrollToTopRequested-=ScrollToTop;_subscribed=null;}
    private void ScrollToTop()
    {
        if(!IsVisible||HistoryList.Items.Count==0)return;
        _=Dispatcher.BeginInvoke(()=> { if(HistoryList.Items.Count>0) { HistoryList.SelectedIndex=0; HistoryList.ScrollIntoView(HistoryList.Items[0]); Lethen.App.Services.SmoothScrollBehavior.ScrollToStart(HistoryList); } });
    }
    private void OnPreviewKeyDown(object sender,KeyEventArgs e)
    {
        if(DataContext is not ShellViewModel vm)return;
        if(vm.Symbols.IsOpen){if(e.Key==Key.Escape){vm.Symbols.Close.Execute(null);SearchBox.Focus();e.Handled=true;}else if(e.Key==Key.F&&(Keyboard.Modifiers&ModifierKeys.Control)!=0){SearchBox.Focus();e.Handled=true;}return;}
        bool control=(Keyboard.Modifiers&ModifierKeys.Control)!=0;
        if(e.Key==Key.Escape){Hide();e.Handled=true;return;}
        if(control&&e.Key==Key.F){SearchBox.Focus();e.Handled=true;return;}
        if(e.Key is Key.Down or Key.Up && SearchBox.IsKeyboardFocusWithin){HistoryList.Focus();if(HistoryList.SelectedIndex<0&&HistoryList.Items.Count>0)HistoryList.SelectedIndex=0;e.Handled=true;return;}
        if(e.OriginalSource is DependencyObject focused&&ViewInteraction.IsWithinButton(focused))return;
        if(e.Key==Key.Enter){var command=control?vm.PastePlain:vm.Paste;if(command.CanExecute(null))command.Execute(null);e.Handled=true;}
        else if(!SearchBox.IsKeyboardFocusWithin&&control&&e.Key==Key.C){vm.Copy.Execute(null);e.Handled=true;}
        else if(!SearchBox.IsKeyboardFocusWithin&&e.Key==Key.Delete){vm.Delete.Execute(null);e.Handled=true;}
    }
    private void HistoryList_PreviewMouseLeftButtonDown(object sender,MouseButtonEventArgs e)
    {
        // ListBoxItem consumes the normal mouse-down route. Inspect the preview
        // route before selection handling rather than relying on a regenerated
        // Control.MouseDoubleClick event at the ListBox.
        if(e.ChangedButton!=MouseButton.Left||e.OriginalSource is not DependencyObject source||ViewInteraction.IsWithinButton(source))return;
        if (!IsActive && e.ClickCount == 1 && ItemsControl.ContainerFromElement(HistoryList, source) is ListBoxItem { DataContext: HistoryCard selected } && DataContext is ShellViewModel model)
        { model.Selected = selected; e.Handled = true; return; }
        if (e.ClickCount != 2) return;
        if(ItemsControl.ContainerFromElement(HistoryList,source) is ListBoxItem {DataContext:HistoryCard card} && DataContext is ShellViewModel vm)
        { vm.Selected=card;if(vm.PasteCard.CanExecute(card)){vm.PasteCard.Execute(card);e.Handled=true;} }
    }
    private void Close_Click(object sender,RoutedEventArgs e)=>Hide();
}


