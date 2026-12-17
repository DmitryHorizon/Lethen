using System.Windows;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Lethen.App.ViewModels;
namespace Lethen.App.Views;
public partial class SymbolPanel:UserControl,INotifyPropertyChanged
{
 public ObservableCollection<SymbolRow> Rows{get;}=[];
 public int Columns{get;private set;}=6;
 private SymbolsViewModel? _model;
 public event PropertyChangedEventHandler? PropertyChanged;
 public SymbolPanel()
 {
  InitializeComponent();SizeChanged+=(_,_)=>UpdateColumns();
  DataContextChanged+=(_,_)=>Subscribe();Loaded+=(_,_)=>Subscribe();Unloaded+=(_,_)=>{if(_model is not null)_model.PropertyChanged-=ModelChanged;_model=null;Rows.Clear();};
  IsVisibleChanged+=(_,_)=>{if(IsVisible)Dispatcher.BeginInvoke(UpdateColumns);};
 }
 private void Subscribe(){if(ReferenceEquals(_model,DataContext))return;if(_model is not null)_model.PropertyChanged-=ModelChanged;_model=DataContext as SymbolsViewModel;if(_model is not null)_model.PropertyChanged+=ModelChanged;RebuildRows();}
 private void ModelChanged(object? sender,PropertyChangedEventArgs e){if(e.PropertyName is nameof(SymbolsViewModel.Items) or nameof(SymbolsViewModel.IsOpen))RebuildRows();}
 private void UpdateColumns()
 {
  if(ActualWidth<=0)return;int columns=Math.Clamp((int)((ActualWidth-18)/48),4,20);
  if(Columns==columns)return;Columns=columns;PropertyChanged?.Invoke(this,new(nameof(Columns)));RebuildRows();
 }
 private void RebuildRows()
 {
  var items=_model?.Items;int count=items is null?0:(items.Count+Columns-1)/Columns;
  while(Rows.Count>count)Rows.RemoveAt(Rows.Count-1);
  for(int row=0;row<count;row++)
  {
   var tiles=items!.Skip(row*Columns).Take(Columns).ToArray();
   if(row>=Rows.Count)Rows.Add(new(tiles));else if(!Rows[row].Tiles.SequenceEqual(tiles))Rows[row]=new(tiles);
  }
 }
 private void Tile_Click(object sender,RoutedEventArgs e)
 {
  if(sender is not Button {DataContext:SymbolTile tile} button||DataContext is not SymbolsViewModel vm)return;
  int index=vm.Items.IndexOf(tile);string id=tile.Entry.Id;string name=button.Name;
  Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>
  {
   if(!IsVisible||Window.GetWindow(this)?.IsActive!=true||!vm.IsOpen)return;
   if(button.IsKeyboardFocused&&vm.Items.Any(x=>x.Entry.Id==id)&&IsInside(button))return;
   if(Keyboard.FocusedElement is DependencyObject focused&&IsInside(focused)&&!ReferenceEquals(focused,button)&&focused is Button or ComboBox or TextBox)return;
   int current=vm.Items.ToList().FindIndex(x=>x.Entry.Id==id);if(current<0)current=Math.Min(index,vm.Items.Count-1);
   FocusTile(current,name);
  }));
 }
 private void Tile_KeyDown(object sender,KeyEventArgs e)
 {
  if(sender is not Button {DataContext:SymbolTile tile} button||DataContext is not SymbolsViewModel vm)return;
  int delta=e.Key switch{Key.Left=>-1,Key.Right=>1,Key.Up=>-Columns,Key.Down=>Columns,_=>0};if(delta==0)return;
  FocusTile(Math.Clamp(vm.Items.IndexOf(tile)+delta,0,vm.Items.Count-1),button.Name);e.Handled=true;
 }
 private void FocusTile(int index,string name)
 {
  if(DataContext is not SymbolsViewModel vm)return;
  if(index<0||index>=vm.Items.Count){HistoryReturnButton.Focus();return;}
  var row=Rows[index/Columns];SymbolItems.ScrollIntoView(row);SymbolItems.UpdateLayout();
  if(SymbolItems.ItemContainerGenerator.ContainerFromItem(row) is DependencyObject container&&FindButton(container,name,vm.Items[index].Entry.Id) is {} target){target.Focus();target.BringIntoView();}
 }
 private bool IsInside(DependencyObject element)
 {
  for(DependencyObject? current=element;current is not null;current=VisualTreeHelper.GetParent(current))if(ReferenceEquals(current,this))return true;return false;
 }
 private static Button? FindButton(DependencyObject root,string name,string id)
 {
  if(root is Button {DataContext:SymbolTile tile} button&&button.Name==name&&tile.Entry.Id==id)return button;
  for(int index=0;index<VisualTreeHelper.GetChildrenCount(root);index++)if(FindButton(VisualTreeHelper.GetChild(root,index),name,id) is {} found)return found;return null;
 }
}
