using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Lethen.App.Services;
using Localization=Lethen.App.Services.Localization;

namespace Lethen.App.Views;

internal sealed partial class ScreenshotWindow:Window
{
    private ScreenshotDocument _document=>_activeTab.Document;
    private readonly Localization _text;
    private readonly Func<byte[],Task<bool>> _external;
    internal ScreenshotCanvas Viewport {get;}=new();
    private readonly TextBlock _status=new(){TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.NoWrap},_zoom=new(),_mode=new(),_hint=new(){TextWrapping=TextWrapping.Wrap};
    private readonly WrapPanel _toolbar=new();
    private readonly Grid _options=new(){VerticalAlignment=VerticalAlignment.Center};
    private readonly List<Control> _editingControls=[];
    private readonly Button _undo,_redo,_mask,_marks,_focus,_textTool,_stepTool;
    private readonly CancellationTokenSource _lifetime=new();
    private CancellationTokenSource? _previewCancellation;
    private BitmapSource? _full;
    private Color _annotationColor=Colors.Crimson,_markerColor=Colors.Gold;
    private Color? _pencilColor;
    private double _thickness=3,_blur=8,_blurEdge=4,_pixels=20;
    private double _pencilThickness=3;
    private ScreenshotStroke _lineStroke,_frameStroke;
    private double _focusBlur=0,_focusSaturation=1,_focusBrightness=0;
    private double _focusEdge=4;
    private bool _busy,_closed,_settingOptions,_detailPending;
    private int _revision;
    internal ScreenshotTool SelectedTool=>_activeTab.Tool;
    private readonly Border _optionBorder;
    public ScreenshotWindow(ScreenshotDocument document,Localization text,Func<byte[],Task<bool>> copy,Func<byte[],bool> save,
        Func<byte[],Task<bool>> insert,Func<OcrPixels,Task> ocr,Func<byte[],Task<bool>> external,Func<string> externalName,
        Func<bool>? confirmDiscard=null,Func<CancellationToken,Task<BitmapSource?>>? readImage=null,
        Func<string,PngDestination?>? choosePngDestination=null)
    {
        _annotationColor=((SolidColorBrush)FindResource("Accent")).Color;_text=text;_external=external;_confirmDiscard=confirmDiscard;_readImage=readImage;_choosePngDestination=choosePngDestination;
        _activeTab=new ScreenshotTab(document,copy,save,insert,ocr);_tabs.Add(_activeTab);_full=document.Source;
        Title=S("ShotTitle");Width=1000;Height=720;MinWidth=780;MinHeight=500;ShowInTaskbar=true;WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.CanResize;
        WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=34,ResizeBorderThickness=new Thickness(5),GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0)});
        Lethen.Windows.WindowMaximization.Attach(this);
        var grid=new Grid{Margin=new Thickness(20,12,20,16)};
        foreach(var height in new[]{GridLength.Auto,GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto,GridLength.Auto})grid.RowDefinitions.Add(new(){Height=height});
        var root=new Grid();root.RowDefinitions.Add(new(){Height=new GridLength(34)});root.RowDefinitions.Add(new(){Height=GridLength.Auto});root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        root.Children.Add(CreateCaption());var tabs=CreateTabStrip();Grid.SetRow(tabs,1);root.Children.Add(tabs);Grid.SetRow(grid,2);root.Children.Add(grid);
        _mask=MenuButton("ShotMask","ShotIconPixels",[(ScreenshotTool.Black,"ShotBlack","ShotIconBlack"),(ScreenshotTool.Pixelate,"ShotPixel","ShotIconPixels"),(ScreenshotTool.Blur,"ShotBlur","ShotIconBlur")]);
        _marks=MenuButton("ShotMarks","ShotIconArrow",[(ScreenshotTool.Arrow,"ShotArrow","ShotIconArrow"),(ScreenshotTool.Frame,"ShotFrame","ShotIconFrame"),(ScreenshotTool.Line,"ShotLine","ShotIconLine"),(ScreenshotTool.Marker,"ShotMarker","ShotIconMarker"),(ScreenshotTool.Pencil,"ShotPencil","ShotIconPencil")]);
        _focus=ActionButton("ShotFocus","ShotIconFocus",()=>ChooseTool(ScreenshotTool.Focus));_toolbar.Children.Add(_mask);_toolbar.Children.Add(_marks);_toolbar.Children.Add(_focus);
        _textTool=ActionButton("ShotText","ShotIconType",()=>ChooseTool(ScreenshotTool.Text));_toolbar.Children.Add(_textTool);
        _stepTool=ActionButton("ShotStep","ShotIconSteps",()=>ChooseTool(ScreenshotTool.Step));_toolbar.Children.Add(_stepTool);
        _toolbar.Children.Add(ActionButton("ShotCanvasBounds","ShotIconCrop",BeginCanvasResize));
        _undo=ActionButton("ShotUndo","ShotIconUndo",UndoEdit);_redo=ActionButton("ShotRedo","ShotIconRedo",RedoEdit);_toolbar.Children.Add(_undo);_toolbar.Children.Add(_redo);
        foreach(var toolButton in new[]{_mask,_marks,_focus,_textTool,_stepTool}){toolButton.Style=(Style)FindResource("ScreenshotToolButton");toolButton.Height=40;}
        foreach(Button button in _toolbar.Children)button.Margin=new Thickness(0,0,ActionGap,ActionGap);
        Grid.SetRow(_toolbar,0);grid.Children.Add(_toolbar);
        foreach(var width in new[]{GridLength.Auto,GridLength.Auto,GridLength.Auto,new GridLength(1,GridUnitType.Star)})_options.ColumnDefinitions.Add(new(){Width=width});
        _optionBorder=new Border{Height=64,Padding=new Thickness(12,8,12,8),CornerRadius=new CornerRadius(12),Margin=new Thickness(0,0,0,10)};_optionBorder.SetResourceReference(Border.BackgroundProperty,"Surface");_optionBorder.Child=_options;Grid.SetRow(_optionBorder,1);grid.Children.Add(_optionBorder);
        var imageBorder=new Border{CornerRadius=new CornerRadius(12),BorderThickness=new Thickness(1),ClipToBounds=true};imageBorder.SetResourceReference(Border.BorderBrushProperty,"Border");imageBorder.Child=Viewport;
        // Border.CornerRadius does not clip its child: clip the actual drawing surface.
        Viewport.SizeChanged+=(_,_)=>Viewport.Clip=new RectangleGeometry(new Rect(Viewport.RenderSize),11,11);Grid.SetRow(imageBorder,2);grid.Children.Add(imageBorder);
        var info=new DockPanel{Margin=new Thickness(0,8,0,8)};var navigation=new StackPanel{Orientation=Orientation.Horizontal};
        var fit=ActionButton("ShotFit",null,()=>Viewport.Fit());var actual=ActionButton("ShotActual",null,()=>Viewport.ActualPixels());navigation.Children.Add(fit);navigation.Children.Add(actual);_zoom.VerticalAlignment=VerticalAlignment.Center;_zoom.Margin=new Thickness(10,0,0,0);navigation.Children.Add(_zoom);DockPanel.SetDock(navigation,Dock.Right);info.Children.Add(navigation);_status.Style=(Style)FindResource("Caption");_status.VerticalAlignment=VerticalAlignment.Center;info.Children.Add(_status);Grid.SetRow(info,3);grid.Children.Add(info);
        var footer=new Grid();footer.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});footer.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var left=new WrapPanel();var ocrButton=ActionButton("OcrTitle","ShotIconText",()=>ChooseTool(ScreenshotTool.Ocr));left.Children.Add(ocrButton);
        var externalButton=ActionButton("ShotExternal","ShotIconExternal",()=>_=ExportAsync("external"));externalButton.ToolTip=externalName();left.Children.Add(externalButton);footer.Children.Add(left);
        var right=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Bottom};right.Children.Add(ActionButton("ShotSaveAs",null,()=>_=SaveFileAsync()));right.Children.Add(ActionButton("CopyItem","IconCopy",()=>_=ExportAsync("copy")));var paste=ActionButton("VoiceInsert",null,()=>_=ExportAsync("insert"));paste.Style=(Style)FindResource("PrimaryButton");paste.Margin=new Thickness(0);right.Children.Add(paste);Grid.SetColumn(right,1);footer.Children.Add(right);Grid.SetRow(footer,4);grid.Children.Add(footer);
        Content=root;FocusManager.SetFocusedElement(this,Viewport);Viewport.SetImage(document.Source,document.Width,document.Height);Viewport.Committed+=Commit;Viewport.OcrSelected+=area=>_=RecognizeAreaAsync(area);Viewport.ViewChanged+=ViewChanged;
        Viewport.RectangleSelectionChanged+=()=>
        {
            _undo.IsEnabled=true;_redo.IsEnabled=false;
            if(SelectedTool!=ScreenshotTool.Frame)SchedulePreview();
        };
        Viewport.RectangleApplyRequested+=()=>FinishShape(true);
        Viewport.SegmentSelectionStarted+=()=>{_undo.IsEnabled=true;_redo.IsEnabled=false;};
        Viewport.SegmentApplyRequested+=()=>FinishShape(true);
        Viewport.AnnotationPressed+=(point,clicks)=>SelectedTool==ScreenshotTool.Step?BeginStepAt(point,clicks):BeginTextAt(point,clicks);
        Viewport.AnnotationDragged+=delta=>{if(SelectedTool==ScreenshotTool.Step)MoveStep(delta);else MoveText(delta);};
        PreviewKeyDown+=(_,e)=>
        {
            if(_busy)return;
            if(e.Key==Key.Escape){if(HasAnnotationDraft)FinishAnnotationEdits(false);else if(Viewport.CompositionBounds is not null)FinishCompositionInteraction(false);else if(Viewport.HasShapeDraft)FinishShape(false);else ChooseTool(ScreenshotTool.None);e.Handled=true;return;}
            if(HasAnnotationDraft&&e.Key==Key.Enter&&(Keyboard.Modifiers==ModifierKeys.Control||_stepNumberInput?.IsKeyboardFocusWithin==true))
            {if(FinishAnnotationEdits(true))Viewport.Focus();e.Handled=true;return;}
            if((e.Key!=Key.S||Keyboard.Modifiers!=ModifierKeys.Control)&&
                (_textInput?.IsKeyboardFocusWithin==true||_stepNumberInput?.IsKeyboardFocusWithin==true))return;
            if(e.Key==Key.Enter&&Viewport.CompositionBounds is not null&&e.OriginalSource==Viewport){FinishCompositionInteraction(true);e.Handled=true;return;}
            if(e.Key==Key.Enter&&Viewport.HasShapeDraft&&e.OriginalSource==Viewport){FinishShape(true);e.Handled=true;return;}
            if(HandleEditorShortcut(e.Key,Keyboard.Modifiers))e.Handled=true;
        };
        Closing+=(_,e)=>{if(!_closingApproved&&!ConfirmDiscard(_tabs))e.Cancel=true;};
        Closed+=(_,_)=>{_closed=true;_lifetime.Cancel();_previewCancellation?.Cancel();Viewport.CancelDraft();_full=null;};
        Loaded+=(_,_)=>Viewport.Fit();ChooseTool(ScreenshotTool.None);
    }
    private string S(string key)=>_text[key];
    internal void ChooseTool(ScreenshotTool tool)
    {
        if(_busy||!FinishPendingEdits())return;Viewport.CancelDraft();_activeTab.Tool=tool;RefreshOptions();UpdateTemplate();
        ShowToolStatus();
    }
    private Color ToolColor=>SelectedTool switch
    {
        ScreenshotTool.Marker=>_markerColor,
        ScreenshotTool.Pencil=>_pencilColor??_annotationColor,
        _=>_annotationColor
    };
    private void UpdateTemplate()
    {
        Viewport.Template=new ScreenshotEdit(SelectedTool,new(),new(),ToolColor,
            SelectedTool==ScreenshotTool.Marker?_thickness*6:SelectedTool==ScreenshotTool.Pencil?_pencilThickness:_thickness,
            SelectedTool==ScreenshotTool.Blur?_blur:_focusBlur,_focusSaturation,_focusBrightness,_pixels,
            BlurEdge:SelectedTool==ScreenshotTool.Focus?_focusEdge:_blurEdge,
            Stroke:SelectedTool==ScreenshotTool.Frame?_frameStroke:SelectedTool==ScreenshotTool.Line?_lineStroke:ScreenshotStroke.Solid);
        if(Viewport.SegmentPreview is not null||SelectedTool==ScreenshotTool.Frame&&Viewport.RectangleBounds is not null)
            Viewport.InvalidateVisual();
    }

    private void UpdateMaskTemplate()
    {
        UpdateTemplate();
        if(Viewport.RectangleBounds is not null)SchedulePreview();
    }

    private bool FinishShape(bool apply)
    {
        if((Viewport.SegmentPreview??Viewport.RectanglePreview) is not {} edit)return true;
        bool maskPreview=Viewport.RectangleBounds is not null&&edit.Tool!=ScreenshotTool.Frame;
        if(apply&&!_document.Add(edit)){_status.Text=S("ShotEditLimit");return false;}
        Viewport.CancelDraft();
        if(apply)Changed();
        else{RefreshOptions();if(maskPreview)SchedulePreview();}
        return true;
    }
    private void RefreshOptions()
    {
        _settingOptions=true;_editingControls.RemoveAll(x=>_options.IsAncestorOf(x)||_compositionControls.Contains(x)||_textControls.Contains(x)||_stepControls.Contains(x));
        _compositionControls.Clear();_textControls.Clear();_stepControls.Clear();_textInput=null;_stepNumberInput=null;_options.Children.Clear();
        var selected=SelectedTool switch
        {
            ScreenshotTool.Black or ScreenshotTool.Pixelate or ScreenshotTool.Blur=>_mask,
            ScreenshotTool.Focus=>_focus,
            ScreenshotTool.Text=>_textTool,
            ScreenshotTool.Step=>_stepTool,
            ScreenshotTool.None or ScreenshotTool.Ocr=>null,
            _=>_marks
        };
        foreach(var button in new[]{_mask,_marks,_focus,_textTool,_stepTool})button.Tag=ReferenceEquals(button,selected);
        bool idle=SelectedTool==ScreenshotTool.None&&Viewport.CompositionBounds is null;
        _optionBorder.Visibility=idle?Visibility.Collapsed:Visibility.Visible;
        if(idle)
        {
            _settingOptions=false;
            _undo.IsEnabled=_document.CanUndo;
            _redo.IsEnabled=_document.CanRedo;
            return;
        }
        if(Viewport.CompositionBounds is not null){ShowCompositionOptions();_settingOptions=false;return;}
        if(_textDraft is not null){ShowTextOptions();_settingOptions=false;return;}
        if(_stepDraft is not null){ShowStepOptions();_settingOptions=false;return;}
        _mode.Text=S("Shot"+SelectedTool);_mode.FontWeight=FontWeights.SemiBold;_mode.Margin=new Thickness(0,0,18,0);_mode.VerticalAlignment=VerticalAlignment.Center;_mode.FontSize=14;_mode.LineHeight=double.NaN;_options.Children.Add(_mode);
        if(SelectedTool is ScreenshotTool.Arrow or ScreenshotTool.Frame or ScreenshotTool.Line or ScreenshotTool.Marker or ScreenshotTool.Pencil)
        {
            AddOption(SliderRow("ShotThickness",1,10,SelectedTool==ScreenshotTool.Pencil?_pencilThickness:_thickness,value=>
            {
                if(SelectedTool==ScreenshotTool.Pencil)_pencilThickness=value;else _thickness=value;
                UpdateTemplate();
            }),1);
            var actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)};
            actions.Children.Add(ActionButton("ShotColor",null,OpenColorPicker));
            if(SelectedTool is ScreenshotTool.Line or ScreenshotTool.Frame)actions.Children.Add(CreateStrokePicker());
            AddOption(actions,2);
        }
        else if(SelectedTool==ScreenshotTool.Blur)
        {
            AddOption(SliderRow("ShotBlurStrength",1,32,_blur,value=>{_blur=value;UpdateMaskTemplate();}),1);
            AddOption(SliderRow("ShotBlurEdge",2,10,_blurEdge,value=>{_blurEdge=value;UpdateMaskTemplate();},snap:true),2);
        }
        else if(SelectedTool==ScreenshotTool.Pixelate)AddOption(SliderRow("ShotPixelSize",4,80,_pixels,value=>{_pixels=value;UpdateMaskTemplate();}),1);
        else if(SelectedTool==ScreenshotTool.Focus)ShowFocusSettings();
        else if(SelectedTool==ScreenshotTool.Step)
        {
            AddOption(CreateStepFormatPicker(),1);
            var options=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            options.Children.Add(SliderRow("ShotTextSize",ScreenshotDocument.MinimumStepSize,ScreenshotDocument.MaximumStepSize,_stepSize,
                value=>_stepSize=(int)Math.Round(value),snap:true));
            options.Children.Add(ActionButton("ShotColor",null,OpenColorPicker));
            AddOption(options,2);
        }
        _hint.Text=S(SelectedTool switch
        {
            ScreenshotTool.Step=>"ShotStepHint",
            ScreenshotTool.Text=>"ShotTextHint",
            ScreenshotTool.Focus=>"ShotFocusHint",
            ScreenshotTool.Marker=>"ShotMarkerHint",
            ScreenshotTool.Arrow=>"ShotArrowHint",
            ScreenshotTool.Frame=>"ShotFrameHint",
            ScreenshotTool.Line=>"ShotLineHint",
            ScreenshotTool.Black or ScreenshotTool.Pixelate or ScreenshotTool.Blur=>"ShotMaskHint",
            ScreenshotTool.Ocr=>"ShotOcrHint",
            _=>"ShotDrawHint"
        });
        _hint.Style=(Style)FindResource("Caption");_hint.Margin=new Thickness(0);_hint.VerticalAlignment=VerticalAlignment.Center;
        // Center natural text boxes independently; a shared baseline shifts larger labels down.
        _hint.FontSize=12;_hint.LineHeight=double.NaN;_hint.MaxHeight=44;_hint.TextTrimming=TextTrimming.CharacterEllipsis;HoverTip(_hint,_hint.Text);
        if(SelectedTool!=ScreenshotTool.Focus)AddOption(_hint,3);
        _settingOptions=false;
        _undo.IsEnabled=_document.CanUndo||Viewport.HasShapeDraft;_redo.IsEnabled=_document.CanRedo&&!Viewport.HasShapeDraft;
    }
    private void AddOption(FrameworkElement child,int column){Grid.SetColumn(child,column);_options.Children.Add(child);}
    private FrameworkElement SliderRow(string key,double min,double max,double value,Action<double> changed,bool snap=false)
    {
        var row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,18,0)};var label=new TextBlock{Text=S(key),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};var number=new TextBlock{Text=$"{value:0}",MinWidth=24,VerticalAlignment=VerticalAlignment.Center};
        var slider=CreateEditorSlider(key,min,max,value);
        slider.Width=88;
        slider.IsSnapToTickEnabled=snap;
        slider.Margin=ActionMargin;
        slider.ValueChanged+=(_,e)=>{number.Text=$"{e.NewValue:0}";if(!_settingOptions)changed(e.NewValue);};
        row.Children.Add(label);row.Children.Add(slider);row.Children.Add(number);return row;
    }
    private void Commit(ScreenshotEdit edit)
    {
        if(_busy)return;
        if(!_document.Add(edit)){_status.Text=S("ShotEditLimit");return;}Changed();
    }
    private void Changed()
    {
        _revision++;_full=null;
        if(Viewport.ImageWidth!=_document.Width||Viewport.ImageHeight!=_document.Height)
        {
            _switchingTab=true;
            try{Viewport.SetImage(null,_document.Width,_document.Height);Viewport.Fit();}
            finally{_switchingTab=false;}
        }
        RefreshOptions();SchedulePreview();
    }
    private void ShowToolStatus()=>_status.Text=S(_invalidStepNumber?"ShotStepLabelInvalid":SelectedTool switch
    {
        ScreenshotTool.Step=>"ShotStepHint",
        ScreenshotTool.Text=>"ShotTextHint",
        ScreenshotTool.Focus=>"ShotFocusHint",
        ScreenshotTool.Ocr=>"ShotOcrHint",
        _=>"ShotNavigationHint"
    });
    private void ViewChanged()
    {
        _zoom.Text=$"{Viewport.ZoomPercent:0}%";
        if(!_switchingTab&&_document.CanUndo&&_full is null&&Viewport.ZoomPercent>=80&&!_detailPending&&!_busy)SchedulePreview();
    }
    private async void SchedulePreview()
    {
        _previewCancellation?.Cancel();
        var preview=TextPreview??StepPreview??(SelectedTool==ScreenshotTool.Frame?null:Viewport.RectanglePreview);
        if(preview is null&&(_full is not null||!_document.CanUndo)){
            _previewCancellation=null;_detailPending=false;_full??=_document.Source;Viewport.SetImage(_full,_document.Width,_document.Height);return;
        }
        var cancellation=CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);_previewCancellation=cancellation;int revision=_revision;_detailPending=true;
        try
        {
            await Task.Delay(140,cancellation.Token);int edge=Viewport.ZoomPercent>=80?0:1800;
            var bitmap=await _document.RenderAsync(edge,null,cancellation.Token,preview);cancellation.Token.ThrowIfCancellationRequested();if(_closed||revision!=_revision)return;
            if(edge==0&&preview is null)_full=bitmap;Viewport.SetImage(bitmap,_document.Width,_document.Height);
            ShowToolStatus();
        }
        catch(OperationCanceledException){}
        catch(Exception ex)when(ex is not OutOfMemoryException){if(!_closed)_status.Text=S("ShotRenderFailed");}
        finally{if(ReferenceEquals(_previewCancellation,cancellation)){_previewCancellation=null;_detailPending=false;}cancellation.Dispose();}
    }
    private void SetBusy(bool busy)
    {
        _busy=busy;Viewport.IsEnabled=!busy;_options.IsEnabled=!busy;
        foreach(var control in _editingControls)control.IsEnabled=!busy;
        if(!busy)
        {
            RefreshOptions();
            if(_queuedTab is {} next){_queuedTab=null;ActivateTab(next);}
        }
    }
    private async Task ExportAsync(string action)
    {
        if(_busy||!FinishPendingEdits())return;var tab=_activeTab;SetBusy(true);byte[]? png=null;bool closeAfterInsert=false;
        try
        {
            _status.Text=S("ShotPreparing");var bitmap=_full??await _document.RenderAsync(0,null,_lifetime.Token);_lifetime.Token.ThrowIfCancellationRequested();_full=bitmap;
            png=await StaRender.Run(()=>ScreenshotDocument.EncodePng(bitmap,action=="external"?128_000_000:Lethen.Windows.ClipboardPayloadValidator.MaximumBytes),_lifetime.Token);if(_closed)return;
            bool ok=action switch{"copy"=>await tab.Copy(png),"insert"=>await tab.Insert(png),"external"=>await _external(png),_=>false};
            if(ok&&action is "copy" or "insert")tab.MarkTransferred();
            if(action=="copy"&&ok)
            {
                // Own Clipboard writes are excluded by the watcher: save the same final PNG explicitly.
                bool saved=tab.SaveToHistory(png);if(!_closed)_status.Text=S(saved?"ShotCopiedSaved":"ShotCopiedNotSaved");return;
            }
            if(_closed)return;_status.Text=S(ok?action=="external"?"ShotExternalOpened":"ShotInserted":"ShotActionFailed");closeAfterInsert=ok&&action=="insert";
        }
        catch(OperationCanceledException){}
        catch(Exception ex)when(ex is not OutOfMemoryException){if(!_closed)_status.Text=S(ex.Message=="ShotEncodedTooLarge"?"ShotEncodedTooLarge":"ShotActionFailed");}
        finally{if(png is not null)Array.Clear(png);if(!_closed){SetBusy(false);if(closeAfterInsert)CloseTab(tab);}}
    }
    internal async Task RecognizeAreaAsync(Rect area)
    {
        if(_busy)return;SetBusy(true);OcrPixels? image=null;
        try
        {
            if((long)Math.Ceiling(area.Width)*(long)Math.Ceiling(area.Height)>12_000_000)throw new InvalidDataException("OcrAreaTooLarge");
            _status.Text=S("ShotPreparing");var bitmap=await _document.RenderAsync(0,area,_lifetime.Token);image=ScreenshotDocument.ToOcrPixels(bitmap);if(_closed)return;
            await _activeTab.Ocr(image);if(!_closed)_status.Text=S("ShotNavigationHint");
        }
        catch(OperationCanceledException){}
        catch(Exception ex)when(ex is not OutOfMemoryException){if(!_closed)_status.Text=S(ex.Message is "OcrAreaTooLarge" or "OcrNotInstalled"?ex.Message:"ShotActionFailed");}
        finally{if(image is not null)Array.Clear(image.Rgb);if(!_closed)SetBusy(false);}
    }
}
