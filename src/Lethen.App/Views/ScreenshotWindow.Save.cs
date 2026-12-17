using System.IO;
using System.Windows;
using Microsoft.Win32;
using Lethen.App.Services;

namespace Lethen.App.Views;

internal sealed partial class ScreenshotWindow
{
    internal readonly record struct PngDestination(string Path,bool Replace);
    private readonly Func<string,PngDestination?>? _choosePngDestination;

    private PngDestination? ChoosePngDestination(string fileName)
    {
        var dialog=new SaveFileDialog
        {
            Title=S("ShotSaveAs"),
            FileName=fileName,
            Filter=S("ShotPngFilter"),
            DefaultExt=".png",
            AddExtension=true,
            OverwritePrompt=true,
            CheckPathExists=true
        };
        PngDestination? destination=null;
        dialog.FileOk+=(_,e)=>
        {
            if(!string.Equals(Path.GetExtension(dialog.FileName),".png",StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel=true;
                MessageBox.Show(this,S("ShotPngExtension"),S("ShotSaveAs"),MessageBoxButton.OK,MessageBoxImage.Information);
                return;
            }
            destination=new(dialog.FileName,File.Exists(dialog.FileName));
        };
        return dialog.ShowDialog(this)==true?destination:null;
    }

    private async Task SaveFileAsync()
    {
        if(_busy)return;
        var tab=_activeTab;
        SetBusy(true);
        try
        {
            var choose=_choosePngDestination??ChoosePngDestination;
            if(choose(tab.PngFileName) is not {} destination||_closed||!FinishPendingEdits())return;

            SetBusy(true);
            _previewCancellation?.Cancel();
            _status.Text=S("ShotPreparing");
            var token=_lifetime.Token;
            var bitmap=_full??await tab.Document.RenderAsync(0,null,token);
            token.ThrowIfCancellationRequested();
            _full=bitmap;
            Viewport.SetImage(bitmap,tab.Document.Width,tab.Document.Height);
            await StaRender.Run(()=>
            {
                ScreenshotDocument.SavePng(bitmap,destination.Path,destination.Replace,token);
                return true;
            },token);
            if(_closed)return;
            tab.MarkTransferred(savedToFile:true);
            _status.Text=S("ShotFileSaved");
        }
        catch(OperationCanceledException){}
        catch(Exception ex)when(ex is not OutOfMemoryException)
        {
            if(!_closed)_status.Text=S("ShotFileSaveFailed");
        }
        finally{if(!_closed)SetBusy(false);}
    }
}
