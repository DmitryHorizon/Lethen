using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;

internal static partial class Program
{
    private static async Task CheckRevision16(App app)
    {
        foreach(var theme in new[]{"Dark","Light"})
        {
            ThemeService.Apply(app.Settings with{Theme=theme});
            var editor=new TextBox{Text="MMMM HHHH Привет 123",FontSize=22,Width=380,Height=65,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
            var window=new Window{Content=editor,Width=450,Height=160};window.Show();window.Activate();editor.Focus();editor.SelectAll();
            await Task.Delay(100);window.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)editor.ActualWidth,(int)editor.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(editor);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
            using(var file=File.Create(Path.Combine(app.PortableDirectory,$"selection-{theme}.png")))png.Save(file);
            var pixels=new byte[bitmap.PixelWidth*bitmap.PixelHeight*4];bitmap.CopyPixels(pixels,bitmap.PixelWidth*4,0);
            var ink=((SolidColorBrush)editor.SelectionTextBrush).Color;
            var first=editor.GetRectFromCharacterIndex(0);var last=editor.GetRectFromCharacterIndex(editor.Text.Length-1,true);
            int glyphPixels=0;
            for(int y=Math.Max(0,(int)first.Top);y<Math.Min(bitmap.PixelHeight,(int)first.Bottom);y++)
            for(int x=Math.Max(0,(int)first.Left+2);x<Math.Min(bitmap.PixelWidth,(int)last.Right);x++)
            {
                int offset=(y*bitmap.PixelWidth+x)*4;
                if(Math.Abs(pixels[offset]-ink.B)+Math.Abs(pixels[offset+1]-ink.G)+Math.Abs(pixels[offset+2]-ink.R)<90)glyphPixels++;
            }
            window.Close();
            if(glyphPixels<80)throw new Exception($"Selected glyphs are occluded in {theme}: {glyphPixels} ink pixels; fixture={app.PortableDirectory}");
            Console.WriteLine($"PASS selected glyphs visible in actual {theme} render ({glyphPixels} pixels)");
        }
        var settings=new SettingsWindow(app);settings.Show();await Task.Delay(70);
        var search=(TextBox)settings.FindName("SettingsSearchBox");
        var placeholder=(TextBlock)settings.FindName("SettingsSearchPlaceholder");
        search.Focus();await Task.Delay(30);
        if(placeholder.Visibility!=Visibility.Collapsed)throw new Exception("Settings placeholder remains on focus");
        ((Button)settings.FindName("DeleteVoiceButton")).Focus();await Task.Delay(30);
        // Use a focusable navigation button: Delete is disabled without a model.
        Visuals<Button>(settings).First(button=>Equals(button.Tag,"general")).Focus();await Task.Delay(30);
        if(placeholder.Visibility!=Visibility.Visible)throw new Exception("Empty blurred placeholder missing");
        search.Text="model";await Task.Delay(30);
        if(placeholder.Visibility!=Visibility.Collapsed)throw new Exception("Placeholder overlays entered text");
        settings.Close();
        Console.WriteLine("PASS settings placeholder follows empty text and focus");
        foreach(var engine in new[]{"whisper","gigaam"})
        foreach(var suffix in new[]{"",Path.DirectorySeparatorChar.ToString()})
        {
            try{await new VoiceModule(app.PortableDirectory+suffix,engine).ValidateAsync(CancellationToken.None);throw new Exception("Empty fixture was installed");}
            catch(FileNotFoundException){}
        }
        Console.WriteLine("PASS both module paths accept portable roots with/without trailing separator");
        if(SettingsWindow.DownloadErrorKey(new System.Net.Http.HttpRequestException())!="VoiceDownloadNetworkError"||
           SettingsWindow.DownloadErrorKey(new UnauthorizedAccessException())!="VoiceDownloadWriteError"||
           SettingsWindow.DownloadErrorKey(new InvalidDataException())!="VoiceDownloadVerifyError"||
           SettingsWindow.DownloadErrorKey(new IOException("VoiceModuleFileConflict"))!="VoiceDownloadFileConflict")
            throw new Exception("Download diagnostics conflate network, permissions, hash and existing-file conflicts");
        Console.WriteLine("PASS download diagnostics distinguish network, access, integrity and actual file conflicts");
    }
}
