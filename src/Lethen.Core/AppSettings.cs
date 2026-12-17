namespace Lethen.Core;

public enum SensitiveHistoryMode { Ordinary, Skip, Temporary }

public sealed record SavedWindowPlacement(string Display,double Left,double Top,double Width,double Height,bool Maximized)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid => Display is {Length:>0 and <=32} &&
        double.IsFinite(Left) && Math.Abs(Left)<=100_000 && double.IsFinite(Top) && Math.Abs(Top)<=100_000 &&
        Width is >= 200 and <= 20_000 && Height is >= 200 and <= 20_000;
}

/// <summary>Portable preferences only. Never add clipboard contents or search queries here.</summary>
public sealed record AppSettings
{
    public const int CurrentSchemaVersion = 1;
    private const uint DefaultScreenshotHotkeyKey = 0x50; // P
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public string Theme { get; init; } = "System";
    public string WindowMaterial { get; init; } = "Solid";
    public string Language { get; init; } = "ru";
    public string SkippedUpdateVersion {get;init;}="";
    public string Accent { get; init; } = "#FF0A3D";
    public double QuickWidth { get; init; } = 380;
    public double QuickHeight { get; init; } = 520;
    public double LibraryWidth { get; init; } = 1080;
    public double LibraryHeight { get; init; } = 720;
    public SavedWindowPlacement? LibraryPlacement { get; init; }
    public SavedWindowPlacement? SettingsPlacement { get; init; }
    public SavedWindowPlacement? ScreenshotPlacement { get; init; }
    public uint HotkeyModifiers { get; init; } = 3;
    public uint HotkeyKey { get; init; } = 0x56;
    public bool ScreenshotEnabled { get; init; } = true;
    public uint ScreenshotHotkeyModifiers { get; init; } = 3;
    public uint ScreenshotHotkeyKey { get; init; } = DefaultScreenshotHotkeyKey;
    public string ImageEditorPath { get; init; } = "";
    public bool OcrEnabled { get; init; }
    public uint OcrHotkeyModifiers { get; init; } = 3;
    public uint OcrHotkeyKey { get; init; } = 0x54;
    public string VoiceEngine { get; init; } = "whisper";
    public bool VoiceEnabled { get; init; }
    public bool VoiceQuickInsert { get; init; }
    public string VoiceDeviceName { get; init; } = "";
    public string VoiceLanguage { get; init; } = "ru";
    public uint VoiceHotkeyModifiers { get; init; } = 3;
    public uint VoiceHotkeyKey { get; init; } = 0x20;
    public bool TrayOpensQuick { get; init; }
    public bool AutostartRequested { get; init; } = true;
    public bool AutostartConsentGiven { get; init; }
    public bool ExcludePasswordManagers { get; init; }
    public bool DetectPotentialPasswords { get; init; } = true;
    public SensitiveHistoryMode SensitiveMode { get; init; }
    public int SensitiveHistorySeconds { get; init; } = 30;
    public int HistoryRetentionDays { get; init; }
    // Legacy setting: pinning itself now authorizes storage; retained for settings compatibility.
    public bool PersistPinned { get; init; }
    public bool EnableEmoji {get;init;}=true;
    public bool EnableSymbols {get;init;}=true;
    public string[] SymbolRecentIds {get;init;}=[];
    public string[] SymbolFavoriteIds {get;init;}=[];
    public string[] ExcludedApplications { get; init; } = [];

