namespace Lethen.Windows;

public sealed partial class NativeShell
{
    private int _screenshotHotkeyId;
    private uint _screenshotModifiers,_screenshotKey;
    public event Action? ScreenshotRequested;
    public bool TrySetScreenshotHotkey(bool enabled,uint modifiers,uint key)
    {
        VerifyAccess();if(!enabled){ReleaseConfiguredHotkey(_screenshotHotkeyId);_screenshotHotkeyId=0;return true;}
        if(!Lethen.Core.AppSettings.IsSupportedHotkey(modifiers,key))return false;
        if(_screenshotHotkeyId!=0&&modifiers==_screenshotModifiers&&key==_screenshotKey)return true;
        int candidate=_screenshotHotkeyId==0x517?0x518:0x517;
        if(!RegisterConfiguredHotkey(candidate,modifiers,key,out _))return false;
        ReleaseConfiguredHotkey(_screenshotHotkeyId);
        _screenshotHotkeyId=candidate;_screenshotModifiers=modifiers;_screenshotKey=key;return true;
    }
}
