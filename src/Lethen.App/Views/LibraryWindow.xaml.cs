using System.IO;
using System.Windows.Documents;
using Lethen.Windows;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using Lethen.App.ViewModels;
using Lethen.App.Services;
namespace Lethen.App.Views;
public partial class LibraryWindow : Window
{
    private readonly DragAutoScroll _historyAutoScroll;
    private readonly DragAutoScroll _collectionAutoScroll;
    private Point _collectionDragStart;
    private LibraryScopeChoice? _collectionDragScope;
    private Guid? _movingCollection;
    private ReorderIndicator? _collectionIndicator;
    private ReorderPreview? _collectionPreview;
    private const string CollectionReorderFormat="Lethen.Library.CollectionReorder";
    private Point _dragStart;
    private HistoryCard? _dragCard;
    private ReorderIndicator? _reorderIndicator;
    private bool _reorderDrag;
    private ReorderPreview? _reorderPreview;
    private Guid? _movingEntry;
    private const string ReorderFormat = "Lethen.Library.Reorder";
    private LibraryScopeChoice? _collectionActionScope;
    public void AnimateClear(IReadOnlySet<Guid> removed)=>Lethen.App.Services.ClearAnimation.Show(HistoryList,removed);
    public LibraryWindow()
    {
        InitializeComponent();
        _historyAutoScroll=new DragAutoScroll(HistoryList,point=>RefreshHistoryDragIndicator(point));
        _collectionAutoScroll=new DragAutoScroll(CollectionList,point=>RefreshCollectionDragIndicator(point));
        Closed+=(_,_)=>{_historyAutoScroll.Dispose();_collectionAutoScroll.Dispose();};
        IsVisibleChanged+=(_,_)=>{if(!IsVisible){_historyAutoScroll.Stop();_collectionAutoScroll.Stop();ClearEntryCollectionTarget();}};
        IsVisibleChanged+=(_,_)=>{if(!IsVisible&&DataContext is ShellViewModel model){CollectionActionsPopup.IsOpen=false;model.CancelNewNote.Execute(null);model.CancelCollectionChange.Execute(null);model.CancelEdit.Execute(null);model.CloseDetails.Execute(null);}};
        Activated+=(_,_)=>{if(DataContext is ShellViewModel model)model.ActivateLibrary();};
        PreviewKeyDown+=(_,e)=>
        {
            if(DataContext is not ShellViewModel vm)return;
            if(vm.IsCreatingNote){if(e.Key==Key.Escape){vm.CancelNewNote.Execute(null);e.Handled=true;}else if(e.Key==Key.Enter&&(Keyboard.Modifiers&ModifierKeys.Control)!=0){vm.CreateNote.Execute(null);e.Handled=true;}return;}
            if(vm.Symbols.IsOpen){if(e.Key==Key.Escape){vm.Symbols.Close.Execute(null);SearchBox.Focus();e.Handled=true;}else if(e.Key==Key.F&&(Keyboard.Modifiers&ModifierKeys.Control)!=0){SearchBox.Focus();e.Handled=true;}return;}
            bool control=(Keyboard.Modifiers&ModifierKeys.Control)!=0;
            if(vm.IsCollectionDialogOpen){
                if(e.Key==Key.Escape)vm.CancelCollectionChange.Execute(null);
                else if(e.Key==Key.Enter&&(control||CollectionRenameBox.IsKeyboardFocusWithin))vm.SaveCollectionChange.Execute(null);
                e.Handled=e.Key==Key.Escape||e.Key==Key.Enter&&(control||CollectionRenameBox.IsKeyboardFocusWithin);return;
            }
            if(vm.IsEditing){
                if(e.Key==Key.Escape){vm.CancelEdit.Execute(null);HistoryList.Focus();e.Handled=true;}
                else if(control&&e.Key==Key.Enter){vm.SaveEdit.Execute(null);if(!vm.IsEditing)HistoryList.Focus();e.Handled=true;}
                return;
            }
            if(vm.IsDetailsOpen){
                if(e.Key==Key.Escape){vm.CloseDetails.Execute(null);HistoryList.Focus();e.Handled=true;}
                return;
            }
            if(control&&e.Key==Key.F){SearchBox.Focus();e.Handled=true;}
            else if(NewCollectionBox.IsKeyboardFocusWithin&&e.Key==Key.Enter)
            {if(vm.CreateCollection.CanExecute(null))vm.CreateCollection.Execute(null);e.Handled=true;}
            else if(e.Key==Key.Escape&&vm.DeleteConfirmationVisible){vm.CancelDeleteMarked.Execute(null);e.Handled=true;}
            else if(HistoryList.IsKeyboardFocusWithin&&e.OriginalSource is DependencyObject source&&ViewInteraction.IsWithinButton(source))return;
            else if(HistoryList.IsKeyboardFocusWithin&&control&&e.Key==Key.A){vm.SelectVisible.Execute(null);e.Handled=true;}
            else if(HistoryList.IsKeyboardFocusWithin&&e.Key==Key.F2){vm.BeginEdit.Execute(null);FocusEditor();e.Handled=true;}
            else if(HistoryList.IsKeyboardFocusWithin&&e.Key==Key.Space){vm.OpenDetails.Execute(null);FocusDetails();e.Handled=true;}
            else if(HistoryList.IsKeyboardFocusWithin&&control&&e.Key==Key.C){vm.Copy.Execute(null);e.Handled=true;}
            else if(HistoryList.IsKeyboardFocusWithin&&e.Key==Key.Delete){if(vm.MarkedCount>0)vm.RequestDeleteMarked.Execute(null);else vm.Delete.Execute(null);e.Handled=true;}
            else if(HistoryList.IsKeyboardFocusWithin&&e.Key==Key.Enter){var command=control?vm.PastePlain:vm.OpenDetails;if(command.CanExecute(null))command.Execute(null);if(!control)FocusDetails();e.Handled=true;}
        };
    }
    private void CollectionList_MouseDown(object sender,MouseButtonEventArgs e)
    {
        _collectionDragScope=null;
        if(e.OriginalSource is not DependencyObject source || ViewInteraction.IsWithinButton(source))return;
        if(ItemsControl.ContainerFromElement(CollectionList,source) is not ListBoxItem {DataContext:LibraryScopeChoice {IsCollection:true} scope} row)return;
        for(DependencyObject? element=source;element is not null&&element!=row;element=element is System.Windows.Media.Visual visual?System.Windows.Media.VisualTreeHelper.GetParent(visual):null)
            if(element is FrameworkElement {Tag:"CollectionGrip"}){_collectionDragScope=scope;_collectionDragStart=e.GetPosition(CollectionList);break;}
    }
    private void CollectionList_MouseMove(object sender,MouseEventArgs e)
    {
        if(e.LeftButton!=MouseButtonState.Pressed||_collectionDragScope is not {} scope)return;
        var point=e.GetPosition(CollectionList);
        if(Math.Abs(point.X-_collectionDragStart.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(point.Y-_collectionDragStart.Y)<SystemParameters.MinimumVerticalDragDistance)return;
        _collectionDragScope=null;_movingCollection=Guid.Parse(scope.Id);
        var row=CollectionList.ItemContainerGenerator.ContainerFromItem(scope) as ListBoxItem;
        try
        {
            if(row is not null&&AdornerLayer.GetAdornerLayer(CollectionList) is {} layer){_collectionPreview=new ReorderPreview(CollectionList,row);layer.Add(_collectionPreview);_collectionPreview.MoveTo(point);row.Opacity=.5;}
            DragDrop.DoDragDrop(CollectionList,new DataObject(CollectionReorderFormat,scope.Id),DragDropEffects.Move);
        }
        finally
        {
            if(row is not null)row.Opacity=1;
            _movingCollection=null;_collectionAutoScroll.Stop();ClearCollectionIndicator();
            if(_collectionPreview is not null){AdornerLayer.GetAdornerLayer(CollectionList)?.Remove(_collectionPreview);_collectionPreview=null;}
        }
        e.Handled=true;
    }
    private ListBoxItem? _entryCollectionTarget;
    private void ClearEntryCollectionTarget()
    {
        if(_entryCollectionTarget is not null&&Equals(_entryCollectionTarget.Tag,"EntryCollectionTarget"))_entryCollectionTarget.ClearValue(FrameworkElement.TagProperty);
        _entryCollectionTarget=null;
    }
    private ListBoxItem? ShowEntryCollectionTarget(DependencyObject? source)
    {
        ClearEntryCollectionTarget();
        if(_movingEntry is not {} entryId||source is null||DataContext is not ShellViewModel model)return null;
        if(ItemsControl.ContainerFromElement(CollectionList,source) is not ListBoxItem {DataContext:LibraryScopeChoice {IsCollection:true} scope} row||!Guid.TryParse(scope.Id,out var collectionId)||!model.CanAddEntryToCollection(entryId,collectionId))return null;
        _entryCollectionTarget=row;row.SetCurrentValue(FrameworkElement.TagProperty,"EntryCollectionTarget");return row;
    }
    private ListBoxItem? CollectionTarget(DragEventArgs e)=>_movingCollection.HasValue&&e.Data.GetDataPresent(CollectionReorderFormat,false)&&e.OriginalSource is DependencyObject source
        ?ItemsControl.ContainerFromElement(CollectionList,source) as ListBoxItem:null;
    private void CollectionList_DragOver(object sender,DragEventArgs e)
    {
        if(e.Data.GetDataPresent(ReorderFormat,false))
        {
            _historyAutoScroll.Stop();ClearReorderIndicator();ClearCollectionIndicator();if(_reorderPreview is not null)_reorderPreview.Visibility=Visibility.Collapsed;
            var recordTarget=ShowEntryCollectionTarget(e.OriginalSource as DependencyObject);
            if(_movingEntry.HasValue)_collectionAutoScroll.Update(e.GetPosition(CollectionList));else _collectionAutoScroll.Stop();
            e.Effects=recordTarget is null?DragDropEffects.None:DragDropEffects.Copy;e.Handled=true;return;
        }
        if(!_movingCollection.HasValue){e.Effects=DragDropEffects.None;e.Handled=true;return;}
        var point=e.GetPosition(CollectionList);_collectionPreview?.MoveTo(point);_collectionAutoScroll.Update(point);
        if(CollectionTarget(e) is {DataContext:LibraryScopeChoice {IsCollection:true} target} row&&Guid.Parse(target.Id)!=_movingCollection)
        {
            e.Effects=DragDropEffects.Move;
            if(_collectionIndicator is null&&AdornerLayer.GetAdornerLayer(CollectionList) is {} layer){_collectionIndicator=new ReorderIndicator(CollectionList);layer.Add(_collectionIndicator);}
            _collectionIndicator?.ShowAt(row,e.GetPosition(row).Y>=row.ActualHeight/2);
        }
        else{e.Effects=DragDropEffects.None;ClearCollectionIndicator();}

        e.Handled=true;
    }
    private void RefreshCollectionDragIndicator(Point point)
    {
        if(_movingEntry.HasValue){ShowEntryCollectionTarget(CollectionList.InputHitTest(point) as DependencyObject);return;}
        _collectionPreview?.MoveTo(point);
        if(_movingCollection.HasValue&&CollectionList.InputHitTest(point) is DependencyObject hit&&ItemsControl.ContainerFromElement(CollectionList,hit) is ListBoxItem {DataContext:LibraryScopeChoice {IsCollection:true} target} row&&Guid.Parse(target.Id)!=_movingCollection)
        {
            if(_collectionIndicator is null&&AdornerLayer.GetAdornerLayer(CollectionList) is {} layer){_collectionIndicator=new ReorderIndicator(CollectionList);layer.Add(_collectionIndicator);}
            _collectionIndicator?.ShowAt(row,point.Y-row.TranslatePoint(new Point(),CollectionList).Y>=row.ActualHeight/2);
        }
        else ClearCollectionIndicator();
    }
    private void ClearCollectionIndicator()
    {
        if(_collectionIndicator is null)return;
        AdornerLayer.GetAdornerLayer(CollectionList)?.Remove(_collectionIndicator);_collectionIndicator=null;
    }
    private void CollectionList_DragLeave(object sender,DragEventArgs e)
    {if(!new Rect(CollectionList.RenderSize).Contains(e.GetPosition(CollectionList))){_collectionAutoScroll.Stop();ClearCollectionIndicator();ClearEntryCollectionTarget();}}
    private void CollectionList_Drop(object sender,DragEventArgs e)
    {
        if(e.Data.GetDataPresent(ReorderFormat,false))
        {
            _collectionAutoScroll.Stop();
            var recordRow=ShowEntryCollectionTarget(e.OriginalSource as DependencyObject);
            var scope=recordRow?.DataContext as LibraryScopeChoice;ClearEntryCollectionTarget();
            e.Effects=DragDropEffects.None;
            if(_movingEntry is {} entryId&&scope is not null&&Guid.TryParse(scope.Id,out var collectionId)&&DataContext is ShellViewModel recordModel&&recordModel.AddEntryToCollection(entryId,collectionId))e.Effects=DragDropEffects.Copy;
            e.Handled=true;return;
        }
        if(!_movingCollection.HasValue)return;
        _collectionAutoScroll.Stop();ClearCollectionIndicator();e.Effects=DragDropEffects.None;
        if(CollectionTarget(e) is {DataContext:LibraryScopeChoice {IsCollection:true} target} row&&DataContext is ShellViewModel model&&model.MoveCollection(_movingCollection.Value,Guid.Parse(target.Id),e.GetPosition(row).Y>=row.ActualHeight/2))e.Effects=DragDropEffects.Move;
        e.Handled=true;
    }
    private void NewNote_Click(object sender,RoutedEventArgs e)=>Dispatcher.BeginInvoke(()=>{if(DataContext is ShellViewModel {IsCreatingNote:true})NewNoteEditor.Focus();});
    private void Edit_Click(object sender,RoutedEventArgs e)=>FocusEditor();
    private void CollectionActions_Click(object sender,RoutedEventArgs e)
    {
        if(sender is not Button {DataContext:LibraryScopeChoice scope} button)return;
        _collectionActionScope=scope;CollectionActionsPopup.PlacementTarget=button;CollectionActionsPopup.IsOpen=true;Dispatcher.BeginInvoke(()=>{if(CollectionActionsPopup.IsOpen)CollectionRenameAction.Focus();});e.Handled=true;
    }
    private void CollectionActions_KeyDown(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.Escape)return;
        CollectionActionsPopup.IsOpen=false;(CollectionActionsPopup.PlacementTarget as UIElement)?.Focus();e.Handled=true;
    }
    private void RenameCollection_Click(object sender,RoutedEventArgs e)=>ManageCollection(false);
    private void DeleteCollection_Click(object sender,RoutedEventArgs e)=>ManageCollection(true);
    private void ManageCollection(bool delete)
    {
        CollectionActionsPopup.IsOpen=false;
        if(_collectionActionScope is {} scope&&DataContext is ShellViewModel vm){vm.ManageCollection(scope,delete);Dispatcher.BeginInvoke(()=>{if(!delete){CollectionRenameBox.Focus();CollectionRenameBox.SelectAll();}else CollectionDialogCancel.Focus();});}
        _collectionActionScope=null;
    }
    private void CollectionMenu_Click(object sender,RoutedEventArgs e){if(DataContext is ShellViewModel vm)vm.CollectionMenuOpen=!vm.CollectionMenuOpen;}
    private void CollectionPopup_KeyDown(object sender,KeyEventArgs e){if(e.Key==Key.Escape&&DataContext is ShellViewModel vm){vm.CollectionMenuOpen=false;CollectionMenuButton.Focus();e.Handled=true;}}
    private void Details_Click(object sender,RoutedEventArgs e)=>FocusDetails();
    private void FocusDetails()=>Dispatcher.BeginInvoke(()=>{if(DataContext is ShellViewModel {IsDetailsOpen:true} model){if(model.IsEditing)EditTextBox.Focus();else DetailsCloseButton.Focus();}});
    private void FocusEditor()=>Dispatcher.BeginInvoke(()=>{if(DataContext is ShellViewModel {IsEditing:true})EditTextBox.Focus();});
    private void Minimize_Click(object sender,RoutedEventArgs e)=>SystemCommands.MinimizeWindow(this);
    private void Maximize_Click(object sender,RoutedEventArgs e)
    {
        if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);else SystemCommands.MaximizeWindow(this);
    }
    private void CloseWindow_Click(object sender,RoutedEventArgs e)=>SystemCommands.CloseWindow(this);
    private void HistoryList_DoubleClick(object sender,MouseButtonEventArgs e)
    {
        if(e.OriginalSource is not DependencyObject source||ViewInteraction.IsWithinButton(source))return;
        if(ItemsControl.ContainerFromElement(HistoryList,source) is ListBoxItem {DataContext:HistoryCard card}&&DataContext is ShellViewModel vm)
        {vm.LibrarySelected=card;if(vm.OpenDetails.CanExecute(null))vm.OpenDetails.Execute(null);FocusDetails();e.Handled=true;}
    }
    private void HistoryList_MouseDown(object sender,MouseButtonEventArgs e)
    {
        _dragCard=null;_reorderDrag=false;
        if(DataContext is ShellViewModel vm)vm.CollectionMenuOpen=false;
        if(e.OriginalSource is not DependencyObject source||ViewInteraction.IsWithinButton(source))return;
        if(ItemsControl.ContainerFromElement(HistoryList,source) is ListBoxItem {DataContext:HistoryCard card})
        {
            _dragStart=e.GetPosition(HistoryList);_dragCard=card;
            for (DependencyObject? element=source; element!=null && element!=ItemsControl.ContainerFromElement(HistoryList,source);
                 element=element is System.Windows.Media.Visual visual ? System.Windows.Media.VisualTreeHelper.GetParent(visual) : null)
            {
                if (element is FrameworkElement { Tag: "ReorderGrip" }) { _reorderDrag=true;break; }
            }
        }
    }
    private void HistoryList_MouseMove(object sender,MouseEventArgs e)
    {
        if(e.LeftButton!=MouseButtonState.Pressed||_dragCard is null)return;
        var position=e.GetPosition(HistoryList);
        if(Math.Abs(position.X-_dragStart.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(position.Y-_dragStart.Y)<SystemParameters.MinimumVerticalDragDistance)return;
        var card=_dragCard;_dragCard=null;
        try
        {
            if (_reorderDrag)
            {
                _movingEntry=card.Id;
                try
                {
                    if(HistoryList.ItemContainerGenerator.ContainerFromItem(card) is ListBoxItem source&&AdornerLayer.GetAdornerLayer(HistoryList) is {} layer){_reorderPreview=new ReorderPreview(HistoryList,source);layer.Add(_reorderPreview);_reorderPreview.MoveTo(position);source.Opacity=.5;}
                    try{DragDrop.DoDragDrop(HistoryList,new DataObject(ReorderFormat,card.Id.ToString("D")),DragDropEffects.Move|DragDropEffects.Copy);}
                    finally{if(HistoryList.ItemContainerGenerator.ContainerFromItem(card) is ListBoxItem original)original.Opacity=1;}
                }
                finally { _movingEntry=null; _historyAutoScroll.Stop(); _collectionAutoScroll.Stop();ClearEntryCollectionTarget();ClearReorderIndicator(); if(_reorderPreview is not null){AdornerLayer.GetAdornerLayer(HistoryList)?.Remove(_reorderPreview);_reorderPreview=null;} }
            }
            else if(FileImagePreview.TryGetImageFiles(card.Entry,out var paths))
            {
                var data=new DataObject(DataFormats.FileDrop,paths);
                DragDrop.DoDragDrop(HistoryList,data,DragDropEffects.Copy);
            }
            else if(ImageDragSource.TryCreate(card.Entry,out var virtualImage) && virtualImage is not null)
                ImageDragSource.DoDragDrop(virtualImage);
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or NotSupportedException){}
        e.Handled=true;
    }
    private ListBoxItem? ReorderTarget(DragEventArgs e) =>
        _movingEntry.HasValue && e.Data.GetDataPresent(ReorderFormat, false) && e.OriginalSource is DependencyObject source
            ? ItemsControl.ContainerFromElement(HistoryList, source) as ListBoxItem
            : null;

    private void HistoryList_DragOver(object sender, DragEventArgs e)
    {
        if (!_movingEntry.HasValue) return;
        if(_reorderPreview is not null)_reorderPreview.Visibility=Visibility.Visible;
        _reorderPreview?.MoveTo(e.GetPosition(HistoryList));
        _historyAutoScroll.Update(e.GetPosition(HistoryList));
        if (ReorderTarget(e) is { DataContext: HistoryCard target } row && target.Id != _movingEntry)
        {
            e.Effects = DragDropEffects.Move;
            if (_reorderIndicator is null && AdornerLayer.GetAdornerLayer(HistoryList) is { } layer)
            {
                _reorderIndicator = new ReorderIndicator(HistoryList);
                layer.Add(_reorderIndicator);
            }
            _reorderIndicator?.ShowAt(row, e.GetPosition(row).Y >= row.ActualHeight / 2);
        }
        else { e.Effects = DragDropEffects.None; ClearReorderIndicator(); }
        e.Handled=true;
    }

    private void RefreshHistoryDragIndicator(Point point)
    {
        _reorderPreview?.MoveTo(point);
        if(_movingEntry.HasValue&&HistoryList.InputHitTest(point) is DependencyObject hit&&ItemsControl.ContainerFromElement(HistoryList,hit) is ListBoxItem {DataContext:HistoryCard target} row&&target.Id!=_movingEntry)
        {
            if(_reorderIndicator is null&&AdornerLayer.GetAdornerLayer(HistoryList) is {} layer){_reorderIndicator=new ReorderIndicator(HistoryList);layer.Add(_reorderIndicator);}
            _reorderIndicator?.ShowAt(row,point.Y-row.TranslatePoint(new Point(),HistoryList).Y>=row.ActualHeight/2);
        }
        else ClearReorderIndicator();
    }
    private void ClearReorderIndicator()
    {
        if (_reorderIndicator is null) return;
        AdornerLayer.GetAdornerLayer(HistoryList)?.Remove(_reorderIndicator);
        _reorderIndicator = null;
    }
    private void HistoryList_DragLeave(object sender, DragEventArgs e)
    {
        if (!new Rect(HistoryList.RenderSize).Contains(e.GetPosition(HistoryList))) {_historyAutoScroll.Stop();ClearReorderIndicator();if(_reorderPreview is not null)_reorderPreview.Visibility=Visibility.Collapsed;}
    }
    private void HistoryList_Drop(object sender, DragEventArgs e)
    {
        if (!_movingEntry.HasValue) return;
        _historyAutoScroll.Stop();ClearReorderIndicator();
        e.Effects=DragDropEffects.None;
        if (ReorderTarget(e) is { DataContext: HistoryCard target } row && DataContext is ShellViewModel model &&
            model.MoveLibraryEntry(_movingEntry.Value,target.Id,e.GetPosition(row).Y>=row.ActualHeight/2))
            e.Effects=DragDropEffects.Move;
        e.Handled=true;
    }
}






