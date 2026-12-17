using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shell;
using Lethen.App.Services;

namespace Lethen.App.Views;

internal sealed partial class ScreenshotWindow
{
    private const double ActionGap=8;
    private static readonly Thickness ActionMargin=new(0,0,ActionGap,0);

    private FrameworkElement MakeIcon(string key)
    {
        return new System.Windows.Shapes.Path{Data=(Geometry)FindResource(key),Style=(Style)FindResource("VectorIcon"),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
    }

    private ComboBox CreateStrokePicker()
    {
        var picker=new ComboBox{MinWidth=116,VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(picker,S("ShotStrokeStyle"));
        picker.ItemsSource=new[]
        {
            new ViewModels.Choice(nameof(ScreenshotStroke.Solid),"━━━  "+S("ShotStrokeSolid")),
            new ViewModels.Choice(nameof(ScreenshotStroke.Dashed),"━ ━ ━  "+S("ShotStrokeDashed")),
            new ViewModels.Choice(nameof(ScreenshotStroke.Dotted),"• • •  "+S("ShotStrokeDotted"))
        };
        picker.SelectedIndex=(int)(SelectedTool==ScreenshotTool.Frame?_frameStroke:_lineStroke);
        picker.SelectionChanged+=(_,_)=>
        {
            if(picker.SelectedItem is not ViewModels.Choice choice||!Enum.TryParse(choice.Value,out ScreenshotStroke style))return;
            if(SelectedTool==ScreenshotTool.Frame)_frameStroke=style;else _lineStroke=style;
            UpdateTemplate();
        };
        _editingControls.Add(picker);
        return picker;
    }
    private static void HoverTip(FrameworkElement control,string text)
    {
        control.ToolTip=text;ToolTipService.SetInitialShowDelay(control,600);ToolTipService.SetBetweenShowDelay(control,0);ToolTipService.SetShowDuration(control,5000);
    }
    private Button ActionButton(string key,string? icon,Action action)
    {
        var content=new Grid{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,MinHeight=20,UseLayoutRounding=true};
        if(icon is not null){content.ColumnDefinitions.Add(new(){Width=new GridLength(16)});var glyph=MakeIcon(icon);glyph.Width=glyph.Height=16;content.Children.Add(glyph);content.ColumnDefinitions.Add(new(){Width=new GridLength(8)});}
        content.ColumnDefinitions.Add(new(){Width=GridLength.Auto});var label=new TextBlock{Text=S(key),FontSize=14,LineHeight=20,TextWrapping=TextWrapping.NoWrap,VerticalAlignment=VerticalAlignment.Center,Padding=new Thickness(0)};Grid.SetColumn(label,content.ColumnDefinitions.Count-1);content.Children.Add(label);
        var button=new Button{Content=content,VerticalAlignment=VerticalAlignment.Center,Margin=ActionMargin,Height=36,Padding=new Thickness(12,5,12,5),VerticalContentAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Center};
        label.SetBinding(TextBlock.ForegroundProperty,new System.Windows.Data.Binding(nameof(Button.Foreground)){Source=button});
        string tip=key switch{"ShotFit"=>S("ShotFitTip"),"ShotActual"=>S("ShotActualTip"),"ShotUndo"=>S("ShotUndo")+" · Ctrl+Z","ShotRedo"=>S("ShotRedo")+" · Ctrl+Shift+Z","ShotSaveAs"=>S(key)+" · Ctrl+S",_=>S(key)};
        HoverTip(button,tip);AutomationProperties.SetName(button,S(key));button.Click+=(_,_)=>action();_editingControls.Add(button);return button;
    }
    internal ContextMenu BuildToolMenu(Button target,(ScreenshotTool Tool,string Key,string Icon)[] items)
    {
        var menu=new ContextMenu{PlacementTarget=target,Style=(Style)FindResource("TrayContextMenuStyle"),Padding=new Thickness(6),MinWidth=218};menu.SetResourceReference(Control.BackgroundProperty,"PopupSurface");menu.SetResourceReference(Control.BorderBrushProperty,"Border");
        foreach(var item in items)
        {
            var header=new Grid{MinHeight=20,HorizontalAlignment=HorizontalAlignment.Stretch,UseLayoutRounding=true};
            header.ColumnDefinitions.Add(new(){Width=new GridLength(16)});header.ColumnDefinitions.Add(new(){Width=new GridLength(12)});header.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});header.ColumnDefinitions.Add(new(){Width=new GridLength(12)});header.ColumnDefinitions.Add(new(){Width=new GridLength(16)});
            var icon=MakeIcon(item.Icon);header.Children.Add(icon);var label=new TextBlock{Text=S(item.Key),FontSize=13,LineHeight=18,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.NoWrap};Grid.SetColumn(label,2);header.Children.Add(label);
            var check=MakeIcon("IconCheck");check.Visibility=SelectedTool==item.Tool?Visibility.Visible:Visibility.Hidden;Grid.SetColumn(check,4);header.Children.Add(check);
            var row=new MenuItem{Header=header,Style=(Style)FindResource("TrayMenuItemStyle"),HorizontalContentAlignment=HorizontalAlignment.Stretch};
            foreach(var glyph in new[]{icon,check})
                glyph.SetBinding(System.Windows.Shapes.Path.FillProperty,new System.Windows.Data.Binding(nameof(MenuItem.Foreground)){Source=row});
            AutomationProperties.SetName(row,S(item.Key));row.Click+=(_,_)=>ChooseTool(item.Tool);menu.Items.Add(row);
        }
        return menu;
    }
    private Button MenuButton(string label,string icon,(ScreenshotTool Tool,string Key,string Icon)[] items)
    {
        Button? button=null;button=ActionButton(label,icon,()=>{var menu=BuildToolMenu(button!,items);button!.ContextMenu=menu;menu.IsOpen=true;});return button;
    }
    private FrameworkElement CreateCaption()
    {
        var header=new DockPanel{Height=34,LastChildFill=true};var controls=new StackPanel{Orientation=Orientation.Horizontal};
        var minimize=new Button{Style=(Style)FindResource("CaptionButton"),Content=MakeIcon("IconMinimize")};HoverTip(minimize,S("MinimizeWindow"));AutomationProperties.SetName(minimize,S("MinimizeWindow"));minimize.Click+=(_,_)=>WindowState=WindowState.Minimized;
        var maximize=new Button{Style=(Style)FindResource("CaptionButton"),Content=MakeIcon("IconMaximize")};maximize.Click+=(_,_)=>{if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);else SystemCommands.MaximizeWindow(this);};
        void UpdateMaximize(){bool full=WindowState==WindowState.Maximized;maximize.Content=MakeIcon(full?"IconRestore":"IconMaximize");string label=S(full?"RestoreWindow":"MaximizeWindow");HoverTip(maximize,label);AutomationProperties.SetName(maximize,label);}
        StateChanged+=(_,_)=>UpdateMaximize();UpdateMaximize();
        var close=new Button{Style=(Style)FindResource("CloseCaptionButton"),Content=MakeIcon("IconClose")};HoverTip(close,S("CloseWindow"));AutomationProperties.SetName(close,S("CloseWindow"));close.Click+=(_,_)=>Close();
        foreach(var button in new[]{minimize,maximize,close}){button.Width=44;button.Height=34;button.Margin=new Thickness(0);WindowChrome.SetIsHitTestVisibleInChrome(button,true);controls.Children.Add(button);}
        DockPanel.SetDock(controls,Dock.Right);header.Children.Add(controls);header.Children.Add(new TextBlock{Text=Title,FontSize=14,FontWeight=FontWeights.SemiBold,Margin=new Thickness(20,0,0,0),VerticalAlignment=VerticalAlignment.Center});return header;
    }
    private void ShowFocusSettings()
    {
        var controls=new Grid{HorizontalAlignment=HorizontalAlignment.Left};
        Grid.SetIsSharedSizeScope(controls,true);
        controls.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        controls.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var left=new StackPanel{Margin=new Thickness(0,0,16,0)};
        var right=new StackPanel();
        left.Children.Add(FocusSliderRow("ShotBlur",0,10,(int)Math.Round(_focusBlur/3.2),v=>{_focusBlur=v*3.2;UpdateMaskTemplate();}));
        left.Children.Add(FocusSliderRow("ShotSaturation",0,10,(int)Math.Round(_focusSaturation*10),v=>{_focusSaturation=v/10d;UpdateMaskTemplate();}));
        right.Children.Add(FocusSliderRow("ShotBrightness",-10,10,(int)Math.Round(_focusBrightness*10),v=>{_focusBrightness=v/10d;UpdateMaskTemplate();},signed:true));
        right.Children.Add(FocusSliderRow("ShotBlurEdge",2,10,(int)_focusEdge,v=>{_focusEdge=v;UpdateMaskTemplate();}));
        Grid.SetColumn(right,1);
        controls.Children.Add(left);
        controls.Children.Add(right);
        Grid.SetColumnSpan(controls,3);
        AddOption(controls,1);
    }

    private FrameworkElement FocusSliderRow(string key,int min,int max,int value,Action<int> changed,bool signed=false)
    {
        var row=new Grid{Height=23};
        row.ColumnDefinitions.Add(new(){Width=GridLength.Auto,SharedSizeGroup="FocusLabels"});row.ColumnDefinitions.Add(new(){Width=new GridLength(122)});row.ColumnDefinitions.Add(new(){Width=new GridLength(24)});
        var label=new TextBlock{Text=S(key),FontSize=13,LineHeight=20,VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Left};row.Children.Add(label);
        string Format(int number)=>signed&&number>0?"+"+number:number.ToString();
        var number=new TextBlock{Text=Format(value),FontSize=14,LineHeight=20,TextAlignment=TextAlignment.Right,VerticalAlignment=VerticalAlignment.Center};Typography.SetNumeralAlignment(number,FontNumeralAlignment.Tabular);Grid.SetColumn(number,2);row.Children.Add(number);
        var slider=CreateEditorSlider(key,min,max,value);
        slider.SmallChange=slider.LargeChange=1;
        slider.IsSnapToTickEnabled=true;
        slider.IsMoveToPointEnabled=true;
        slider.Margin=new Thickness(10,0,8,0);
        slider.ValueChanged+=(_,e)=>{int level=(int)Math.Round(e.NewValue);if(slider.Value!=level){slider.Value=level;return;}number.Text=Format(level);changed(level);};Grid.SetColumn(slider,1);row.Children.Add(slider);return row;
    }

    private Slider CreateEditorSlider(string key,double min,double max,double value)
    {
        var slider=new Slider{Minimum=min,Maximum=max,Value=value,TickFrequency=1,VerticalAlignment=VerticalAlignment.Center};
        slider.SetResourceReference(FrameworkElement.StyleProperty,"ScreenshotSlider");
        AutomationProperties.SetName(slider,S(key));
        return slider;
    }
    internal bool HandleEditorShortcut(Key key,ModifierKeys modifiers)
    {
        if(_busy)return false;
        if(modifiers==(ModifierKeys.Control|ModifierKeys.Shift)&&key==Key.Z){RedoEdit();return true;}
        if(modifiers!=ModifierKeys.Control)return false;
        switch(key){case Key.C:_=ExportAsync("copy");return true;case Key.S:_=SaveFileAsync();return true;case Key.V:_=PasteImageAsync();return true;case Key.Z:UndoEdit();return true;case Key.Y:RedoEdit();return true;case Key.D0:Viewport.Fit();return true;case Key.D1:Viewport.ActualPixels();return true;default:return false;}
    }
    internal Window CreateColorPicker(Func<Window,Color,Color?>? chooseCustom=null)
    {
        var dialog=new Window{Title=S("ShotColor"),Owner=this,Width=348,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,WindowStyle=WindowStyle.None};
        WindowChrome.SetWindowChrome(dialog,new WindowChrome{CaptionHeight=34,ResizeBorderThickness=new Thickness(0),GlassFrameThickness=new Thickness(0)});
        var root=new StackPanel();var title=new DockPanel{Height=34};var close=new Button{Style=(Style)FindResource("QuickCloseButton"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,3,0),Content=MakeIcon("IconClose")};WindowChrome.SetIsHitTestVisibleInChrome(close,true);HoverTip(close,S("CloseWindow"));AutomationProperties.SetName(close,S("CloseWindow"));close.Click+=(_,_)=>dialog.Close();DockPanel.SetDock(close,Dock.Right);title.Children.Add(close);title.Children.Add(new TextBlock{Text=dialog.Title,Margin=new Thickness(18,0,0,0),VerticalAlignment=VerticalAlignment.Center});root.Children.Add(title);
        var stack=new StackPanel{Margin=new Thickness(18,12,18,18)};var colors=new Grid();
        var initial=_textDraft?.Color??_stepDraft?.Color??(SelectedTool==ScreenshotTool.Step?_stepColor??ToolColor:ToolColor);
        var input=new TextBox{Text=initial.ToString(),Margin=new Thickness(0,14,0,14)};
        const double swatchSize=32;
        string[] palette=["#FF0A3D","#FFD64F","#23CE6B","#58CCFF","#BE9CFF","#FFFFFF","#000000"];
        for(int index=0;index<palette.Length;index++)
        {
            if(index>0)colors.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            var column=colors.ColumnDefinitions.Count;
            colors.ColumnDefinitions.Add(new(){Width=new GridLength(swatchSize)});
            var hex=palette[index];
            var swatch=new Button
            {
                Width=swatchSize,Height=swatchSize,Margin=new Thickness(0),Style=(Style)FindResource("AccentSwatch"),
                Background=(Brush)new BrushConverter().ConvertFrom(hex)!,BorderThickness=new Thickness(1)
            };
            swatch.SetResourceReference(Control.BorderBrushProperty,"Border");
            AutomationProperties.SetName(swatch,hex);HoverTip(swatch,hex);
            swatch.Click+=(_,_)=>input.Text=hex;
            Grid.SetColumn(swatch,column);colors.Children.Add(swatch);
        }
        stack.Children.Add(colors);stack.Children.Add(input);
        var actions=new DockPanel();
        var apply=new Button{Content=S("SaveEditedText"),Height=36,HorizontalAlignment=HorizontalAlignment.Right};
        DockPanel.SetDock(apply,Dock.Right);actions.Children.Add(apply);
        var custom=new Button{Content=S("AccentCustom"),Height=36,HorizontalAlignment=HorizontalAlignment.Left};
        actions.Children.Add(custom);
        void Apply(Color color){color.A=255;ApplyEditorColor(color);dialog.Close();}
        bool TryInput(out Color color)
        {
            try{color=(Color)ColorConverter.ConvertFromString(input.Text);return true;}
            catch(Exception ex)when(ex is FormatException or NotSupportedException or ArgumentException){color=initial;return false;}
        }
        apply.Click+=(_,_)=>{if(TryInput(out var color))Apply(color);else input.Focus();};
        custom.Click+=(_,_)=>
        {
            TryInput(out var color);
            var picker=chooseCustom??Lethen.Windows.SystemColorPicker.Choose;
            if(picker(dialog,color) is {} selected)Apply(selected);
        };
        stack.Children.Add(actions);root.Children.Add(stack);dialog.Content=root;return dialog;
    }
    private void OpenColorPicker(){var dialog=CreateColorPicker();ThemeService.ApplyWindow(dialog);dialog.ShowDialog();}
}

