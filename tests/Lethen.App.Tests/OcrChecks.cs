using System.Globalization;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lethen.App;
using Lethen.App.Services;

internal static partial class Program
{
 private static async Task<OcrModule> PrepareOcr(App app,string? portableRoot=null)
 {
  string source=Environment.GetEnvironmentVariable("LETHEN_OCR_TEST_SOURCE")??throw new Exception("Explicit synthetic OCR fixture directory required");
  var module=new OcrModule(portableRoot??app.PortableDirectory);System.IO.Directory.CreateDirectory(module.DirectoryPath);
  foreach(var name in new[]{"leptonica-1.87.0.dll","tesseract55.dll","rus.traineddata","eng.traineddata"})System.IO.File.Copy(System.IO.Path.Combine(source,name),System.IO.Path.Combine(module.DirectoryPath,name));
  using(var zip=System.IO.Compression.ZipFile.OpenRead(System.IO.Path.Combine(source,"..","ocr-tesseract-5.5.5.nupkg")))
  {
   foreach(var pair in new[]{("native-licenses/leptonica.txt","Leptonica-LICENSE.txt"),("native-licenses/tesseract.txt","Tesseract-LICENSE.txt"),("native-licenses/tesseract.txt","Models-LICENSE.txt")})
    using(var input=zip.GetEntry(pair.Item1)!.Open())using(var output=System.IO.File.Create(System.IO.Path.Combine(module.DirectoryPath,pair.Item2)))input.CopyTo(output);
  }
  var sources=(byte[])typeof(OcrModule).GetField("Sources",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;await System.IO.File.WriteAllBytesAsync(System.IO.Path.Combine(module.DirectoryPath,"Sources.txt"),sources);
  await module.VerifyAsync(CancellationToken.None);Console.WriteLine("PASS OCR module verifies pinned native libraries and both language models");
  return module;
 }
 private static async Task CheckOcr(App app)
 {
  var module=await PrepareOcr(app);
  var cases=new[]{
   ("Russian", "Проверка распознавания текста\nОткройте настройки библиотеки и сохраните заметку.\nВ коллекции осталось 42 записи.",new[]{"Проверка","настройки","42"}),
   ("English", "Text recognition example\nOpen library settings and save the note.\nThe collection contains 42 records.",new[]{"recognition","settings","42"}),
   ("Mixed", "Проект Lethen: release notes\nПроверьте настройки Windows и сохраните report.txt.\nVersion 2.5 — готово 42 записи, status: OK.\nEmail: test@example.com",new[]{"Проект","release","Windows","report.txt","42","test@example.com"})
  };
  foreach(var sample in cases)
  foreach(bool dark in new[]{false,true})
  {
   var pixels=RenderOcrFixture(sample.Item2,dark,24);var timer=System.Diagnostics.Stopwatch.StartNew();string result=await module.RecognizeAsync(pixels,CancellationToken.None);
   Console.WriteLine($"OCR_RESULT {sample.Item1} {(dark?"dark":"light")} {timer.Elapsed.TotalMilliseconds:F0}ms: {result.Replace("\n"," | ")}");
   if(sample.Item3.Any(word=>!result.Contains(word,StringComparison.OrdinalIgnoreCase)))throw new Exception("OCR fixture mismatch: "+sample.Item1);
  }
  foreach(bool dark in new[]{false,true})
  {
   string result=await module.RecognizeAsync(RenderOcrFixture(cases[2].Item2,dark,14),CancellationToken.None);Console.WriteLine($"OCR_SMALL_MIXED {(dark?"dark":"light")}: {result.Replace("\n"," | ")}");
   if(!result.Contains("Windows")||!result.Contains("Проверьте")||!result.Contains("report.txt"))throw new Exception("Small mixed OCR mismatch");
  }
  using(var during=new CancellationTokenSource())
  {
   var image=RenderOcrFixture(string.Join("\n",Enumerable.Repeat("Проверка mixed Windows language 42: cancellation test",8)),false,24);during.CancelAfter(60);
   try{await module.RecognizeAsync(image,during.Token);throw new Exception("In-flight cancellation ignored");}catch(OperationCanceledException){Console.WriteLine("PASS In-flight OCR cancellation stops the native session");}finally{Array.Clear(image.Rgb);}
  }
  using var cancellation=new CancellationTokenSource();cancellation.Cancel();
  try{await module.RecognizeAsync(RenderOcrFixture("Canceled fixture",false,24),cancellation.Token);throw new Exception("Canceled OCR ran");}catch(OperationCanceledException){Console.WriteLine("PASS Canceled OCR produces no result");}
  bool immediate=await module.RemoveAsync(CancellationToken.None);if(immediate||!module.IsRemovalPending||module.IsInstalled)throw new Exception("Loaded runtime removal must be deferred safely");Console.WriteLine("PASS Native runtime removal is safely deferred until restart");Console.WriteLine("OCR_REMOVAL_ROOT "+app.PortableDirectory);
 }
 private static async Task CheckOcrUnicode(App app)
 {
  string root=System.IO.Path.Combine(app.PortableDirectory,"Проверка OCR");System.IO.Directory.CreateDirectory(root);var module=await PrepareOcr(app,root);
  string result=await module.RecognizeAsync(RenderOcrFixture("Проверка Windows: mixed language 42",false,24),CancellationToken.None);
  if(!result.Contains("Проверка")||!result.Contains("Windows"))throw new Exception("Unicode module path failed");Console.WriteLine("PASS OCR works from a portable folder with Cyrillic characters and spaces");
 }
 private static OcrPixels RenderOcrFixture(string value,bool dark,int fontSize)
 {
  const int width=1500,height=300;var drawing=new DrawingVisual();
  using(var dc=drawing.RenderOpen())
  {
   dc.DrawRectangle(dark?new SolidColorBrush(Color.FromRgb(16,19,26)):Brushes.White,null,new Rect(0,0,width,height));
   var text=new FormattedText(value,CultureInfo.GetCultureInfo("ru-RU"),FlowDirection.LeftToRight,new Typeface("Segoe UI"),fontSize,dark?Brushes.White:Brushes.Black,1){MaxTextWidth=width-60};dc.DrawText(text,new Point(30,25));
  }
  var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bitmap.Render(drawing);var rgb=new FormatConvertedBitmap(bitmap,PixelFormats.Rgb24,null,0);byte[] bytes=new byte[width*height*3];rgb.CopyPixels(bytes,width*3,0);return new(width,height,bytes);
 }
}
