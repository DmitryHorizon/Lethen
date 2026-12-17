using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Lethen.App.Services;

namespace Lethen.App.Views;

internal sealed partial class ScreenshotWindow
{
    private readonly Func<CancellationToken,Task<BitmapSource?>>? _readImage;
    private readonly List<Control> _compositionControls=[];
    private Rect CanvasBounds=>new(0,0,_document.Width,_document.Height);
    private bool HasPendingComposition=>Viewport.CompositionBounds is {} bounds&&(Viewport.CompositionImage is not null||bounds!=CanvasBounds);
    private bool FinishPendingEdits()=>FinishShape(true)&&FinishComposition(true)&&FinishAnnotationEdits(true);

    private void BeginCanvasResize()
    {
        if(_busy||!FinishPendingEdits())return;
        Viewport.SetComposition(CanvasBounds);
        RefreshOptions();Viewport.Focus();
    }

    private void ShowCompositionOptions()
    {
        bool pasted=Viewport.CompositionImage is not null;
        bool cropping=Viewport.EditingCompositionCrop;
        var mode=new TextBlock
        {
            Text=S(cropping?"ShotPastedCrop":pasted?"ShotPastedImage":"ShotCanvasBounds"),
            FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,14,0)
        };
        AddOption(mode,0);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        void AddAction(Button button){actions.Children.Add(button);_compositionControls.Add(button);}
        if(pasted&&!cropping)AddAction(ActionButton("ShotCrop",null,BeginPastedCrop));
        AddAction(ActionButton(cropping?"ShotApplyCrop":"ShotDone",null,()=>FinishCompositionInteraction(true)));
        AddAction(ActionButton("Cancel",null,()=>FinishCompositionInteraction(false)));
        AddOption(actions,1);
        _hint.Text=S(cropping?"ShotPastedCropHint":pasted?"ShotPastedImageHint":"ShotCanvasBoundsHint");
        _hint.Style=(Style)FindResource("Caption");_hint.Margin=new Thickness(8,0,0,0);_hint.VerticalAlignment=VerticalAlignment.Center;
        AddOption(_hint,3);
        _undo.IsEnabled=true;_redo.IsEnabled=false;
    }

    private void BeginPastedCrop()
    {
        Viewport.BeginCompositionCrop();
        RefreshOptions();Viewport.Focus();
    }

    private void FinishCompositionInteraction(bool apply)
    {
        if(!Viewport.EditingCompositionCrop){FinishComposition(apply);return;}
        Viewport.EndCompositionCrop(apply);
        RefreshOptions();Viewport.Focus();
    }

    private bool FinishComposition(bool apply)
    {
        if(Viewport.CompositionBounds is not {} bounds)return true;
        bool changed=apply&&HasPendingComposition;
        if(changed)
        {
            bool committed=Viewport.CompositionImage is {} image
                ?_document.AddPastedImage(image,bounds,Viewport.CompositionCrop):_document.ResizeCanvas(bounds);
            if(!committed){_status.Text=S("ShotCompositionLimit");return false;}
        }
        Viewport.SetComposition(null);
        if(changed)Changed();else RefreshOptions();
        return true;
    }

    private void UndoEdit()
    {
        if(HasAnnotationDraft){FinishAnnotationEdits(false);return;}
        if(Viewport.HasShapeDraft){FinishShape(false);return;}
        if(Viewport.CompositionBounds is not null){FinishCompositionInteraction(false);return;}
        if(_document.CanUndo){_document.Undo();Changed();}
    }

    private void RedoEdit()
    {
        if(!HasAnnotationDraft&&Viewport.CompositionBounds is null&&!Viewport.HasShapeDraft&&_document.CanRedo){_document.Redo();Changed();}
    }

    private async Task PasteImageAsync()
    {
        if(_busy||!FinishPendingEdits())return;
        SetBusy(true);
        try
        {
            var image=_readImage is null?null:await _readImage(_lifetime.Token).WaitAsync(TimeSpan.FromSeconds(3),_lifetime.Token);
            if(_closed)return;
            if(image is null){_status.Text=S("ShotPasteUnavailable");return;}
            if(!CanRetainImage(image.PixelWidth,image.PixelHeight)){_status.Text=S("ShotCompositionLimit");return;}
            int width=image.PixelWidth,height=image.PixelHeight;
            var bounds=new Rect((int)Math.Floor((_document.Width-width)/2d),(int)Math.Floor((_document.Height-height)/2d),width,height);
            if(!ScreenshotDocument.ValidCanvasBounds(bounds)||!ScreenshotDocument.ValidCanvasBounds(Rect.Union(CanvasBounds,bounds)))
            {_status.Text=S("ShotCompositionLimit");return;}
            Viewport.SetComposition(bounds,image);_status.Text=S("ShotPastedImageHint");
        }
        catch(OperationCanceledException)when(_lifetime.IsCancellationRequested){}
        catch(Exception ex)when(ex is not OutOfMemoryException){if(!_closed)_status.Text=S("ShotPasteUnavailable");}
        finally{if(!_closed){SetBusy(false);Viewport.Focus();}}
    }
}
