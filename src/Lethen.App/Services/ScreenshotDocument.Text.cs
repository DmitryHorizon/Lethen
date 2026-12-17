using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Lethen.App.Services;

internal sealed record ScreenshotText(string Value,Point Position,int Size,Color Color,bool Bold=false,bool Italic=false);

internal sealed partial class ScreenshotDocument
{
    internal const int MaximumTextLength=1024;
    internal const int MinimumTextSize=8;
    internal const int MaximumTextSize=144;
    private const string AnnotationFontName="Segoe UI";
    private static readonly FontFamily CaptionFont=new(AnnotationFontName);

    // A revision replaces the text at its original point in the render order.
    // Later masks and canvas crops are then replayed normally.
    internal bool AddText(ScreenshotText text,int target=-1)
    {
        if(_edits.Count>=MaximumEdits||(target<0&&string.IsNullOrWhiteSpace(text.Value))||text.Value.Length>MaximumTextLength||
            !double.IsFinite(text.Position.X)||!double.IsFinite(text.Position.Y)||text.Size is <MinimumTextSize or >MaximumTextSize)
            return false;
        if(!ValidAnnotationTarget(target,ScreenshotTool.Text))return false;
        return AddComposition(TextCommand(text,target));
    }

    internal static ScreenshotEdit TextCommand(ScreenshotText text,int target)=>
        new(ScreenshotTool.Text,text.Position,text.Position,text.Color,Text:text,AnnotationTarget:target);

    private bool ValidAnnotationTarget(int target,ScreenshotTool tool) => target==-1||
        (target>=0&&target<_edits.Count&&_edits[target].Tool==tool&&_edits[target].AnnotationTarget==-1);

    private static Dictionary<int,ScreenshotEdit> LatestAnnotationUpdates(IEnumerable<ScreenshotEdit> edits)
    {
        var updates=new Dictionary<int,ScreenshotEdit>();
        foreach(var edit in edits)
            if(edit.AnnotationTarget>=0)updates[edit.AnnotationTarget]=edit;
        return updates;
    }

    internal readonly record struct TextPlacement(int Index,ScreenshotText Text,Vector Offset,Rect Clip)
    {
        internal ScreenshotText OnCanvas=>Text with{Position=Text.Position+Offset};
    }

    internal IReadOnlyList<TextPlacement> TextPlacements() => AnnotationPlacements(ScreenshotTool.Text)
        .Where(item=>item.Edit.Text is {} text&&!string.IsNullOrWhiteSpace(text.Value))
        .Select(item=>new TextPlacement(item.Index,item.Edit.Text!,item.Offset,item.Clip)).ToArray();

    private readonly record struct AnnotationPlacement(int Index,ScreenshotEdit Edit,Vector Offset,Rect Clip);

    private IEnumerable<AnnotationPlacement> AnnotationPlacements(ScreenshotTool tool)
    {
        var updates=LatestAnnotationUpdates(_edits);
        var seen=new List<AnnotationPlacement>();
        var canvas=new Rect(0,0,Source.PixelWidth,Source.PixelHeight);
        for(int index=0;index<_edits.Count;index++)
        {
            var edit=_edits[index];
            if(edit.AnnotationTarget==-1&&edit.Tool==tool)
                seen.Add(new(index,updates.GetValueOrDefault(index,edit),new Vector(),canvas));
            if(edit.ResultingCanvas is not {} next)continue;
            canvas=new Rect(0,0,next.Width,next.Height);
            var shift=new Vector(-next.X,-next.Y);
            for(int j=0;j<seen.Count;j++)
            {
                var old=seen[j];
                var clip=old.Clip;
                if(!clip.IsEmpty){clip.Offset(shift);clip.Intersect(canvas);}
                seen[j]=old with{Offset=old.Offset+shift,Clip=clip};
            }
        }
        return seen;
    }

    internal static FormattedText FormatText(ScreenshotText text)=>
        new(text.Value,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            new Typeface(CaptionFont,text.Italic?FontStyles.Italic:FontStyles.Normal,text.Bold?FontWeights.Bold:FontWeights.Normal,FontStretches.Normal),text.Size,
            new SolidColorBrush(text.Color),1);

    internal static Rect MeasureText(ScreenshotText text)
    {
        var layout=FormatText(text);
        return new Rect(text.Position,new Size(layout.WidthIncludingTrailingWhitespace,layout.Height));
    }
}
