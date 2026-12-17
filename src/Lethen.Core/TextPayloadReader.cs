using System.Net;
using System.Text;
using System.Text.RegularExpressions;
namespace Lethen.Core;

internal static class TextPayloadReader
{
    private static readonly Regex Tags=new("<[^>]*>",RegexOptions.CultureInvariant|RegexOptions.NonBacktracking,TimeSpan.FromMilliseconds(100));
    public static string Unicode(byte[] bytes)
    {
        if((bytes.Length&1)!=0)throw new FormatException("Invalid Unicode payload.");
        return new UnicodeEncoding(false,false,true).GetString(bytes).TrimEnd('\0');
    }
    public static string Html(byte[] bytes)
    {
        var html=new UTF8Encoding(false,true).GetString(bytes).TrimEnd('\0');
        // Decode twice conservatively to catch entity-obfuscated structured secrets.
        return WebUtility.HtmlDecode(WebUtility.HtmlDecode(Tags.Replace(html,"")));
    }
    public static string Rtf(byte[] bytes)
    {
        var value=Encoding.Latin1.GetString(bytes).TrimEnd('\0');
        if(!value.StartsWith(@"{\rtf",StringComparison.Ordinal))throw new FormatException("Invalid RTF.");
        var output=new StringBuilder(value.Length);
        int depth=0, fallback=1; bool skipGroup=false;
        var groups=new Stack<(bool Skip,int Fallback)>();
        for(int i=0;i<value.Length;i++)
        {
            char c=value[i];
            if(c=='{'){if(++depth>128)throw new FormatException();groups.Push((skipGroup,fallback));continue;}
            if(c=='}'){if(--depth<0 || groups.Count==0)throw new FormatException();(skipGroup,fallback)=groups.Pop();continue;}
            if(c!='\\'){if(!skipGroup)output.Append(c);continue;}
            if(++i>=value.Length)throw new FormatException();
            c=value[i];
            if(c is '\\' or '{' or '}'){if(!skipGroup)output.Append(c);continue;}
            if(c=='*'){skipGroup=true;continue;}
            if(c=='\'')
            {
                if(i+2>=value.Length || !byte.TryParse(value.AsSpan(i+1,2),System.Globalization.NumberStyles.HexNumber,null,out var b))throw new FormatException();
                // Known-key structures are ASCII. Non-ASCII bytes are retained as Latin-1.
                if(!skipGroup)output.Append((char)b);i+=2;continue;
            }
            if(!char.IsAsciiLetter(c)){if(!skipGroup)output.Append(c=='~'?' ':c);continue;}
            int start=i;
            while(i<value.Length&&char.IsAsciiLetter(value[i]))i++;
            string word=value[start..i];
            int sign=1;
            if(i<value.Length&&value[i]=='-'){sign=-1;i++;}
            int number=0;bool digits=false;
            while(i<value.Length&&char.IsAsciiDigit(value[i])){
                digits=true;number=checked(number*10+(value[i]-'0'));i++;
            }
            if(word=="bin")throw new FormatException("Binary RTF is not admitted.");
            if(word is "fonttbl" or "colortbl" or "stylesheet" or "info" or "pict" or "object" or "header" or "footer" or "fldinst")skipGroup=true;
            if(word=="uc"){if(!digits||number>16||sign<0)throw new FormatException();fallback=number;}
            if(word=="u"){
                if(!digits || number>65535)throw new FormatException();
                if(!skipGroup)output.Append((char)(short)(sign*number));
                if(i<value.Length&&value[i]==' ')i++;
                for(int skip=0;skip<fallback&&i<value.Length;skip++,i++){
                    if(value[i]=='\\'&&i+3<value.Length&&value[i+1]=='\'')i+=3;
                }
                i--;continue;
            }
            if(!skipGroup && word is "par" or "line" or "tab")output.Append(' ');
            if(i<value.Length&&value[i]==' ')continue;
            i--;
        }
        if(depth!=0)throw new FormatException();
        return output.ToString();
    }
}

