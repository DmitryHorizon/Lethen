using System.ComponentModel;
using Lethen.Core;
using Lethen.App.Services;
namespace Lethen.App.ViewModels;
public sealed record Choice(string Value, string Label);
public sealed class SettingsViewModel : INotifyPropertyChanged
{
    private readonly Localization _text;
    public bool ScreenshotEnabled {get;set;}
    public uint ScreenshotHotkeyModifiers {get;private set;}
    public uint ScreenshotHotkeyKey {get;private set;}
    public string ScreenshotHotkeyLabel=>ShortcutLabel.Format(ScreenshotHotkeyModifiers,ScreenshotHotkeyKey);
    public string ImageEditorPath {get;set;}="";
    public void SetScreenshotHotkey(uint modifiers,uint key){ScreenshotHotkeyModifiers=modifiers;ScreenshotHotkeyKey=key;PropertyChanged?.Invoke(this,new(nameof(ScreenshotHotkeyLabel)));}
    public void SetImageEditor(string path){ImageEditorPath=path;PropertyChanged?.Invoke(this,new(nameof(ImageEditorPath)));}
    private bool _ocrEnabled;
    public bool OcrEnabled{get=>_ocrEnabled;set{_ocrEnabled=value;PropertyChanged?.Invoke(this,new(nameof(OcrEnabled)));}}
    public uint OcrHotkeyModifiers{get;private set;}
    public uint OcrHotkeyKey{get;private set;}
    public string OcrHotkeyLabel=>ShortcutLabel.Format(OcrHotkeyModifiers,OcrHotkeyKey);
    public void SetOcrHotkey(uint modifiers,uint key){OcrHotkeyModifiers=modifiers;OcrHotkeyKey=key;PropertyChanged?.Invoke(this,new(nameof(OcrHotkeyLabel)));}
    private uint _hotkeyKey;
    public Choice[] VoiceLanguages { get; } = [new("ru", "Русский"), new("en", "English"), new("auto", "Auto")];
    public Choice[] VoiceModels { get; } = [new("gigaam", "GigaAM v3 · Русский"), new("whisper", "Whisper base · English / multilingual")];
    private string _voiceEngine = "whisper";
    public string VoiceEngine { get => _voiceEngine; set { _voiceEngine=value; if(value=="gigaam")VoiceLanguage="ru"; PropertyChanged?.Invoke(this,new(nameof(VoiceEngine))); PropertyChanged?.Invoke(this,new(nameof(VoiceModelHelp))); PropertyChanged?.Invoke(this,new(nameof(IsMultilingualVoice))); PropertyChanged?.Invoke(this,new(nameof(VoiceLanguage))); } }
    public bool IsMultilingualVoice => VoiceEngine == "whisper";
    public string VoiceModelHelp => _text[VoiceEngine == "gigaam" ? "VoiceGigaHelp" : "VoiceWhisperHelp"];
    public Choice[] Microphones { get; }
    public string VoiceDeviceName { get; set; }
    public string VoiceLanguage { get; set; }
    public bool VoiceQuickInsert { get; set; }
    private bool _voiceEnabled;
    public bool VoiceEnabled { get => _voiceEnabled; set { _voiceEnabled = value; PropertyChanged?.Invoke(this, new(nameof(VoiceEnabled))); } }
    public uint VoiceHotkeyModifiers { get; private set; }
    public uint VoiceHotkeyKey { get; private set; }
    public string VoiceHotkeyLabel => ShortcutLabel.Format(VoiceHotkeyModifiers, VoiceHotkeyKey);
    public void SetVoiceHotkey(uint modifiers, uint key)
    { VoiceHotkeyModifiers = modifiers; VoiceHotkeyKey = key; PropertyChanged?.Invoke(this, new(nameof(VoiceHotkeyLabel))); }
    public Choice[] TrayActions { get; }
    public string TrayAction { get; set; }
    public Choice[] Themes { get; }
    public Choice[] WindowMaterials { get; }
    public string WindowMaterial { get; set; }
    public Choice[] Languages { get; } = [new("ru", "Русский"), new("en", "English")];
    private string _accent="#FF0A3D";
    public string Accent {get=>_accent;set{if(_accent==value)return;_accent=value;PropertyChanged?.Invoke(this,new(nameof(Accent)));}}
    public string Theme { get; set; }
    // Keep the portable settings compatible; the UI combines the two existing fields.
    public string ThemeChoice
    {
        get=>Theme+":"+WindowMaterial;
        set
        {
            var parts=value?.Split(':');
            if(parts is not {Length:2} || !Themes.Any(x=>x.Value==value))return;
            Theme=parts[0];WindowMaterial=parts[1];
            PropertyChanged?.Invoke(this,new(nameof(ThemeChoice)));
        }
    }
    public string Language { get; set; }
    public bool Control { get; set; }
    public bool Alt { get; set; }
    public bool Shift { get; set; }
    public bool Windows { get; set; }
    public uint HotkeyModifiers => (Control?2u:0)|(Alt?1u:0)|(Shift?4u:0)|(Windows?8u:0);
    public uint HotkeyKey => _hotkeyKey;
    // Compatibility for earlier callers; the UI now uses the recorder.
    public string HotkeyLetter
    {
        get => ShortcutLabel.KeyName(_hotkeyKey);
        set {
            var name=(value??"").Trim().ToUpperInvariant();
            _hotkeyKey=name.Length==1&&char.IsAsciiLetterOrDigit(name[0])?(uint)name[0]:0u;
            if(name.StartsWith('F')&&uint.TryParse(name.AsSpan(1),out uint f)&&f is >=1 and <=24)_hotkeyKey=0x6F+f;
            NotifyShortcut();
        }
    }
    public bool IsAltOnlyShortcut => HotkeyModifiers == 1;
    public string HotkeyLabel => ShortcutLabel.Format(HotkeyModifiers,_hotkeyKey);
    public bool AutostartRequested { get; set; }
    public bool ExcludePasswordManagers { get; set; }
    public bool EnableEmoji {get;set;}
    public bool EnableSymbols {get;set;}
    public Choice[] SensitiveModes { get; }
    private string _sensitiveMode = nameof(SensitiveHistoryMode.Ordinary);
    public string SensitiveMode
    {
        get => _sensitiveMode;
        set
        {
            _sensitiveMode = value;
            PropertyChanged?.Invoke(this, new(nameof(SensitiveMode)));
            PropertyChanged?.Invoke(this, new(nameof(ShowSensitiveTimer)));
            PropertyChanged?.Invoke(this, new(nameof(SensitiveModeHelp)));
        }
    }
    public bool ShowSensitiveTimer => SensitiveMode == nameof(SensitiveHistoryMode.Temporary);
    public string SensitiveModeHelp => _text[SensitiveMode == nameof(SensitiveHistoryMode.Skip) ? "SensitiveSkipHelp" : SensitiveMode == nameof(SensitiveHistoryMode.Temporary) ? "SensitiveTemporaryHelp" : "SensitiveOrdinaryHelp"];
    public Choice[] RetentionChoices { get; }
    public string HistoryRetention { get; set; }
    public bool PersistPinned { get; set; }
    public string SensitiveSeconds { get; set; } = "30";
    public string ExcludedPaths { get; set; } = "";
    private string _message = "";
    public string Message { get => _message; set { _message = value; PropertyChanged?.Invoke(this, new(nameof(Message))); } }
    public event PropertyChangedEventHandler? PropertyChanged;
    public SettingsViewModel(AppSettings settings, Localization text)
    {
        _text=text;
        ScreenshotEnabled=settings.ScreenshotEnabled;ScreenshotHotkeyModifiers=settings.ScreenshotHotkeyModifiers;ScreenshotHotkeyKey=settings.ScreenshotHotkeyKey;ImageEditorPath=settings.ImageEditorPath;
        VoiceEngine = settings.VoiceEngine;
        VoiceEnabled = settings.VoiceEnabled; VoiceQuickInsert = settings.VoiceQuickInsert;
        VoiceLanguage = VoiceEngine=="gigaam"?"ru":settings.VoiceLanguage; VoiceDeviceName = settings.VoiceDeviceName;
        SetVoiceHotkey(settings.VoiceHotkeyModifiers, settings.VoiceHotkeyKey);
        Microphones = [new("", text["VoiceDefaultMicrophone"]), .. Lethen.Windows.MemoryMicrophone.Devices().Distinct().Select(name => new Choice(name, name))];
        if (!Microphones.Any(device => device.Value == VoiceDeviceName))
            Microphones = [.. Microphones, new(VoiceDeviceName, VoiceDeviceName + " (" + text["VoiceUnavailable"] + ")")];
        TrayActions = [new("Library", text["Library"]), new("Quick", "Quick View")];
        TrayAction = settings.TrayOpensQuick ? "Quick" : "Library";
        SensitiveModes =
        [
            new(nameof(SensitiveHistoryMode.Ordinary), text["SensitiveOrdinary"]),
            new(nameof(SensitiveHistoryMode.Skip), text["SensitiveSkip"]),
            new(nameof(SensitiveHistoryMode.Temporary), text["SensitiveTemporary"])
        ];
        SensitiveMode=settings.SensitiveMode.ToString();
        Themes = (from theme in new[]{"System","Light","Dark"}
                  from material in new[]{"Solid","Acrylic"}
                  select new Choice(theme+":"+material,text["Theme"+theme]+(material=="Acrylic"?" · "+text["MaterialAcrylic"]:""))).ToArray();
        EnableEmoji=settings.EnableEmoji;EnableSymbols=settings.EnableSymbols;
        WindowMaterials=[new("Solid",text["MaterialSolid"]),new("Acrylic",text["MaterialAcrylic"])];
        WindowMaterial=settings.WindowMaterial;
        Accent=settings.Accent; Theme=settings.Theme; Language=settings.Language;
        RetentionChoices=[new("0",text["RetentionSession"]),new("1",text["RetentionDay"]),new("7",text["RetentionWeek"]),new("30",text["RetentionMonth"]),new("-1",text["RetentionForever"])];
        HistoryRetention=settings.HistoryRetentionDays.ToString();PersistPinned=settings.PersistPinned;
        SetHotkey(settings.HotkeyModifiers,settings.HotkeyKey);
        OcrEnabled=settings.OcrEnabled;SetOcrHotkey(settings.OcrHotkeyModifiers,settings.OcrHotkeyKey);
        AutostartRequested=settings.AutostartRequested;
        ExcludePasswordManagers=settings.ExcludePasswordManagers; SensitiveSeconds=settings.SensitiveHistorySeconds.ToString();
        ExcludedPaths=string.Join(Environment.NewLine,settings.ExcludedApplications);
    }
    public void SetHotkey(uint modifiers,uint key)
    {
        Control=(modifiers&2)!=0;Alt=(modifiers&1)!=0;Shift=(modifiers&4)!=0;Windows=(modifiers&8)!=0;
        _hotkeyKey=key;NotifyShortcut();
    }
    private void NotifyShortcut()
    {
        foreach(var property in new[]{nameof(Control),nameof(Alt),nameof(Shift),nameof(Windows),nameof(HotkeyKey),nameof(HotkeyModifiers),nameof(HotkeyLetter),nameof(HotkeyLabel),nameof(IsAltOnlyShortcut)})
            PropertyChanged?.Invoke(this,new(property));
    }
    public bool TryCreate(AppSettings current, out AppSettings next)
    {
        next=current;
        if(Accent is not {Length:7} || Accent[0]!='#' || Accent.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF")>=0){Message=_text["AccentInvalid"];return false;}
        if (VoiceEnabled && (VoiceHotkeyModifiers == HotkeyModifiers && VoiceHotkeyKey == HotkeyKey))
        { Message = _text["VoiceShortcutConflict"]; return false; }
        if(!AppSettings.IsSupportedHotkey(HotkeyModifiers,_hotkeyKey)){Message=_text["ShortcutCaptureInvalid"];return false;}
        var exclusions=ExcludedPaths.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        if(exclusions.Length>100||exclusions.Any(path=>path.Length>32767||!System.IO.Path.IsPathFullyQualified(path))){Message=_text["ExcludedAppsInvalid"];return false;}
        if (!Enum.TryParse<SensitiveHistoryMode>(SensitiveMode, out var mode) || !Enum.IsDefined(mode))
            return false;
        int ttl=current.SensitiveHistorySeconds;
        if(mode==SensitiveHistoryMode.Temporary&&(!int.TryParse(SensitiveSeconds,out ttl)||ttl<5||ttl>300)){Message=_text["SensitiveTTLInvalid"];return false;}
        if(!int.TryParse(HistoryRetention,out int retention)||retention is not (-1 or 0 or 1 or 7 or 30)){Message=_text["HistoryRetentionInvalid"];return false;}
        next=(current with { ScreenshotEnabled=ScreenshotEnabled,ScreenshotHotkeyModifiers=ScreenshotHotkeyModifiers,ScreenshotHotkeyKey=ScreenshotHotkeyKey,ImageEditorPath=ImageEditorPath,OcrEnabled=OcrEnabled,OcrHotkeyModifiers=OcrHotkeyModifiers,OcrHotkeyKey=OcrHotkeyKey,VoiceEngine=VoiceEngine,VoiceEnabled=VoiceEnabled,VoiceQuickInsert=VoiceQuickInsert,VoiceLanguage=VoiceLanguage,VoiceDeviceName=VoiceDeviceName,VoiceHotkeyModifiers=VoiceHotkeyModifiers,VoiceHotkeyKey=VoiceHotkeyKey,TrayOpensQuick=TrayAction=="Quick",EnableEmoji=EnableEmoji,EnableSymbols=EnableSymbols,HistoryRetentionDays=retention,PersistPinned=PersistPinned,ExcludePasswordManagers=ExcludePasswordManagers, DetectPotentialPasswords=current.SensitiveMode==mode?current.DetectPotentialPasswords:true, SensitiveMode=mode, SensitiveHistorySeconds=ttl,ExcludedApplications=exclusions, Accent=Accent,Theme=Theme, WindowMaterial=WindowMaterial, Language=Language, HotkeyModifiers=HotkeyModifiers, HotkeyKey=_hotkeyKey, AutostartRequested=AutostartRequested }).Normalize();
        Message="";return true;
    }
}