    public AppSettings Normalize()
    {
        if (SchemaVersion != CurrentSchemaVersion)
            throw new NotSupportedException("SettingsSchemaUnsupported");

        var validKey = IsSupportedHotkey(HotkeyModifiers, HotkeyKey);
        var validScreenshotKey = IsSupportedHotkey(ScreenshotHotkeyModifiers, ScreenshotHotkeyKey);
        return this with
        {
            SkippedUpdateVersion = Version.TryParse(SkippedUpdateVersion,out var ignoredVersion)&&ignoredVersion.Build>=0&&ignoredVersion.Revision<0?ignoredVersion.ToString():"",
            ScreenshotHotkeyModifiers = validScreenshotKey ? ScreenshotHotkeyModifiers : 3,
            ScreenshotHotkeyKey = validScreenshotKey ? ScreenshotHotkeyKey : DefaultScreenshotHotkeyKey,
            ImageEditorPath = ImageEditorPath is {Length: >0 and <=32767} && Path.IsPathFullyQualified(ImageEditorPath) && string.Equals(Path.GetExtension(ImageEditorPath),".exe",StringComparison.OrdinalIgnoreCase) && !ImageEditorPath.StartsWith(@"\\",StringComparison.Ordinal) ? ImageEditorPath : "",
            OcrHotkeyModifiers = IsSupportedHotkey(OcrHotkeyModifiers,OcrHotkeyKey) ? OcrHotkeyModifiers : 3,
            OcrHotkeyKey = IsSupportedHotkey(OcrHotkeyModifiers,OcrHotkeyKey) ? OcrHotkeyKey : 0x54,
            VoiceEngine = VoiceEngine is "gigaam" or "whisper" ? VoiceEngine : "whisper",
            VoiceDeviceName = VoiceDeviceName is {Length: <= 64} ? VoiceDeviceName : "",
            VoiceLanguage = VoiceLanguage is "ru" or "en" or "auto" ? VoiceLanguage : "ru",
            VoiceHotkeyModifiers = IsSupportedHotkey(VoiceHotkeyModifiers, VoiceHotkeyKey) ? VoiceHotkeyModifiers : 3,
            VoiceHotkeyKey = IsSupportedHotkey(VoiceHotkeyModifiers, VoiceHotkeyKey) ? VoiceHotkeyKey : 0x20,
            SymbolRecentIds = NormalizeSymbolIds(SymbolRecentIds,32),
            SymbolFavoriteIds = NormalizeSymbolIds(SymbolFavoriteIds,256),
            Theme = Theme is "System" or "Light" or "Dark" ? Theme : "System",
            WindowMaterial = WindowMaterial is "Acrylic" ? "Acrylic" : "Solid",
            SensitiveMode = Enum.IsDefined(SensitiveMode) ? SensitiveMode : SensitiveHistoryMode.Skip,
            SensitiveHistorySeconds = Math.Clamp(SensitiveHistorySeconds, 5, 300),
            HistoryRetentionDays = HistoryRetentionDays is -1 or 0 or 1 or 7 or 30 ? HistoryRetentionDays : 0,
            Language = Language is "ru" or "en" ? Language : "ru",
            Accent = IsHexColor(Accent) ? Accent.ToUpperInvariant() : "#FF0A3D",
            QuickWidth = Clamp(QuickWidth, 320, 1920, 380),
            QuickHeight = Clamp(QuickHeight, 360, 1600, 520),
            LibraryWidth = Clamp(LibraryWidth, 720, 3840, 1080),
            LibraryHeight = Clamp(LibraryHeight, 480, 2160, 720),
            LibraryPlacement = LibraryPlacement is {IsValid:true} ? LibraryPlacement : null,
            SettingsPlacement = SettingsPlacement is {IsValid:true} ? SettingsPlacement : null,
            ScreenshotPlacement = ScreenshotPlacement is {IsValid:true} ? ScreenshotPlacement : null,
            ExcludedApplications = (ExcludedApplications ?? []).Where(x => !string.IsNullOrWhiteSpace(x) && x.Length <= 32767 && Path.IsPathFullyQualified(x)).Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToArray(),
            HotkeyModifiers = validKey ? HotkeyModifiers : 3,
            HotkeyKey = validKey ? HotkeyKey : 0x56
        };
    }

    // Persist only user modifiers. OS-reserved combinations can still fail registration.
    // F12 belongs to the debugger; bare modifier keys are not complete shortcuts.
    public static bool IsSupportedHotkey(uint modifiers, uint key) =>
        (modifiers & ~15u) == 0 && (modifiers != 0 || key is not (0x09 or 0x0D)) &&
        (key is 0x08 or 0x09 or 0x0D or 0x13 or 0x20 or >= 0x21 and <= 0x28 or 0x2C or 0x2D or 0x2E or 0x91 or
            >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0x60 and <= 0x6F or
            >= 0xBA and <= 0xC0 or >= 0xDB and <= 0xDF ||
         key is >= 0x70 and <= 0x87 && key != 0x7B);

    private static string[] NormalizeSymbolIds(string[]? ids,int limit)=>(ids??[]).Where(id=>id is {Length:>=3 and <=7}&&(id[0] is 'e' or 's')&&id.AsSpan(1).IndexOfAnyExcept("0123456789")<0).Distinct(StringComparer.Ordinal).Take(limit).ToArray();

    private static double Clamp(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static bool IsHexColor(string? value) =>
        value is { Length: 7 } && value[0] == '#' &&
        value.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;
}


