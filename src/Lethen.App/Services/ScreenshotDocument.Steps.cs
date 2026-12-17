using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Lethen.App.Services;

internal enum StepLabelStyle { Numeric, Uppercase, Lowercase }

internal sealed record ScreenshotStep(int Number,Point Center,int Size,Color Color,StepLabelStyle LabelStyle=StepLabelStyle.Numeric)
{
    internal Rect Bounds=>new(Center.X-Size/2d,Center.Y-Size/2d,Size,Size);
    internal string Label
    {
        get
        {
            if(LabelStyle==StepLabelStyle.Numeric)return Number.ToString(CultureInfo.InvariantCulture);
            Span<char> letters=stackalloc char[3];
            var first=LabelStyle==StepLabelStyle.Uppercase?'A':'a';
            int count=0;
            for(int ordinal=Number;ordinal>0;ordinal=(ordinal-1)/26)
                letters[^(++count)]=(char)(first+(ordinal-1)%26);
            return new string(letters[^count..]);
        }
    }

    internal static bool TryParseLabel(string label,out int ordinal,out StepLabelStyle style)
    {
        label=label.Trim();
        style=StepLabelStyle.Numeric;
        ordinal=0;
        if(label.Length is <1 or >3)return false;
        if(label[0] is >= '0' and <= '9')
            return int.TryParse(label,NumberStyles.None,CultureInfo.InvariantCulture,out ordinal)&&
                ordinal is >=1 and <=ScreenshotDocument.MaximumStepNumber;
        bool upper=label[0] is >= 'A' and <= 'Z';
        style=upper?StepLabelStyle.Uppercase:StepLabelStyle.Lowercase;
        char first=upper?'A':'a';
        foreach(char letter in label)
        {
            int index=letter-first;
            if(index is <0 or >=26)return false;
            ordinal=ordinal*26+index+1;
        }
        return ordinal<=ScreenshotDocument.MaximumStepNumber;
    }
}

internal sealed partial class ScreenshotDocument
{
    internal const int MaximumStepNumber=999;
    internal const int MinimumStepSize=16;
    internal const int MaximumStepSize=144;
    private static readonly Typeface StepTypeface=new(new FontFamily(AnnotationFontName),FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal);

    internal bool AddStep(ScreenshotStep step,int target=-1)
    {
        if(_edits.Count>=MaximumEdits||step.Number is <1 or >MaximumStepNumber||!Enum.IsDefined(step.LabelStyle)||step.Size is <MinimumStepSize or >MaximumStepSize||
            !double.IsFinite(step.Center.X)||!double.IsFinite(step.Center.Y)||!ValidAnnotationTarget(target,ScreenshotTool.Step))return false;
        return AddComposition(StepCommand(step,target));
    }

    internal static ScreenshotEdit StepCommand(ScreenshotStep step,int target)=>
        new(ScreenshotTool.Step,step.Center,step.Center,step.Color,AnnotationTarget:target,Step:step);

    internal readonly record struct StepPlacement(int Index,ScreenshotStep Step,Vector Offset,Rect Clip)
    {
        internal ScreenshotStep OnCanvas=>Step with{Center=Step.Center+Offset};
    }

    internal IReadOnlyList<StepPlacement> StepPlacements() => AnnotationPlacements(ScreenshotTool.Step)
        .Select(item=>new StepPlacement(item.Index,item.Edit.Step!,item.Offset,item.Clip)).ToArray();

    internal int NextStepNumber(StepLabelStyle style=StepLabelStyle.Numeric)
    {
        var numbers=StepPlacements().Where(item=>item.Step.LabelStyle==style).Select(item=>item.Step.Number).ToHashSet();
        if(numbers.Count==0)return 1;
        var last=numbers.Max();
        return last<MaximumStepNumber?last+1:Enumerable.Range(1,MaximumStepNumber).First(number=>!numbers.Contains(number));
    }

    private static void DrawStep(DrawingContext drawing,ScreenshotStep step)
    {
        var fill=new SolidColorBrush(step.Color);
        drawing.DrawEllipse(fill,null,step.Center,step.Size/2d,step.Size/2d);
        static double Linear(byte component)
        {
            var value=component/255d;
            return value<=.04045?value/12.92:Math.Pow((value+.055)/1.055,2.4);
        }
        double luminance=.2126*Linear(step.Color.R)+.7152*Linear(step.Color.G)+.0722*Linear(step.Color.B);
        var ink=luminance>.179?Brushes.Black:Brushes.White;
        var label=new FormattedText(step.Label,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,StepTypeface,step.Size*.55,ink,1);
        var glyph=label.BuildGeometry(new Point());
        if(glyph.Bounds.Width>step.Size*.74)
        {
            label.SetFontSize(step.Size*.55*(step.Size*.74/glyph.Bounds.Width));
            glyph=label.BuildGeometry(new Point());
        }
        var bounds=glyph.Bounds;
        if(bounds.IsEmpty)return;
        drawing.PushTransform(new TranslateTransform(step.Center.X-bounds.X-bounds.Width/2,step.Center.Y-bounds.Y-bounds.Height/2));
        drawing.DrawGeometry(ink,null,glyph);
        drawing.Pop();
    }
}
