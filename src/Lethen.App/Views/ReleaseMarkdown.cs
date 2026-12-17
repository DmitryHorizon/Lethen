using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Lethen.App.Views;

internal static class ReleaseMarkdown
{
    private static readonly Regex Heading=new(@"^ {0,3}(#{1,6})[ \t]+(.+?)[ \t]*(?:[ \t]+#+)?$");
    private static readonly Regex ListItem=new(@"^([ \t]*)([-+*•]|[0-9]{1,9}[.)])[ \t]+(.+)$");
    private static readonly Regex InlineToken=new(
        @"\\(?<escaped>[\p{P}\p{S}])|(?<ticks>`+)(?<code>.+?)\k<ticks>(?!`)|" +
        @"(?<image>!)?\[(?<label>[^\]\r\n]+)\]\((?<url>(?:[^\s()]|\([^\s()]*\))+)(?:[ \t]+""[^""]*"")?\)|" +
        @"<(?<autolink>https?://[^<>\s]+)>|" +
        @"(?<both>\*{3}|_{3})(?<strongEmphasis>[^*_].*?)\k<both>|" +
        @"(?<bold>\*{2}|_{2})(?<strong>\S.*?)(?<=\S)\k<bold>|" +
        @"(?<![\w*])\*(?<italic>\S.*?)(?<=\S)\*(?!\*)|(?<!\w)_(?<emphasis>\S.*?)(?<=\S)_(?!\w)|" +
        @"~~(?<strike>\S.*?)(?<=\S)~~",RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(100));
    private static readonly FontFamily CodeFont=new("Consolas");

    internal static StackPanel Create(string markdown,Uri releasePage,Action<Uri>? openLink=null)
    {
        var panel=new StackPanel{Margin=new Thickness(0,0,12,0)};
        var paragraph=new List<string>();
        var code=new List<string>();
        char fence='\0';
        int fenceLength=0;
        void FlushParagraph()
        {
            if(paragraph.Count==0)return;
            var block=Text();
            AddInlines(block.Inlines,string.Join(" ",paragraph),releasePage,openLink??OpenLink);
            panel.Children.Add(block);
            paragraph.Clear();
        }
        void FlushCode()
        {
            if(code.Count==0)return;
            var block=Text();
            block.FontFamily=CodeFont;
            block.Text=string.Join("\n",code);
            block.SetResourceReference(TextBlock.BackgroundProperty,"ControlFill");
            panel.Children.Add(block);
            code.Clear();
        }
        foreach(var line in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            var trimmed=line.TrimStart();
            int markerLength=trimmed.Length==0?0:trimmed.TakeWhile(ch=>ch==trimmed[0]).Count();
            if(markerLength>=3&&trimmed[0] is '`' or '~')
            {
                if(fence=='\0')
                {
                    FlushParagraph();
                    fence=trimmed[0];fenceLength=markerLength;
                    continue;
                }
                if(trimmed[0]==fence&&markerLength>=fenceLength&&string.IsNullOrWhiteSpace(trimmed[markerLength..]))
                {
                    FlushCode();
                    fence='\0';
                    continue;
                }
            }
            if(fence!='\0'){code.Add(line);continue;}
            if(trimmed.Length==0){FlushParagraph();continue;}
            var heading=Heading.Match(line);
            if(heading.Success)
            {
                FlushParagraph();
                var block=Text();
                block.FontSize=heading.Groups[1].Length<=2?16:14;
                block.FontWeight=FontWeights.SemiBold;
                block.Margin=new Thickness(0,4,0,6);
                AddInlines(block.Inlines,heading.Groups[2].Value,releasePage,openLink??OpenLink);
                panel.Children.Add(block);
                continue;
            }
            var item=ListItem.Match(line);
            if(item.Success)
            {
                FlushParagraph();
                string marker=item.Groups[2].Value;
                var row=new Grid{Margin=new Thickness(Math.Min(4,item.Groups[1].Value.Replace("\t","    ").Length/2)*12,0,0,3)};
                row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
                var bullet=new TextBlock{Text=marker.Length==1?"•":marker.TrimEnd(')', '.')+".",FontSize=13,LineHeight=20,MinWidth=18,Margin=new Thickness(0,0,6,0)};
                var content=Text();
                content.Margin=new Thickness(0);
                AddInlines(content.Inlines,item.Groups[3].Value,releasePage,openLink??OpenLink);
                Grid.SetColumn(content,1);
                row.Children.Add(bullet);row.Children.Add(content);
                panel.Children.Add(row);
                continue;
            }
            paragraph.Add(line.EndsWith("  ",StringComparison.Ordinal)?trimmed.TrimEnd()+"\n":trimmed.TrimEnd());
        }
        FlushParagraph();
        FlushCode();
        return panel;
    }

    private static TextBlock Text()=>new()
    {
        FontSize=13,LineHeight=20,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,7)
    };

    private static void AddInlines(InlineCollection inlines,string text,Uri baseUri,Action<Uri> open,int depth=0)
    {
        Match[] tokens;
        try{tokens=depth<6?InlineToken.Matches(text).ToArray():[];}
        catch(RegexMatchTimeoutException){tokens=[];}
        int index=0;
        void Plain(string value){if(value.Length>0)inlines.Add(new Run(WebUtility.HtmlDecode(value)));}
        foreach(var token in tokens)
        {
            Plain(text[index..token.Index]);
            var groups=token.Groups;
            if(groups["escaped"].Success)Plain(groups["escaped"].Value);
            else if(groups["code"].Success)
            {
                var run=new Run(groups["code"].Value){FontFamily=CodeFont};
                run.SetResourceReference(TextElement.BackgroundProperty,"ControlFill");
                inlines.Add(run);
            }
            else if(groups["url"].Success||groups["autolink"].Success)
            {
                string url=groups["url"].Success?groups["url"].Value:groups["autolink"].Value;
                string label=groups["label"].Success?groups["label"].Value:url;
                if(!groups["image"].Success&&Uri.TryCreate(baseUri,WebUtility.HtmlDecode(url),out var uri)&&
                    uri.Scheme is "http" or "https"&&uri.Host.Length>0&&uri.UserInfo.Length==0)
                {
                    var link=new Hyperlink(new Run(WebUtility.HtmlDecode(label))){NavigateUri=uri};
                    link.SetResourceReference(TextElement.ForegroundProperty,"Accent");
                    link.Click+=(_,_)=>open(uri);
                    inlines.Add(link);
                }
                else Plain(label);
            }
            else
            {
                Span span;
                string content;
                if(groups["strongEmphasis"].Success)
                {
                    span=new Span{FontWeight=FontWeights.Bold,FontStyle=FontStyles.Italic};
                    content=groups["strongEmphasis"].Value;
                }
                else if(groups["strong"].Success){span=new Bold();content=groups["strong"].Value;}
                else if(groups["strike"].Success){span=new Span{TextDecorations=System.Windows.TextDecorations.Strikethrough};content=groups["strike"].Value;}
                else{span=new Italic();content=groups["italic"].Success?groups["italic"].Value:groups["emphasis"].Value;}
                AddInlines(span.Inlines,content,baseUri,open,depth+1);
                inlines.Add(span);
            }
            index=token.Index+token.Length;
        }
        Plain(text[index..]);
    }

    private static void OpenLink(Uri uri)
    {
        try{Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});}
        catch(Win32Exception){}
    }
}
