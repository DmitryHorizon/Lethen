using Lethen.App;
using Lethen.App.Services;

internal static partial class Program
{
 private sealed class InlineOcrProgress(Action<double> report):IProgress<double>{public void Report(double value)=>report(value);}
 private static async Task CheckOcrDownload(App app)
 {
  void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
  var module=new OcrModule(app.PortableDirectory);
  using(var cancellation=new CancellationTokenSource())
  {
   cancellation.Cancel();try{await module.InstallAsync(null,cancellation.Token);throw new Exception("Canceled install ran");}catch(OperationCanceledException){}
   Check(!System.IO.Directory.Exists(module.DirectoryPath),"Cancel before download does not create module files");
  }
  using(var cancellation=new CancellationTokenSource())
  {
   try{await module.InstallAsync(new InlineOcrProgress(value=>{if(value>=.5)cancellation.Cancel();}),cancellation.Token);throw new Exception("Partial cancellation ignored");}catch(OperationCanceledException){}
   Check(module.HasFiles&&!module.IsInstalled&&!System.IO.Directory.EnumerateFiles(module.DirectoryPath,"*.download").Any(),"Cancel after runtime extraction keeps complete verified files and no partial downloads");
  }
  await module.InstallAsync(null,CancellationToken.None);await module.VerifyAsync(CancellationToken.None);Check(module.IsInstalled,"Download resumes with both language models and verified runtime");
  Check(System.IO.Directory.EnumerateFiles(module.DirectoryPath).Count()==8,"Installed OCR module contains only two native libraries, two models and license/source notices");
  string changed=System.IO.Path.Combine(module.DirectoryPath,"Sources.txt");await System.IO.File.AppendAllTextAsync(changed,"Synthetic changed fixture");
  try{await module.VerifyAsync(CancellationToken.None);throw new Exception("Changed module accepted");}catch(System.IO.InvalidDataException){Console.WriteLine("PASS Changed module files are rejected before recognition");}
  string unrelated=System.IO.Path.Combine(module.DirectoryPath,"unrelated-fixture.txt");await System.IO.File.WriteAllTextAsync(unrelated,"Keep this synthetic unrelated file");
  Check(await module.RemoveAsync(CancellationToken.None)&&!module.HasFiles&&System.IO.File.Exists(unrelated),"Explicit removal can remove damaged known module files while preserving unrelated files");
 }
 private static async Task CheckOcrPendingRemoval()
 {
  string root=Environment.GetEnvironmentVariable("LETHEN_OCR_TEST_REMOVE_ROOT")??throw new Exception("Explicit test removal directory required");
  if(!root.StartsWith(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Lethen-app-tests-"),StringComparison.OrdinalIgnoreCase))throw new Exception("Test removal must stay in an isolated test root");
  var module=new OcrModule(root);if(!module.IsRemovalPending)throw new Exception("No pending removal fixture");await OcrModule.FinishPendingRemovalAsync(root);
  if(module.HasFiles||module.IsRemovalPending)throw new Exception("Pending removal failed after the owning process exited");Console.WriteLine("PASS Restart finishes removal after the OCR runtime is unlocked");
 }
}
