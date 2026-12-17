using System.Windows;
using System.Windows.Threading;
using Lethen.App;
using Lethen.App.Views;

internal static partial class Program
{
 [STAThread] static int Main(string[] args)
 {
  var app=new App(enableClipboard:false); app.InitializeComponent(); int result=1; bool preview=args.Contains("--preview");
  app.Startup+=(_,_)=>app.Dispatcher.BeginInvoke(async ()=>
  {
   try {
    if(preview)
    {
      app.ApplySettings(app.Settings with {Theme="Dark",Language="ru"},out _);
      var path=System.IO.Path.Combine(AppContext.BaseDirectory,"synthetic-preview-"+Guid.NewGuid().ToString("N")+".png");
      var visual=new System.Windows.Media.DrawingVisual();
      using(var dc=visual.RenderOpen()){
        dc.DrawRectangle(System.Windows.Media.Brushes.SlateBlue,null,new Rect(0,0,1200,800));
        dc.DrawRoundedRectangle(System.Windows.Media.Brushes.LightSkyBlue,null,new Rect(100,120,1000,560),64,64);
        dc.DrawEllipse(System.Windows.Media.Brushes.White,null,new Point(600,400),130,130);
      }
      var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap(1200,800,96,96,System.Windows.Media.PixelFormats.Pbgra32);bmp.Render(visual);
      var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
      using(var file=new System.IO.FileStream(path,System.IO.FileMode.CreateNew))png.Save(file);
      var names=System.Text.Encoding.Unicode.GetBytes(path+"\0\0");var drop=new byte[20+names.Length];
      BitConverter.GetBytes(20).CopyTo(drop,0);BitConverter.GetBytes(1).CopyTo(drop,16);names.CopyTo(drop,20);
      app.History.Add(new Lethen.Core.ClipboardSnapshot(1,null,new Dictionary<string,byte[]>{{"CF_HDROP",drop}},path));
      app.History.Add(new Lethen.Core.ClipboardSnapshot(2,null,new Dictionary<string,byte[]>{{"UnicodeText",System.Text.Encoding.Unicode.GetBytes("Заметка для проверки компактных карточек\0")}}));
      app.History.CreateCollection("Работа");app.History.CreateCollection("Учёба");
      app.ShowLibrary();
      var close=new DispatcherTimer{Interval=TimeSpan.FromMinutes(10)};close.Tick+=(_,_)=>{close.Stop();app.Shutdown();};close.Start();
      result=0;return;
    }

    if(args.Contains("--acrylic-demo")){preview=true;StartAcrylicDemo(app);result=0;return;}
    if(args.Contains("--taskbar-icons-only")){await CheckTaskbarIcons(app);result=0;return;}
    if(args.Contains("--boot-history-only")){await CheckBootHistory(app);result=0;return;}
    if(args.Contains("--encrypted-history-only")){await CheckEncryptedHistory(app);result=0;return;}
    if(args.Contains("--release-ready-only")){await CheckReleaseReadiness(app);result=0;return;}
    if(args.Contains("--navigation-recovery-only")){await CheckNavigationRecovery(app);result=0;return;}
    if(args.Contains("--screenshot-polish-only")){await CheckScreenshotPolish(app);result=0;return;}
    if(args.Contains("--screenshot-tabs-only")){await CheckScreenshotTabs(app);result=0;return;}
    if(args.Contains("--screenshot-composition-only")){await CheckScreenshotComposition(app);result=0;return;}
    if(args.Contains("--screenshot-text-only")){await CheckScreenshotText(app);result=0;return;}
    if(args.Contains("--screenshot-steps-only")){await CheckScreenshotSteps(app);result=0;return;}
    if(args.Contains("--screenshot-pencil-only")){await CheckScreenshotPencil(app);result=0;return;}
    if(args.Contains("--screenshot-blur-only")){await CheckScreenshotBlur(app);result=0;return;}
    if(args.Contains("--screenshot-arrow-only")){await CheckScreenshotArrow(app);result=0;return;}
    if(args.Contains("--screenshot-save-only")){await CheckScreenshotSave(app);result=0;return;}
    if(args.Contains("--screenshot-focus-only")){await CheckScreenshotFocus(app);result=0;return;}
    if(args.Contains("--screenshot-shapes-only")){await CheckScreenshotShapes(app);result=0;return;}
    if(args.Contains("--single-key-shortcuts-only")){CheckSingleKeyShortcuts(app);result=0;return;}
    if(args.Contains("--matte-dialogs-only")){CheckMatteDialogs(app);result=0;return;}
    if(args.Contains("--screenshot-only")){await CheckScreenshot(app);result=0;return;}
    if(args.Contains("--ocr-download-only")){await CheckOcrDownload(app);result=0;return;}
    if(args.Contains("--ocr-pending-removal-only")){await CheckOcrPendingRemoval();result=0;return;}
    if(args.Contains("--ocr-flow-only")){await CheckOcrFlow(app);result=0;return;}
    if(args.Contains("--ocr-unicode-only")){await CheckOcrUnicode(app);result=0;return;}
    if(args.Contains("--ocr-probe")){await CheckOcr(app);result=0;return;}
    if(args.Contains("--session-perf")){await CheckSessionPerformance(app);result=0;return;}
    if(args.Contains("--notes-layout-only")){await CheckNotesLayout(app);result=0;return;}
    if(args.Contains("--collection-drop-only")){await CheckCollectionDrop(app);result=0;return;}
    if(args.Contains("--collection-editor-only")){await CheckCollectionEditor(app);result=0;return;}
    if(args.Contains("--drag-scroll-only")){await CheckDragScroll(app);result=0;return;}
    if(args.Contains("--voice-acrylic-probe")){await ProbeVoiceAcrylic(app);result=0;return;}
    if(args.Contains("--review181-only")){await CheckReview181(app);result=0;return;}
    if(args.Contains("--acrylic-only")){await CheckAcrylic(app);result=0;return;}
    if(args.Contains("--emoji-probe")){await CheckEmojiProbe(app);result=0;return;}
    if(args.Contains("--review172-only")){await CheckReview172(app);result=0;return;}
    if(args.Contains("--review171-only")){await CheckReview171(app);result=0;return;}
    if(args.Contains("--design17-only")){await CheckDesign17(app);result=0;return;}
    if(args.Contains("--revision16-only")){await CheckRevision16(app);result=0;return;}
    if(args.Contains("--feedback-only")){await CheckFeedback(app);result=0;return;}
    if(args.Contains("--rename-hotkey"))
    {
      preview=true;
      app.Windows.OfType<LibraryWindow>().Single().Hide();
      app.History.Add(new Lethen.Core.ClipboardSnapshot(999,null,new Dictionary<string,byte[]>{{"UnicodeText",System.Text.Encoding.Unicode.GetBytes("synthetic rename fixture\0")}}));
      if(!app.ApplySettings(app.Settings with { HotkeyModifiers=7,HotkeyKey=0x7A },out var problem)) throw new Exception(problem);
      Console.WriteLine("READY synthetic picker shortcut Ctrl+Alt+Shift+F11");
      var end=new DispatcherTimer{Interval=TimeSpan.FromMinutes(4)};
      end.Tick+=(_,_)=>{end.Stop();app.Shutdown();};end.Start();
      result=0;return;
    }
    if(args.Contains("--passive-only")){await CheckPassiveQuick(app);result=0;return;}
    if(args.Contains("--input-only")){await CheckPassiveQuick(app);await CheckVoiceReview(app);result=0;return;}
    if(args.Contains("--voice-only")){await CheckVoiceModule(app);result=0;return;}
    if(args.Contains("--settings-review-only")){await CheckSettingsRevision(app);result=0;return;}
    if(args.Contains("--voice-review-only")){await CheckVoiceReview(app);result=0;return;}
    if(args.Contains("--idle-baseline")){await PerformanceChecks.RunFreshIdle(app);result=0;return;}
    if(args.Contains("--performance")){await PerformanceChecks.Run(app);result=0;return;}
    if(args.Contains("--animation-only")){await CheckClearAnimation(app);result=0;return;}
    if(args.Contains("--persistence-only")){await CheckPersistence();await CheckPersistenceFailures();result=0;return;}
    if(args.Contains("--library-only")){await CheckLibraryWorkflows(app);result=0;return;}
    await CheckPassiveQuick(app);
    ExtraChecks(app);await CheckQuickGestures(app);
    app.ApplySettings(app.Settings with {SensitiveMode=Lethen.Core.SensitiveHistoryMode.Temporary,SensitiveHistorySeconds=5},out _);
    app.History.Add(new Lethen.Core.ClipboardSnapshot(91,null,new Dictionary<string,byte[]>{{"UnicodeText",System.Text.Encoding.Unicode.GetBytes("-----BEGIN PRIVATE KEY----- generated fake fixture\0")}}));
    var secret=app.History.Entries.Single();
    app.History.TogglePin(secret.Id);
    app.ApplySettings(app.Settings,out _);
    await Task.Delay(6200);
    if(app.History.Entries.Count!=1||!app.History.Entries.Single().IsPinned)throw new Exception("Pinned sensitive history must ignore expiry");
    app.History.TogglePin(secret.Id);await Task.Delay(40);
    if(app.History.Entries.Count!=0)throw new Exception("Expired sensitive entry survived unpinning");
    app.ApplySettings(app.Settings with {SensitiveMode=Lethen.Core.SensitiveHistoryMode.Skip},out _);
    Console.WriteLine("PASS pinned sensitive fixture ignores timer; unpinning applies original expiry");
    var vm=(Lethen.App.ViewModels.ShellViewModel)app.Windows.OfType<LibraryWindow>().Single().DataContext;
    app.History.Add(new Lethen.Core.ClipboardSnapshot(1,null,new Dictionary<string,byte[]>{{"UnicodeText",System.Text.Encoding.Unicode.GetBytes("synthetic needle\0")}}));
    app.History.Add(new Lethen.Core.ClipboardSnapshot(2,null,new Dictionary<string,byte[]>{{"UnicodeText",System.Text.Encoding.Unicode.GetBytes("synthetic other\0")}}));
    if(vm.Items.Cast<object>().Count()!=2) throw new Exception("History did not update UI projection");
    vm.Query="needle";
    if(vm.Items.Cast<object>().Count()!=1 || vm.Selected?.Entry.Text!="synthetic needle") throw new Exception("Search/selection failed");
    vm.Pin.Execute(null); app.ClearHistory();
    await Task.Delay(100);
    CheckPinVisual(app);
    if(app.History.Entries.Count!=1 || !app.History.Entries[0].IsPinned) throw new Exception("Clear did not preserve pin");
    vm.Pin.Execute(null);vm.Delete.Execute(null);
    if(app.History.Entries.Count!=0) throw new Exception("Delete did not update shared store");
    Console.WriteLine("PASS shared history projection, search, pin, clear and delete");
    app.ShowQuick(); await Task.Delay(300);
    var quick=app.Windows.OfType<QuickWindow>().Single();
    Console.WriteLine($"Quick: visible={quick.IsVisible}, active={quick.IsActive}, bounds={quick.Left},{quick.Top},{quick.Width},{quick.Height}");
    if(!quick.IsVisible) throw new Exception("Quick View is hidden after ShowQuick");
    var list=(System.Windows.Controls.ListBox)quick.FindName("HistoryList");
    for(int n=0;n<30;n++)app.History.Add(new Lethen.Core.ClipboardSnapshot((uint)(100+n),null,new Dictionary<string,byte[]>{{"UnicodeText",System.Text.Encoding.Unicode.GetBytes("synthetic scroll row "+n+"\0")}}));
    await Task.Delay(150);list.UpdateLayout();list.ScrollIntoView(list.Items[list.Items.Count-1]);await Task.Delay(100);
    quick.Hide();app.ShowQuick();await Task.Delay(150);
    var scroll=FindScroll(list);
    Console.WriteLine($"Scroll reopen: offset={scroll?.VerticalOffset}, extent={scroll?.ExtentHeight}, viewport={scroll?.ViewportHeight}, visible={quick.IsVisible}, active={quick.IsActive}");
    if(scroll is null||scroll.VerticalOffset>1)throw new Exception("Quick did not reset scroll on open");
    scroll.ScrollToEnd();await Task.Delay(100);
    app.History.Add(new Lethen.Core.ClipboardSnapshot(150,null,new Dictionary<string,byte[]>{{"UnicodeText",System.Text.Encoding.Unicode.GetBytes("synthetic newest row\0")}}));
    await Task.Delay(150);
    if(scroll.VerticalOffset>1)throw new Exception("Quick did not reset scroll on capture");
    CheckListViewport(list,scroll);
    list.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,-120){RoutedEvent=System.Windows.Input.Mouse.PreviewMouseWheelEvent});
    await Task.Delay(180);
    if(scroll.VerticalOffset<=0)throw new Exception("Pixel wheel scroll did not move");
    scroll.ScrollToVerticalOffset(0);await Task.Delay(80);
    app.History.Clear(true);Console.WriteLine("PASS Quick scroll resets, pixel wheel and separate scrollbar");
    quick.Hide(); app.ShowQuick(); await Task.Delay(100);
    if(!quick.IsVisible) throw new Exception("Quick View cannot reopen");
    app.ShowLibrary();
    if(quick.IsVisible) throw new Exception("Library did not hide Quick View");
    foreach(var language in new[]{"en","ru"}) foreach(var theme in new[]{"Light","Dark","System"}) {
     if(!app.ApplySettings(app.Settings with {Language=language,Theme=theme},out var error)) throw new Exception(error);
     if(app.Text["Settings"]!=(language=="ru"?"Настройки":"Settings")) throw new Exception("Localization mismatch");
     Console.WriteLine($"PASS apply {language}/{theme}");
    }
    var restored=new Lethen.Storage.PortableSettingsStore(app.PortableDirectory).Load();
    if(restored.Settings.Language!="ru" || restored.Settings.Theme!="System") throw new Exception("Saved settings mismatch");
    app.Windows.OfType<LibraryWindow>().Single().Close(); await Task.Delay(100);
    app.ShowQuick(); if(!quick.IsVisible) throw new Exception("Cannot open Quick View after Library close");
    Console.WriteLine("PASS settings reload and tray lifetime after Library close");
    result=0; Console.WriteLine("PASS application lifecycle, Quick View and live themes/localization");
   } catch(Exception ex){Console.WriteLine("FAIL "+ex);}
   finally {if(!preview)app.Shutdown();}
  },DispatcherPriority.ApplicationIdle);
  app.Run();if(app.History.Entries.Count!=0) return 1;return result;
 }
 private static async Task CheckQuickGestures(App app)
 {
  using var store=new Lethen.Core.MemoryHistoryStore();int pasted=0;
  using var vm=new Lethen.App.ViewModels.ShellViewModel(store,()=>{},()=>{},()=>{},()=>{},()=>{},()=>pasted++,()=>pasted++,()=>{},()=>store.Clear());
  store.Add(new(1,null,new Dictionary<string,byte[]>{{"UnicodeText",System.Text.Encoding.Unicode.GetBytes("synthetic quick click fixture\0")}}));
  store.Add(new(2,null,new Dictionary<string,byte[]>{{"UnicodeText",System.Text.Encoding.Unicode.GetBytes("synthetic second quick row\0")}}));
  var quick=new QuickWindow(false){DataContext=vm,AllowClose=true};quick.Show();await Task.Delay(80);quick.UpdateLayout();
  if(quick.Content is not System.Windows.Controls.Grid)throw new Exception("Quick still has duplicate outer border/rounding");
  var list=(System.Windows.Controls.ListBox)quick.FindName("HistoryList");
  var item=(System.Windows.Controls.ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(1);
  var text=Visuals<System.Windows.Controls.TextBlock>(item).First();
  // Exercise the preview mouse route from a template child. Raising
  // Control.MouseDoubleClick directly misses ListBoxItem's real mouse handling.
  // ClickCount is assigned internally by WPF's native input provider; supply it
  // here without moving the user's mouse or changing MouseDevice's click state.
  void PointerDown(System.Windows.UIElement source,int clicks,System.Windows.Input.MouseButton changed=System.Windows.Input.MouseButton.Left)
  {
   var input=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,changed){RoutedEvent=System.Windows.Input.Mouse.PreviewMouseDownEvent,Source=source};
   typeof(System.Windows.Input.MouseButtonEventArgs).GetProperty(nameof(System.Windows.Input.MouseButtonEventArgs.ClickCount))!.SetValue(input,clicks);
   source.RaiseEvent(input);
  }
  PointerDown(text,1);
  if(pasted!=0)throw new Exception("Quick single click must select without pasting");
  PointerDown(text,2);
  if(pasted!=1||vm.Selected?.Id!=((Lethen.App.ViewModels.HistoryCard)item.DataContext).Id)throw new Exception("Quick preview double click did not paste the clicked row exactly once");
  var button=Visuals<System.Windows.Controls.Button>(item).First();
  PointerDown(button,2);
  PointerDown(text,2,System.Windows.Input.MouseButton.Right);
  if(pasted!=1)throw new Exception("Double clicking a Quick action button pasted unexpectedly");
  var clear=(System.Windows.Controls.Button)quick.FindName("ClearAllButton");
  if(!clear.IsVisible)throw new Exception("Clear must be visible when unpinned entries exist");
  store.SetPinned(store.Entries.Select(x=>x.Id),true);await Task.Delay(30);quick.UpdateLayout();
  if(clear.Visibility!=Visibility.Collapsed||vm.Clear.CanExecute(null))throw new Exception("Clear is visible/enabled for pinned-only history");
  store.TogglePin(store.Entries[0].Id);await Task.Delay(30);
  if(!clear.IsVisible)throw new Exception("Clear did not reappear after unpinning");
  vm.Clear.Execute(null);await Task.Delay(30);
  if(clear.Visibility!=Visibility.Collapsed||store.Entries.Count!=1)throw new Exception("Clear should hide after only pinned entries remain");
  store.SetPinned(store.Entries.Select(x=>x.Id),false);store.Clear(true);await Task.Delay(30);
  if(clear.Visibility!=Visibility.Collapsed)throw new Exception("Clear is visible for empty history");
  store.Add(new(3,null,new Dictionary<string,byte[]>{{"UnicodeText",System.Text.Encoding.Unicode.GetBytes("new ordinary quick clear fixture\0")}}));await Task.Delay(30);
  if(!clear.IsVisible)throw new Exception("Clear did not reappear after a new capture");
  var group=store.CreateCollection("Quick bookmark");store.SetCollectionMembership(store.Entries.Single().Id,group.Id,true);await Task.Delay(30);
  if(clear.Visibility!=Visibility.Collapsed)throw new Exception("Clear must hide when only collection bookmarks remain");
  Console.WriteLine("PASS Clear visibility follows empty, pinned-only, unpinning and new capture states");
  quick.Activate(); // Keyboard navigation explicitly enters the picker.
  quick.Width=320;vm.Symbols.OpenEmoji.Execute(null);await Task.Delay(40);quick.UpdateLayout();
  var symbolPanel=(SymbolPanel)quick.FindName("LocalSymbolPanel");
  if(!symbolPanel.IsVisible||!Visuals<System.Windows.Controls.Image>(symbolPanel).Any(t=>t.IsVisible&&t.Source is not null))throw new Exception("Color emoji panel missing from Quick View");
  var rows=(System.Windows.Controls.ListBox)symbolPanel.FindName("SymbolItems");rows.UpdateLayout();
  int realized=Enumerable.Range(0,rows.Items.Count).Count(i=>rows.ItemContainerGenerator.ContainerFromIndex(i) is not null);
  if(rows.Items.Count<100||realized>=rows.Items.Count||realized>40)throw new Exception("Emoji rows are not virtualized");
  var emojiImage=Visuals<System.Windows.Controls.Image>(symbolPanel).First(t=>t.IsVisible&&t.Source is not null);
  var colorImage=new System.Windows.Media.Imaging.FormatConvertedBitmap((System.Windows.Media.Imaging.BitmapSource)emojiImage.Source,System.Windows.Media.PixelFormats.Bgra32,null,0);
  var pixels=new byte[colorImage.PixelWidth*colorImage.PixelHeight*4];colorImage.CopyPixels(pixels,colorImage.PixelWidth*4,0);
  if(!Enumerable.Range(0,pixels.Length/4).Any(i=>pixels[i*4+3]>0&&(pixels[i*4]!=pixels[i*4+1]||pixels[i*4+1]!=pixels[i*4+2])))throw new Exception("Emoji preview is monochrome");
  int quickColumns=symbolPanel.Columns;
  var widePanel=new SymbolPanel{DataContext=vm,Width=900,Height=400};widePanel.Measure(new Size(900,400));widePanel.Arrange(new Rect(0,0,900,400));widePanel.UpdateLayout();
  if(widePanel.Columns<=quickColumns||symbolPanel.Columns!=quickColumns||symbolPanel.Rows.Any(r=>r.Tiles.Count>quickColumns))throw new Exception("Different panel widths corrupted shared symbol row layout");
  widePanel.DataContext=null;
  var emojiTile=Visuals<System.Windows.Controls.Button>(symbolPanel).First(t=>t.Name=="TileSelectButton");if(emojiTile.ActualWidth>44||emojiTile.ActualHeight>44)throw new Exception("Emoji tile is not compact");
  emojiTile.Focus();int startIndex=vm.Symbols.Items.IndexOf((Lethen.App.ViewModels.SymbolTile)emojiTile.DataContext);
  for(int step=0;step<12;step++){
   var focused=(System.Windows.Controls.Button)System.Windows.Input.Keyboard.FocusedElement;
   focused.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(focused),Environment.TickCount,System.Windows.Input.Key.Down){RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent});
  }
  if(System.Windows.Input.Keyboard.FocusedElement is not System.Windows.Controls.Button {DataContext:Lethen.App.ViewModels.SymbolTile navigated}||vm.Symbols.Items.IndexOf(navigated)!=startIndex+symbolPanel.Columns*12)throw new Exception("Arrow navigation did not realize offscreen emoji rows");
  rows.ScrollIntoView(symbolPanel.Rows[0]);rows.UpdateLayout();
  var back=(System.Windows.Controls.Button)symbolPanel.FindName("HistoryReturnButton");if(!back.IsVisible||back.Content is not System.Windows.Shapes.Path)throw new Exception("Back arrow is missing");
  var search=(System.Windows.Controls.TextBox)quick.FindName("SearchBox");
  search.Text="Привет";quick.UpdateLayout();
  var caret=search.GetRectFromCharacterIndex(search.Text.Length-1,true);
  if(caret.IsEmpty||caret.Top<0||caret.Bottom>search.ActualHeight)
      throw new Exception("Quick search clips the text line");
  search.Clear();
  var emojiTab=Visuals<System.Windows.Controls.Button>(quick).Single(b=>ReferenceEquals(b.Command,vm.Symbols.OpenEmoji));
  double searchRight=search.TransformToAncestor(quick).Transform(new Point(search.ActualWidth,0)).X;
  double tabLeft=emojiTab.TransformToAncestor(quick).Transform(new Point()).X;
  if(search.ActualWidth<100||tabLeft-searchRight<6)throw new Exception("Quick search and module tabs have insufficient spacing at minimum width");
  emojiTab.ApplyTemplate();var underline=(FrameworkElement)emojiTab.Template.FindName("ActiveUnderline",emojiTab);
  if(underline.Visibility!=Visibility.Visible)throw new Exception("Active emoji tab lacks the Win-style underline");
  if(Visuals<System.Windows.Controls.Button>(quick).Where(b=>b.Style==app.Resources["ModuleTabButton"]).Any(b=>b.Content is not System.Windows.Shapes.Path))throw new Exception("Module tab still depends on a font glyph");
  if(Environment.GetEnvironmentVariable("LETHEN_ICON_REVIEW")=="1"&&quick.Content is FrameworkElement root){
   var preview=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth),(int)Math.Ceiling(root.ActualHeight),96,96,System.Windows.Media.PixelFormats.Pbgra32);preview.Render(root);
   var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(preview));
   var file=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Lethen-icon-review-"+Guid.NewGuid().ToString("N")+".png");using(var output=new System.IO.FileStream(file,System.IO.FileMode.CreateNew))encoder.Save(output);
   Console.WriteLine("Synthetic icon preview: "+file);
  }
  back.Command.Execute(null);await Task.Delay(30);if(symbolPanel.IsVisible||!list.IsVisible)throw new Exception("Back arrow did not restore history");
  vm.Symbols.OpenSymbols.Execute(null);vm.Query="$";await Task.Delay(30);
  if(!symbolPanel.IsVisible||vm.Symbols.Items.Count!=1)throw new Exception("Dollar symbol is missing from Quick View");
  Console.WriteLine("PASS compact color emoji, virtualized rows, Back arrow, symbols and search/tab spacing at minimum width");
  quick.Close();Console.WriteLine("PASS Quick preview input routing, clicked-row double paste callback, button/right-click isolation, Clear all and DWM-only outer shape (no native Clipboard paste)");
 }
 private static async Task CheckLibraryWorkflows(App app)
 {
  if(!app.ApplySettings(app.Settings with{HotkeyModifiers=7,HotkeyKey=0x86},out var setupError))throw new Exception(setupError);
  app.ShowLibrary();
  var library=app.Windows.OfType<LibraryWindow>().Single();
  var vm=(Lethen.App.ViewModels.ShellViewModel)library.DataContext;
  string original=new string('x',400)+" ordinary complete UI fixture";
  app.History.Add(new(11,null,new Dictionary<string,byte[]>{{"UnicodeText",System.Text.Encoding.Unicode.GetBytes(original+"\0")}}));
  var id=app.History.Entries.Single().Id;
  vm.OpenDetails.Execute(null);await Task.Delay(80);library.UpdateLayout();
  if(!Visuals<System.Windows.Controls.TextBox>(library).Any(x=>x.IsVisible&&x.Text==original))throw new Exception("Full detail text binding failed");
  var headerClose=(System.Windows.Controls.Button)library.FindName("DetailsCloseButton");
  if(headerClose.IsVisible || !Visuals<System.Windows.Controls.Button>(library)
      .Any(button=>button.IsVisible&&ReferenceEquals(button.Command,vm.SaveEdit)&&button.Style==app.Resources["PrimaryButton"]))
      throw new Exception("Text editor must use its bottom Save button");
  vm.BeginEdit.Execute(null);await Task.Delay(80);
  var editor=(System.Windows.Controls.TextBox)library.FindName("EditTextBox");
  if(!editor.IsVisible||editor.Text!=original||!vm.IsDetailsOpen)throw new Exception("Editor initial binding or modal switch failed");
  editor.Text="ordinary edited runtime text";await Task.Delay(80);
  if(vm.EditText!=editor.Text)throw new Exception("Editor did not update draft binding");
  vm.SaveEdit.Execute(null);await Task.Delay(80);
  if(vm.IsEditing||editor.IsVisible||app.History.Entries.Single().Id!=id||app.History.Entries.Single().Text!="ordinary edited runtime text")throw new Exception("Runtime editor save failed");
  var libraryList=(System.Windows.Controls.ListBox)library.FindName("HistoryList");library.UpdateLayout();
  var libraryItem=(System.Windows.Controls.ListBoxItem)libraryList.ItemContainerGenerator.ContainerFromIndex(0);
  libraryList.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,System.Windows.Input.MouseButton.Left){RoutedEvent=System.Windows.Controls.Control.MouseDoubleClickEvent,Source=libraryItem});
  if(!vm.IsDetailsOpen||!vm.IsEditing||!library.IsVisible)throw new Exception("Library double click must open combined properties/editor without hiding Library");
  vm.CloseDetails.Execute(null);
  library.UpdateLayout();
  var metadata=Visuals<System.Windows.Controls.TextBlock>(libraryItem).Single(x=>x.Text==vm.LibrarySelected!.Detail);
  var cardSurface=Visuals<System.Windows.Controls.Border>(libraryItem).Single(x=>x.Name=="RecordSurface");
  double metadataBottom=metadata.TransformToAncestor(cardSurface).Transform(new Point(0,metadata.ActualHeight)).Y;
  if(Math.Abs(cardSurface.ActualHeight-metadataBottom-cardSurface.Padding.Bottom-metadata.Margin.Bottom)>2)throw new Exception("Text card metadata is not aligned with the bottom inset");
  var scopes=Visuals<System.Windows.Controls.ListBox>(library).Single(x=>ReferenceEquals(x.ItemsSource,vm.GroupedScopes));
  scopes.UpdateLayout();var scopeItem=(System.Windows.Controls.ListBoxItem)scopes.ItemContainerGenerator.ContainerFromIndex(0);
  var beforeScope=scopeItem.RenderSize;scopes.SelectedIndex=0;scopeItem.Focus();library.UpdateLayout();
  if(scopeItem.RenderSize!=beforeScope)throw new Exception("Sidebar item changes dimensions on selection/focus");
  if(library.FindName("CollectionNavSearch") is not null)throw new Exception("Removed collection search remains visible");
  Console.WriteLine("PASS bottom-aligned text metadata, stable sidebar selection dimensions and removed collection search");
  var captionButtons=Visuals<System.Windows.Controls.Button>(library).Where(b=>b.Width==44&&b.Height==34).ToArray();
  foreach(var caption in captionButtons){caption.ApplyTemplate();if(Visuals<System.Windows.Controls.Border>(caption).First().CornerRadius!=new CornerRadius(0))throw new Exception("Caption button has rounded corners");}
  var closeCaption=(System.Windows.Controls.Button)library.FindName("WindowCloseButton");
  closeCaption.ApplyTemplate();var closeSurface=(System.Windows.Controls.Border)closeCaption.Template.FindName("CaptionSurface",closeCaption);
  if(closeCaption.Background is not System.Windows.Media.SolidColorBrush neutral||neutral.Color.A!=0||closeSurface.BorderThickness!=new Thickness(0))throw new Exception("Close is red at rest or caption has a hard border");
  var hoverKey=typeof(UIElement).GetFields(System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Where(f=>f.FieldType==typeof(DependencyPropertyKey)).Select(f=>(DependencyPropertyKey)f.GetValue(null)!).Single(k=>k.DependencyProperty==UIElement.IsMouseOverProperty);
  bool oldHover=closeCaption.IsMouseOver;
  try{closeCaption.SetValue(hoverKey,true);if(closeSurface.Background is not System.Windows.Media.SolidColorBrush red||red.Color!=System.Windows.Media.Color.FromRgb(232,17,35))throw new Exception("Close hover is not red");}finally{closeCaption.SetValue(hoverKey,oldHover);}
  var maximize=(System.Windows.Shapes.Path)library.FindName("WindowMaximizeGlyph");library.WindowState=WindowState.Maximized;library.UpdateLayout();
  if(!ReferenceEquals(maximize.Data,app.Resources["IconRestore"]))throw new Exception("Maximized window did not use the restore icon");
  library.WindowState=WindowState.Normal;library.UpdateLayout();
  if(!ReferenceEquals(maximize.Data,app.Resources["IconMaximize"]))throw new Exception("Normal window did not use the maximize icon");
  Console.WriteLine("PASS neutral caption controls, red Close hover, no hard border and maximize/restore state");
  foreach(var theme in new[]{"Dark","Light"}){
   app.ApplySettings(app.Settings with {Theme=theme},out _);vm.BeginEdit.Execute(null);await Task.Delay(60);
   var expected=(System.Windows.Media.SolidColorBrush)app.Resources["Ink"];
   if(editor.Foreground is not System.Windows.Media.SolidColorBrush actual||actual.Color!=expected.Color)throw new Exception("Editor lost themed text color");
   vm.CancelEdit.Execute(null);
  }
  vm.SelectVisible.Execute(null);vm.RequestDeleteMarked.Execute(null);await Task.Delay(50);
  if(!Visuals<System.Windows.Controls.Button>(library).Any(x=>x.IsVisible&&ReferenceEquals(x.Command,vm.ConfirmDeleteMarked)))throw new Exception("Bulk confirmation is hidden");
  vm.CancelDeleteMarked.Execute(null);vm.ClearMarked.Execute(null);
  var collection=app.History.CreateCollection("Runtime collection");
  vm.CollectionMenuOpen=true;await Task.Delay(60);library.UpdateLayout();
  if(!Visuals<System.Windows.Controls.CheckBox>(library).Any()&&vm.CollectionChoices.Count==0)throw new Exception("Collection menu choices unavailable");
  vm.CollectionChoices.Single(x=>x.Id==collection.Id).IsIncluded=true;
  if(!app.History.Entries.Single().CollectionIds.Contains(collection.Id))throw new Exception("Collection menu failed to assign entry");
  vm.CollectionMenuOpen=false;library.UpdateLayout();
  if(!Visuals<System.Windows.Controls.TextBlock>(libraryList).Any(x=>x.Text==collection.Name))throw new Exception("Collection badge missing from the card footer");
  vm.ManageCollection(vm.LibraryScopes.Single(x=>x.Id==collection.Id.ToString()),false);await Task.Delay(50);
  var rename=(System.Windows.Controls.TextBox)library.FindName("CollectionRenameBox");
  if(!rename.IsVisible||rename.Text!=collection.Name)throw new Exception("Rename collection modal binding failed");
  rename.Text="Renamed runtime collection";vm.SaveCollectionChange.Execute(null);await Task.Delay(50);
  if(vm.IsCollectionDialogOpen||!app.History.Collections.Any(c=>c.Id==collection.Id&&c.Name=="Renamed runtime collection"))throw new Exception("Collection rename save failed");
  Console.WriteLine("PASS live collection rename modal and save");
  var bitmap=System.Windows.Media.Imaging.BitmapSource.Create(640,400,96,96,System.Windows.Media.PixelFormats.Bgr32,null,new byte[640*400*4],640*4);
  var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
  using(var stream=new System.IO.MemoryStream()){png.Save(stream);app.History.Add(new(12,null,new Dictionary<string,byte[]>{{"PNG",stream.ToArray()}}));}
  vm.SelectedKind="Image";
  vm.OpenDetails.Execute(null);
  for(int i=0;i<30&&vm.DetailsCard?.Thumbnail is null;i++)await Task.Delay(50);
  library.UpdateLayout();
  if(vm.LibraryItems.Cast<object>().Count()!=1||vm.DetailsCard?.Thumbnail is not {} thumbnail||thumbnail.PixelWidth>320||thumbnail.PixelHeight>320)throw new Exception("Gallery detail thumbnail failed or exceeded decode limit");
  if(!Visuals<System.Windows.Controls.Image>(library).Any(x=>x.IsVisible&&x.Source is not null))throw new Exception("Gallery image binding is hidden");
  for(int i=0;i<30&&vm.DetailsLoading;i++)await Task.Delay(30);
  if(!vm.DetailProperties.Any(x=>x.Value=="640 × 400"))throw new Exception("Original image dimensions missing from properties");
  var settingsWindow=new SettingsWindow(app){Owner=library};settingsWindow.Show();Lethen.App.Services.ThemeService.ApplyWindow(settingsWindow);await Task.Delay(80);
  if(settingsWindow.WindowStyle!=WindowStyle.None)throw new Exception("Settings retained system caption");
  var settingsVm=(Lethen.App.ViewModels.SettingsViewModel)settingsWindow.DataContext;
  var shortcut=(System.Windows.Controls.Button)settingsWindow.FindName("ShortcutButton");
  shortcut.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));await Task.Delay(60);
  if(!((FrameworkElement)settingsWindow.FindName("HotkeyRecorderOverlay")).IsVisible)throw new Exception("Shortcut recorder not visible");
  var winToggle=(System.Windows.Controls.Primitives.ToggleButton)settingsWindow.FindName("RecordWin");winToggle.IsChecked=true;winToggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
  var cancelRecorder=Visuals<System.Windows.Controls.Button>(settingsWindow).First(x=>x.IsVisible&&Equals(x.Content,app.Text["Cancel"]));
  cancelRecorder.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));await Task.Delay(60);
  if(settingsVm.HotkeyModifiers!=app.Settings.HotkeyModifiers)throw new Exception("Cancelling shortcut recorder changed draft hotkey");
  settingsVm.ExcludedPaths="invalid relative path";settingsWindow.Close();
  if(!settingsWindow.IsVisible)throw new Exception("Invalid settings closed and lost validation feedback");
  settingsVm.ExcludedPaths="";settingsWindow.Close();await Task.Delay(60);
  if(settingsWindow.IsVisible)throw new Exception("Valid settings did not save on Close");
  app.History.Clear(true);await Task.Delay(60);
  if(vm.IsDetailsOpen)throw new Exception("Details retained removed image");
  vm.SelectedLibraryScope=vm.LibraryScopes.Single(s=>s.Id=="all");
  vm.Symbols.OpenSymbols.Execute(null);vm.Query="√";await Task.Delay(50);library.UpdateLayout();
  var localPanel=(SymbolPanel)library.FindName("LocalSymbolPanel");
  if(!localPanel.IsVisible||!Visuals<System.Windows.Controls.TextBlock>(localPanel).Any(t=>t.Text=="√"))throw new Exception("Local symbols panel/search did not render");
  var rootSymbol=vm.Symbols.Items.Single();library.Activate();
  var favorite=Visuals<System.Windows.Controls.Button>(localPanel).Single(b=>b.Name=="TileFavoriteButton");favorite.Focus();
  favorite.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));vm.Symbols.ToggleFavorite.Execute(rootSymbol);await Task.Delay(60);
  if(!ReferenceEquals(rootSymbol,vm.Symbols.Items.Single())||!ReferenceEquals(favorite,System.Windows.Input.Keyboard.FocusedElement))throw new Exception("Favorite change destroyed the focused symbol button");
  if(!Visuals<System.Windows.Controls.ComboBox>(localPanel).All(c=>!string.IsNullOrWhiteSpace(System.Windows.Automation.AutomationProperties.GetName(c)))||!System.Windows.Automation.AutomationProperties.GetName(favorite).Contains(rootSymbol.Name))throw new Exception("Symbol controls lack descriptive automation names");
  vm.Symbols.Select.Execute(rootSymbol);
  var symbolSettings=new Lethen.Storage.PortableSettingsStore(app.PortableDirectory).Load().Settings;
  if(!symbolSettings.SymbolFavoriteIds.Contains(rootSymbol.Entry.Id)||symbolSettings.SymbolRecentIds.FirstOrDefault()!=rootSymbol.Entry.Id)throw new Exception("Symbol preferences did not persist in the portable settings file");
  vm.Symbols.SelectedMode="favorites";favorite.Focus();favorite.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));vm.Symbols.ToggleFavorite.Execute(rootSymbol);await Task.Delay(80);
  if(vm.Symbols.Items.Count!=0||System.Windows.Input.Keyboard.FocusedElement is not System.Windows.Controls.Button {Name:"HistoryReturnButton"})throw new Exception("Empty favorites did not restore keyboard focus to History");
  vm.Symbols.Close.Execute(null);if(vm.Query.Length!=0)throw new Exception("Returning to history retained the symbol search query");
  Console.WriteLine("PASS live offline symbol panel and shared search binding");
  Console.WriteLine("PASS live Library details/editor/save/draft binding, bulk confirmation, Light/Dark text, gallery bounded thumbnail and expiry/removal release");
 }
 private static IEnumerable<T> Visuals<T>(DependencyObject root) where T:DependencyObject
 {
  if(root is T item)yield return item;
  for(int n=0;n<System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);n++)
   foreach(var child in Visuals<T>(System.Windows.Media.VisualTreeHelper.GetChild(root,n)))yield return child;
 }
 private static void CheckPinVisual(App app)
 {
  var library=app.Windows.OfType<LibraryWindow>().Single();library.UpdateLayout();
  var path=Visuals<System.Windows.Shapes.Path>(library).FirstOrDefault(x=>x.Name=="PinGlyph");
  var brush=path?.Fill as System.Windows.Media.SolidColorBrush;
  var expected=(System.Windows.Media.SolidColorBrush)app.Resources["PinnedInk"];
  if(brush is null||brush.Color!=expected.Color||brush.Color.A==0)throw new Exception("Pinned glyph is not visibly filled");
  Console.WriteLine("PASS pinned glyph uses a visible filled shape");
 }
 private static void CheckListViewport(System.Windows.Controls.ListBox list,System.Windows.Controls.ScrollViewer scroll)
 {
  list.UpdateLayout();
  if(System.Windows.Controls.VirtualizingPanel.GetScrollUnit(list)!=System.Windows.Controls.ScrollUnit.Pixel)throw new Exception("Scrolling is not pixel based");
  var bar=Visuals<System.Windows.Controls.Primitives.ScrollBar>(scroll).First(x=>x.Orientation==System.Windows.Controls.Orientation.Vertical);
  var container=(System.Windows.Controls.ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
  var right=container.TransformToAncestor(list).Transform(new Point(container.ActualWidth,0)).X;
  var left=bar.TransformToAncestor(list).Transform(new Point()).X;
  if(right>left-4)throw new Exception("Selection overlaps vertical scrollbar");
  var quick=Window.GetWindow(list);
  if(System.Windows.Shell.WindowChrome.GetWindowChrome(quick).CornerRadius!=new CornerRadius(0))throw new Exception("Duplicated custom corner geometry");
  Console.WriteLine("PASS scrollbar has separate space and outer rounding is DWM only");
 }

 private static async Task CheckClearAnimation(App app)
 {
  app.ShowLibrary();var library=app.Windows.OfType<LibraryWindow>().Single();
  var vm=(Lethen.App.ViewModels.ShellViewModel)library.DataContext;
  void Add(uint n,string text)=>app.History.Add(new Lethen.Core.ClipboardSnapshot(n,null,new Dictionary<string,byte[]>{{"UnicodeText",System.Text.Encoding.Unicode.GetBytes(text+"\0")}}));
  Add(810,"synthetic pinned row");var pinned=app.History.Entries[0];app.History.TogglePin(pinned.Id);
  Add(811,"synthetic collected row");var collected=app.History.Entries[0];var collection=app.History.CreateCollection("Animation fixture");app.History.SetCollectionMembership(collected.Id,collection.Id,true);
  Add(812,"synthetic removed row");var removed=app.History.Entries[0];
  await Task.Delay(100);var list=(System.Windows.Controls.ListBox)library.FindName("HistoryList");list.UpdateLayout();
  var ids=new HashSet<Guid>{removed.Id,pinned.Id,collected.Id};
  if(Lethen.App.Services.ClearAnimation.Show(list,ids,false)||Lethen.App.Services.ClearAnimation.IsRunning(list))throw new Exception("Reduced motion created a clear animation");
  if(!Lethen.App.Services.ClearAnimation.Show(list,ids,true)||!Lethen.App.Services.ClearAnimation.IsRunning(list))throw new Exception("Visible clear rows did not animate");
  app.ClearHistory();
  if(app.History.Entries.Count!=2||app.History.Entries.Any(x=>x.Id==removed.Id))throw new Exception("Animation delayed deletion or removed a protected row");
  Add(813,"synthetic new capture during animation");
  await Task.Delay(300);
  if(Lethen.App.Services.ClearAnimation.IsRunning(list)||app.History.Entries.Count!=3)throw new Exception("Animation retained snapshot or removed new capture");
  list.Visibility=Visibility.Collapsed;
  if(Lethen.App.Services.ClearAnimation.Show(list,new HashSet<Guid>{app.History.Entries[0].Id},true))throw new Exception("Hidden history animated");
  list.Visibility=Visibility.Visible;
  Console.WriteLine("PASS clear swipe, immediate deletion, pin/collection protection, new capture, reduced motion, hidden list and snapshot release");
 }

 private static void ExtraChecks(App app)
 {
  var work=new Rect(-1920,0,1920,1080);
  foreach(var cursor in new[]{new Point(-1910,10),new Point(-5,1075),new Point(-900,500)})
  {
   var bounds=Lethen.Windows.WindowPlacement.CalculateCursorBounds(work,cursor,new Size(380,520));
   if(!work.Contains(bounds))throw new Exception("Cursor placement escaped negative-origin monitor");
  }
  var marker=new Lethen.Core.ClipboardSnapshot(44,null,new Dictionary<string,byte[]>{{"UnicodeText",System.Text.Encoding.Unicode.GetBytes("ordinary deterministic record\0")}});
  app.History.Add(marker);var first=app.History.Entries[0];int index=app.History.Entries.ToList().FindIndex(x=>x.Id==first.Id);var time=first.LastSeenUtc;
  app.History.Add(marker);
  if(app.History.Entries.ToList().FindIndex(x=>x.Id==first.Id)!=index||first.LastSeenUtc<=time)throw new Exception("Copy time not refreshed");
  app.History.Remove(first.Id);
  var file=System.IO.Path.Combine(AppContext.BaseDirectory,"thumbnail-test-"+Guid.NewGuid().ToString("N")+".png");
  var bmp=System.Windows.Media.Imaging.BitmapSource.Create(1200,800,96,96,System.Windows.Media.PixelFormats.Bgr32,null,new byte[1200*800*4],1200*4);
  var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
  using(var output=new System.IO.FileStream(file,System.IO.FileMode.CreateNew))encoder.Save(output);
  var names=System.Text.Encoding.Unicode.GetBytes(file+"\0\0");var data=new byte[20+names.Length];
  BitConverter.GetBytes(20).CopyTo(data,0);BitConverter.GetBytes(1).CopyTo(data,16);names.CopyTo(data,20);
  app.History.Add(new Lethen.Core.ClipboardSnapshot(51,null,new Dictionary<string,byte[]>{{"CF_HDROP",data}},file));
  var fileEntry=app.History.Entries[0];
  var thumbnail=Lethen.App.Services.FileImagePreview.Load(fileEntry);
  if(thumbnail is null||thumbnail.PixelWidth>320||thumbnail.PixelHeight>320||fileEntry.ByteCount>1024)throw new Exception("Thumbnail bounds or reference-only storage failed");
  if(Lethen.App.Services.EntryDetails.ReadFileBytesAsync(fileEntry).GetAwaiter().GetResult()!=new System.IO.FileInfo(file).Length)throw new Exception("File card size must describe source file, not reference payload");
  if(!Lethen.App.Services.FileImagePreview.TryGetImageFiles(fileEntry,out var dragPaths)||dragPaths.Single()!=file)throw new Exception("File drag reference mismatch");
  app.History.Remove(fileEntry.Id);
  Console.WriteLine("PASS cursor placement, repeat copy, scaled file thumbnail and drag paths");
 }
 private static System.Windows.Controls.ScrollViewer? FindScroll(DependencyObject parent)
 {
  if(parent is System.Windows.Controls.ScrollViewer scroll)return scroll;
  for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);i++){var found=FindScroll(System.Windows.Media.VisualTreeHelper.GetChild(parent,i));if(found is not null)return found;}return null;
 }

}








