using System.Text;
namespace Lethen.Core;

public static class ClipboardText
{
    public static bool TryExtract(string format,byte[] bytes,out string text)
    {
        text="";
        if(bytes is null || bytes.Length>MemoryHistoryStore.MaximumItemBytes)return false;
        try {
            text=format switch {
                "UnicodeText"=>TextPayloadReader.Unicode(bytes),
                "HTML Format"=>TextPayloadReader.Html(bytes),
                "Rich Text Format"=>TextPayloadReader.Rtf(bytes),
                _=>throw new FormatException()
            };
            return true;
        }
        catch(Exception ex)when(ex is FormatException or DecoderFallbackException or OverflowException or System.Text.RegularExpressions.RegexMatchTimeoutException){return false;}
    }
}
