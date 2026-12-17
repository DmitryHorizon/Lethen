using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Lethen.App.Services;
using Lethen.App.ViewModels;

namespace Lethen.App.Views;

internal sealed partial class ScreenshotWindow
{
    private readonly List<Control> _stepControls=[];
    private ScreenshotStep? _stepDraft,_originalStep;
    private ScreenshotDocument.StepPlacement? _stepPlacement;
    private TextBox? _stepNumberInput;
    private Color? _stepColor;
    private int _stepSize=32;
    private StepLabelStyle _stepLabelStyle;
    private bool _invalidStepNumber;

    private bool HasAnnotationDraft=>_textDraft is not null||_stepDraft is not null;
    private bool FinishAnnotationEdits(bool apply)=>FinishText(apply)&&FinishStep(apply);
    private ScreenshotEdit? StepPreview=>_stepDraft is {} step&&step!=_originalStep
        ?ScreenshotDocument.StepCommand(step,_stepPlacement!.Value.Index):null;

    internal bool BeginStepAt(Point point,int clickCount)
    {
        if(_busy||SelectedTool!=ScreenshotTool.Step)return false;
        if(_stepDraft is {} current&&_stepPlacement is {} selected&&
            HitStep(current with{Center=current.Center+selected.Offset},selected.Clip,point))
        {
            if(clickCount>1)FocusStepNumber();
            return clickCount==1;
        }
        if(!FinishStep(true))return false;
        foreach(var item in _document.StepPlacements().Reverse())
        {
            if(!HitStep(item.OnCanvas,item.Clip,point))continue;
            _stepPlacement=item;_originalStep=_stepDraft=item.Step;
            RefreshOptions();UpdateStepPreview();
            if(clickCount>1)FocusStepNumber();
            return clickCount==1;
        }
        var step=new ScreenshotStep(_document.NextStepNumber(_stepLabelStyle),point,_stepSize,_stepColor??_annotationColor,_stepLabelStyle);
        if(_document.AddStep(step))Changed();else _status.Text=S("ShotEditLimit");
        return false;
    }

    private static bool HitStep(ScreenshotStep step,Rect clip,Point point)=>
        clip.Contains(point)&&(point-step.Center).LengthSquared<=step.Size*step.Size/4d;

    private void FocusStepNumber()
    {
        if(_stepNumberInput is not {} input)return;
        input.Focus();input.SelectAll();
    }

    internal void MoveStep(Vector delta)
    {
        if(_stepDraft is not {} step||_stepPlacement is not {} placement)return;
        var center=step.Center+placement.Offset+delta;
        center.X=Math.Clamp(center.X,placement.Clip.Left,placement.Clip.Right);
        center.Y=Math.Clamp(center.Y,placement.Clip.Top,placement.Clip.Bottom);
        _stepDraft=step with{Center=center-placement.Offset};
        UpdateStepPreview();
    }

    private void UpdateStepPreview()
    {
        if(_stepDraft is not {} step||_stepPlacement is not {} placement)return;
        var bounds=step.Bounds;
        bounds.Offset(placement.Offset);bounds.Intersect(placement.Clip);
        Viewport.SelectionOutline=bounds.IsEmpty?null:bounds;
        Viewport.InvalidateVisual();SchedulePreview();
    }

    private bool FinishStep(bool apply)
    {
        if(_stepDraft is not {} step)return true;
        if(apply&&_invalidStepNumber){_status.Text=S("ShotStepLabelInvalid");FocusStepNumber();return false;}
        bool changed=apply&&step!=_originalStep;
        if(changed&&!_document.AddStep(step,_stepPlacement!.Value.Index)){_status.Text=S("ShotEditLimit");return false;}
        if(apply){_stepSize=step.Size;_stepColor=step.Color;}
        _stepDraft=_originalStep=null;_stepPlacement=null;_invalidStepNumber=false;
        Viewport.SelectionOutline=null;Viewport.InvalidateVisual();
        if(changed)Changed();else{RefreshOptions();SchedulePreview();}
        return true;
    }

    private ComboBox CreateStepFormatPicker()
    {
        var picker=new ComboBox
        {
            ItemsSource=new Choice[]
            {
                new(nameof(StepLabelStyle.Numeric),"1, 2, 3"),
                new(nameof(StepLabelStyle.Uppercase),"A, B, C"),
                new(nameof(StepLabelStyle.Lowercase),"a, b, c")
            },
            DisplayMemberPath=nameof(Choice.Label),SelectedValuePath=nameof(Choice.Value),
            SelectedValue=_stepLabelStyle.ToString(),Width=120,Margin=new Thickness(0,0,12,0),
            VerticalAlignment=VerticalAlignment.Center
        };
        AutomationProperties.SetName(picker,S("ShotStepFormat"));
        HoverTip(picker,S("ShotStepFormat"));
        picker.SelectionChanged+=(_,_)=>
        {
            if(picker.SelectedValue is string value&&Enum.TryParse<StepLabelStyle>(value,out var style))_stepLabelStyle=style;
        };
        _editingControls.Add(picker);
        return picker;
    }

    private void ShowStepOptions()
    {
        var step=_stepDraft!;
        var actions=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};
        var numberLabel=new TextBlock{Text=S("ShotStepLabel"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};
        actions.Children.Add(numberLabel);
        var number=new TextBox
        {
            Text=step.Label,MaxLength=3,Width=56,
            Margin=new Thickness(0,0,16,0),VerticalAlignment=VerticalAlignment.Center
        };
        _stepNumberInput=number;AutomationProperties.SetName(number,numberLabel.Text);
        number.TextChanged+=(_,_)=>
        {
            if(_stepDraft is not {} current)return;
            _invalidStepNumber=!ScreenshotStep.TryParseLabel(number.Text,out int value,out var style);
            if(_invalidStepNumber){_status.Text=S("ShotStepLabelInvalid");return;}
            _stepDraft=current with{Number=value,LabelStyle=style};UpdateStepPreview();
        };
        actions.Children.Add(number);
        actions.Children.Add(SliderRow("ShotTextSize",ScreenshotDocument.MinimumStepSize,ScreenshotDocument.MaximumStepSize,step.Size,value=>
        {
            if(_stepDraft is not {} current)return;
            _stepDraft=current with{Size=(int)Math.Round(value)};UpdateStepPreview();
        }));
        foreach(var button in new[]
        {
            ActionButton("ShotColor",null,OpenColorPicker),
            ActionButton("ShotDone",null,()=>{if(FinishStep(true))Viewport.Focus();}),
            ActionButton("Cancel",null,()=>{FinishStep(false);Viewport.Focus();})
        }){actions.Children.Add(button);_stepControls.Add(button);}
        Grid.SetColumnSpan(actions,4);AddOption(actions,0);
        _undo.IsEnabled=true;_redo.IsEnabled=false;
    }
}
