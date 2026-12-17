using System.Windows.Input;
namespace Lethen.App.Services;

public static class ShortcutLabel
{
    public static string Format(uint modifiers,uint key)
    {
        var parts=new List<string>();
        if((modifiers&8)!=0)parts.Add("Win");
        if((modifiers&2)!=0)parts.Add("Ctrl");
        if((modifiers&1)!=0)parts.Add("Alt");
        if((modifiers&4)!=0)parts.Add("Shift");
        if(key!=0)parts.Add(KeyName(key));
        return string.Join(" + ",parts);
    }
    public static string KeyName(uint key)
    {
        if(key is >=0x30 and <=0x39 or >=0x41 and <=0x5A)return ((char)key).ToString();
        if(key is >=0x70 and <=0x87)return "F"+(key-0x6F);
        return key switch {
            0=>"",0x08=>"Backspace",0x09=>"Tab",0x0D=>"Enter",0x13=>"Pause",0x20=>"Space",
            0x21=>"Page Up",0x22=>"Page Down",0x23=>"End",0x24=>"Home",0x25=>"←",0x26=>"↑",0x27=>"→",0x28=>"↓",0x2C=>"Print Screen",0x2D=>"Insert",0x2E=>"Delete",0x91=>"Scroll Lock",
            _=>KeyInterop.KeyFromVirtualKey((int)key).ToString()
        };
    }
}
