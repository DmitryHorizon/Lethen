using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Lethen.App.Services;

namespace Lethen.App.Views;

internal sealed partial class ScreenshotWindow
{
    private readonly List<Control> _textControls=[];
    private ScreenshotText? _textDraft,_originalText;
    private ScreenshotDocument.TextPlacement? _textPlacement;
    private TextBox? _textInput;
    private Color? _textColor;
    private int _textSize=24;
    private bool _textBold,_textItalic;

    private ScreenshotEdit? TextPreview=>_textDraft is {} draft&&draft!=_originalText&&
        (_textPlacement is not null||!string.IsNullOrWhiteSpace(draft.Value))
        ?ScreenshotDocument.TextCommand(draft,_textPlacement?.Index??-1):null;

    internal bool BeginTextAt(Point point,int clickCount)
    {
        if(_busy||SelectedTool!=ScreenshotTool.Text)return false;
        if(_textDraft is not null&&TextDraftBounds() is {} current&&current.Contains(point))
        {
            if(clickCount>1){FocusTextInput();return false;}
            return true;
        }
        if(!FinishText(true))return false;
        foreach(var placement in _document.TextPlacements().Reverse())
        {
            if(!placement.Clip.Contains(point)||!ScreenshotDocument.MeasureText(placement.OnCanvas).Contains(point))continue;
            _textPlacement=placement;_originalText=_textDraft=placement.Text;
            RefreshOptions();UpdateTextPreview();
            if(clickCount>1){FocusTextInput();return false;}
            return true;
        }
        _textDraft=new ScreenshotText("",point,_textSize,_textColor??_annotationColor,_textBold,_textItalic);
        RefreshOptions();UpdateTextPreview();FocusTextInput();
        return false;
    }

    private void FocusTextInput()
    {
        var input=_textInput;
        if(input is null)return;
        Dispatcher.BeginInvoke(() =>
        {
            if(_closed||!ReferenceEquals(input,_textInput))return;
            input.Focus();input.CaretIndex=input.Text.Length;
        },DispatcherPriority.Input);
    }

    internal void MoveText(Vector delta)
    {
        if(_textDraft is not {} draft)return;
        var offset=_textPlacement?.Offset??new Vector();
        var limit=_textPlacement?.Clip??CanvasBounds;
        var position=draft.Position+offset+delta;
        position.X=Math.Clamp(position.X,limit.Left,Math.Max(limit.Left,limit.Right-1));
        position.Y=Math.Clamp(position.Y,limit.Top,Math.Max(limit.Top,limit.Bottom-1));
        _textDraft=draft with{Position=position-offset};
        UpdateTextPreview();
    }

    private Rect? TextDraftBounds()
    {
        if(_textDraft is not {} draft)return null;
        var shown=draft with{Position=draft.Position+(_textPlacement?.Offset??new Vector())};
        var bounds=string.IsNullOrWhiteSpace(shown.Value)?new Rect(shown.Position,new Size(8,Math.Max(8,shown.Size))):ScreenshotDocument.MeasureText(shown);
        bounds.Intersect(_textPlacement?.Clip??CanvasBounds);
        return bounds.IsEmpty?null:bounds;
    }

    private void UpdateTextPreview()
    {
        Viewport.SelectionOutline=TextDraftBounds();Viewport.InvalidateVisual();SchedulePreview();
    }

    private bool FinishText(bool apply)
    {
        if(_textDraft is not {} draft)return true;
        var command=apply?TextPreview:null;
        if(command is not null&&!_document.AddText(draft,command.AnnotationTarget)){_status.Text=S("ShotEditLimit");return false;}
        if(apply){_textColor=draft.Color;_textSize=draft.Size;_textBold=draft.Bold;_textItalic=draft.Italic;}
        _textDraft=_originalText=null;_textPlacement=null;
        Viewport.SelectionOutline=null;Viewport.InvalidateVisual();
        if(command is not null)Changed();else{RefreshOptions();SchedulePreview();}
        return true;
    }

    private void ShowTextOptions()
    {
        var draft=_textDraft!;
        var strip=new Grid{VerticalAlignment=VerticalAlignment.Center};
        strip.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        strip.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var input=new TextBox
        {
            Text=draft.Value,AcceptsReturn=true,MaxLength=ScreenshotDocument.MaximumTextLength,Height=46,
            MinWidth=120,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,
            Margin=new Thickness(0,0,10,0)
        };
        _textInput=input;AutomationProperties.SetName(input,S("ShotText"));
        input.TextChanged+=(_,_)=>
        {
            if(_textDraft is not {} current)return;
            _textDraft=current with{Value=input.Text};UpdateTextPreview();
        };
        strip.Children.Add(input);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        Grid.SetColumn(actions,1);strip.Children.Add(actions);
        actions.Children.Add(SliderRow("ShotTextSize",ScreenshotDocument.MinimumTextSize,ScreenshotDocument.MaximumTextSize,draft.Size,value=>
        {
            if(_textDraft is not {} current)return;
            _textDraft=current with{Size=(int)Math.Round(value)};UpdateTextPreview();
        }));
        actions.Children.Add(TextFormatToggle("ShotTextBold","B",draft.Bold,FontWeights.Bold,FontStyles.Normal,
            (text,enabled)=>text with{Bold=enabled}));
        actions.Children.Add(TextFormatToggle("ShotTextItalic","I",draft.Italic,FontWeights.Normal,FontStyles.Italic,
            (text,enabled)=>text with{Italic=enabled}));
        foreach(var button in new[]
        {
            ActionButton("ShotColor",null,OpenColorPicker),
            ActionButton("ShotDone",null,()=>{if(FinishText(true))Viewport.Focus();}),
            ActionButton("Cancel",null,()=>{FinishText(false);Viewport.Focus();})
        }){actions.Children.Add(button);_textControls.Add(button);}
        Grid.SetColumnSpan(strip,4);AddOption(strip,0);
        _undo.IsEnabled=true;_redo.IsEnabled=false;
    }

    private ToggleButton TextFormatToggle(string key,string symbol,bool selected,FontWeight weight,FontStyle style,
        Func<ScreenshotText,bool,ScreenshotText> update)
    {
        var button=new ToggleButton
        {
            IsChecked=selected,Width=32,Height=32,Padding=new Thickness(0),Margin=ActionMargin,
            Content=new TextBlock{Text=symbol,FontFamily=new FontFamily("Georgia"),FontSize=16,FontWeight=weight,FontStyle=style,TextAlignment=TextAlignment.Center}
        };
        AutomationProperties.SetName(button,S(key));HoverTip(button,S(key));
        void Apply(object sender,RoutedEventArgs e)
        {
            if(_textDraft is not {} current)return;
            _textDraft=update(current,button.IsChecked==true);UpdateTextPreview();
        }
        button.Checked+=Apply;button.Unchecked+=Apply;
        _textControls.Add(button);
        return button;
    }

    private void ApplyEditorColor(Color color)
    {
        if(_textDraft is {} text){_textDraft=text with{Color=color};UpdateTextPreview();}
        else if(_stepDraft is {} step){_stepDraft=step with{Color=color};UpdateStepPreview();}
        else if(SelectedTool==ScreenshotTool.Step)_stepColor=color;
        else if(SelectedTool==ScreenshotTool.Marker)_markerColor=color;
        else if(SelectedTool==ScreenshotTool.Pencil)_pencilColor=color;
        else _annotationColor=color;
        UpdateTemplate();
    }
}
