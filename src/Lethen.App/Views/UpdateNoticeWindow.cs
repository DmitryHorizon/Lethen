using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using Lethen.App.Services;
using Localization=Lethen.App.Services.Localization;

namespace Lethen.App.Views;

internal sealed class UpdateNoticeWindow:Window
{
    internal UpdateNoticeWindow(ReleaseNotice release,Localization text,Version installed,Action open,Func<bool> skip)
    {
        Title=text["UpdateNoticeTitle"];Width=480;Height=470;MinWidth=480;MinHeight=400;ResizeMode=ResizeMode.CanResize;WindowStyle=WindowStyle.None;ShowInTaskbar=false;
        WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=34,ResizeBorderThickness=new Thickness(5),GlassFrameThickness=new Thickness(0)});
        Lethen.Windows.WindowMaximization.Attach(this);
        var root=new Grid();root.RowDefinitions.Add(new(){Height=new GridLength(34)});root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        var header=new DockPanel();var close=new Button{Style=(Style)FindResource("QuickCloseButton"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,3,0),Content=MakeIcon("IconClose")};WindowChrome.SetIsHitTestVisibleInChrome(close,true);close.Click+=(_,_)=>Close();AutomationProperties.SetName(close,text["CloseWindow"]);DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);header.Children.Add(new TextBlock{Text="Lethen",Margin=new Thickness(24,0,0,0),VerticalAlignment=VerticalAlignment.Center,FontSize=12});root.Children.Add(header);
        var body=new Grid{Margin=new Thickness(24,12,24,24)};Grid.SetRow(body,1);root.Children.Add(body);
        foreach(var height in new[]{GridLength.Auto,GridLength.Auto,GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto,GridLength.Auto})body.RowDefinitions.Add(new(){Height=height});
        var title=new TextBlock{Text=text["UpdateNoticeTitle"],FontSize=22,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,14)};body.Children.Add(title);
        var versions=new Grid{Margin=new Thickness(0,0,0,16)};versions.ColumnDefinitions.Add(new());versions.ColumnDefinitions.Add(new());
        void VersionBox(int column,string label,string value){var stack=new StackPanel{Margin=new Thickness(12)};stack.Children.Add(new TextBlock{Text=label,Style=(Style)FindResource("Caption"),HorizontalAlignment=HorizontalAlignment.Center});stack.Children.Add(new TextBlock{Text=value,FontSize=18,FontWeight=FontWeights.SemiBold,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,5,0,0)});var box=new Border{Child=stack,CornerRadius=new CornerRadius(12),Margin=new Thickness(column==0?0:4,0,column==0?4:0,0)};box.SetResourceReference(Border.BackgroundProperty,"Surface");Grid.SetColumn(box,column);versions.Children.Add(box);}
        VersionBox(0,text["UpdateInstalled"],installed.ToString());VersionBox(1,text["UpdateNew"],release.Version.ToString());Grid.SetRow(versions,1);body.Children.Add(versions);
        var changes=new TextBlock{Text=text["UpdateChanges"],FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,8)};Grid.SetRow(changes,2);body.Children.Add(changes);
        var notes=ReleaseMarkdown.Create(string.IsNullOrWhiteSpace(release.Notes)?text["UpdateNotesOnGitHub"]:release.Notes,
            new Uri(release.PageUrl));
        var scroll=new ScrollViewer{Content=notes,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Margin=new Thickness(0,0,0,18)};Grid.SetRow(scroll,3);body.Children.Add(scroll);
        var actions=new Grid();actions.ColumnDefinitions.Add(new());actions.ColumnDefinitions.Add(new());
        Button Action(string key,int column,Action clicked,bool primary=false){var button=new Button{Content=text[key],Height=42,Margin=new Thickness(column==0?0:4,0,column==0?4:0,0)};if(primary)button.Style=(Style)FindResource("PrimaryButton");button.Click+=(_,_)=>clicked();AutomationProperties.SetName(button,text[key]);Grid.SetColumn(button,column);actions.Children.Add(button);return button;}
        Action("UpdateLater",0,Close);Action("UpdateOpenRelease",1,open,true);Grid.SetRow(actions,4);body.Children.Add(actions);
        var ignore=new Button{Content=text["UpdateSkip"],Style=(Style)FindResource("NavButton"),HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,10,0,0)};ignore.Click+=(_,_)=>{if(skip())Close();};AutomationProperties.SetName(ignore,text["UpdateSkip"]);Grid.SetRow(ignore,5);body.Children.Add(ignore);
        Content=root;
    }
    private System.Windows.Shapes.Path MakeIcon(string key)=>new(){Data=(Geometry)FindResource(key),Style=(Style)FindResource("VectorIcon")};
}
