using System.IO;
using System.Text;
using System.Windows;
using Lethen.App.Services;
using Lethen.App.ViewModels;
using Lethen.App.Views;
using Lethen.Core;
using Microsoft.Data.Sqlite;
namespace Lethen.App;
public partial class App
{
 // Explicit packaging diagnostic: no watcher, tray, instance signaling or user data files.
 private int VerifyPackage()
 {
  try{
   Text.Apply("ru");ThemeService.Apply(new AppSettings());
   using var db=new SqliteConnection("Data Source=:memory:");db.Open();
   using(var query=db.CreateCommand()){query.CommandText="SELECT 1";if(Convert.ToInt32(query.ExecuteScalar())!=1)return 2;}
   if(!File.Exists(Path.Combine(AppContext.BaseDirectory,"Assets","Tray.ico")))return 3;
   var emoji=LocalSymbolCatalog.Get("emoji");
   if(emoji.Count<1500||LocalSymbolCatalog.Get("symbols").Count<400||!LocalSymbolCatalog.Get("symbols").Any(x=>x.Value=="$"))return 6;
   foreach(var item in emoji){var resource=GetResourceStream(new Uri($"/Lethen;component/Assets/Emoji/{item.Id}.png",UriKind.Relative));if(resource is null)return 7;using var stream=resource.Stream;if(stream.Length<33)return 7;}
   using var history=new MemoryHistoryStore();history.Add(new(1,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("package verification\0")}}));
   using var vm=new ShellViewModel(history,()=>{},()=>{},()=>{},()=>{},()=>{},()=>{},()=>{},()=>{},()=>{});
   var quick=new QuickWindow{DataContext=vm,AllowClose=true};var library=new LibraryWindow{DataContext=vm};
   _=ScreenshotCursors.ClosedHand;
   if(TryFindResource("ShotIconUndo") is not System.Windows.Media.Geometry||TryFindResource("ShotIconRedo") is not System.Windows.Media.Geometry)return 8;
   byte[] sample=new byte[16];Array.Fill(sample,(byte)255);var image=System.Windows.Media.Imaging.BitmapSource.Create(2,2,96,96,System.Windows.Media.PixelFormats.Bgra32,null,sample,8);image.Freeze();
   var screenshot=new ScreenshotWindow(new ScreenshotDocument(image),Text,_=>Task.FromResult(false),_=>false,_=>Task.FromResult(false),_=>Task.CompletedTask,_=>Task.FromResult(false),()=>"");
   var update=new UpdateNoticeWindow(new ReleaseNotice(new Version(0,20,0),"https://github.com/DmitryHorizon/Lethen/releases/tag/v0.20.0","Synthetic package verification"),Text,ReleaseUpdates.InstalledVersion,()=>{},()=>true);
   foreach(var window in new Window[]{quick,library,screenshot,update}){
    if(window.Content is not FrameworkElement content)return 4;
    content.Measure(new Size(1080,720));content.Arrange(new Rect(0,0,1080,720));content.UpdateLayout();window.Close();
   }
   return 0;
  }catch(Exception error)when(error is not OutOfMemoryException){return 5;}
 }
}
