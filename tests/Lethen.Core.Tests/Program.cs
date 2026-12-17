using System.Text;
using Lethen.Core;
using Lethen.Storage;

var root = Path.Combine(Path.GetTempPath(), "Lethen-settings-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var passed = 0;
var failed = 0;
Run("Defaults do not authorize autostart or write files", () =>
{
    var dir = NewCase();
    var state = new PortableSettingsStore(dir).Load();
    Check(state.CanSave && state.Warning is null, "Default load failed");
    Check(!state.Settings.VoiceEnabled && !state.Settings.VoiceQuickInsert && !state.Settings.TrayOpensQuick && !state.Settings.AutostartConsentGiven && state.Settings.HistoryRetentionDays==0 && !state.Settings.PersistPinned, "Consent must be explicit");
    Check(state.Settings.SensitiveMode == SensitiveHistoryMode.Ordinary && !state.Settings.ExcludePasswordManagers, "Fresh installs use ordinary recording");
    Check(state.Settings.ScreenshotHotkeyModifiers == 3 && state.Settings.ScreenshotHotkeyKey == 0x50, "Fresh installs use Ctrl+Alt+P for screenshots");
    Check(Directory.GetFileSystemEntries(dir).Length == 0, "Load wrote a file");
});
Run("Legacy secret preferences migrate without weakening protection", () =>
{
    var dir = NewCase();
    var path = Path.Combine(dir, "settings.json");
    File.WriteAllText(path, """{"schemaVersion":1,"allowSensitiveHistory":true,"detectPotentialPasswords":false,"sensitiveHistorySeconds":45,"excludePasswordManagers":true}""");
    var store = new PortableSettingsStore(dir);
    var state = store.Load();
    Check(state.CanSave && state.Settings.SensitiveMode == SensitiveHistoryMode.Temporary &&
        !state.Settings.DetectPotentialPasswords && state.Settings.SensitiveHistorySeconds == 45 &&
        state.Settings.ExcludePasswordManagers, "Legacy temporary preferences changed");
    Check(store.Save(state.Settings with { SensitiveMode = SensitiveHistoryMode.Ordinary }).Success, "Cannot save mode");
    Check(new PortableSettingsStore(dir).Load().Settings.SensitiveMode == SensitiveHistoryMode.Ordinary,
        "Explicit ordinary mode was mistaken for a legacy setting");
    var other = NewCase();
    File.WriteAllText(Path.Combine(other, "settings.json"), """{"schemaVersion":1,"allowSensitiveHistory":false}""");
    Check(new PortableSettingsStore(other).Load().Settings.SensitiveMode == SensitiveHistoryMode.Skip,
        "Legacy skip preference changed");
});
Run("Round-trip and atomic subsequent save", () =>
{
    var dir = NewCase();
    var store = new PortableSettingsStore(dir);
    var desired = new AppSettings { Theme = "Dark", Language = "en", VoiceEnabled = true, VoiceHotkeyModifiers = 2, VoiceHotkeyKey = 0x20, VoiceDeviceName = "synthetic test microphone", VoiceLanguage = "en", TrayOpensQuick = true, QuickWidth = 480, HistoryRetentionDays=7, PersistPinned=true, ScreenshotHotkeyKey=0x53 };
    Check(store.Save(desired).Success, "First save failed");
    Check(store.Save(desired with { QuickWidth = 640 }).Success, "Replacement failed");
    var loaded = new PortableSettingsStore(dir).Load();
    Check(loaded.Settings == desired with { QuickWidth = 640 }, "Round-trip mismatch");
    Check(Directory.GetFiles(dir).Select(Path.GetFileName).SequenceEqual(["settings.json"]),
        "Unexpected files");
});
Run("Malformed JSON remains untouched", () =>
{
    var dir = NewCase();
    var path = Path.Combine(dir, "settings.json");
    File.WriteAllText(path, "{broken", Encoding.UTF8);
    var before = File.ReadAllBytes(path);
    var store = new PortableSettingsStore(dir);
    Check(!store.Load().CanSave, "Malformed settings allowed saves");
    Check(!store.Save(new AppSettings()).Success, "Malformed settings overwritten");
    Check(before.SequenceEqual(File.ReadAllBytes(path)), "Original changed");
});
Run("Invalid schema value types fail safely", () =>
{
    foreach (var json in new[] { "{\"schemaVersion\":\"1\"}", "{\"schemaVersion\":null}", "{}", "[]", "null" })
    {
        var dir = NewCase();
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, json);
        var store = new PortableSettingsStore(dir);
        Check(!store.Load().CanSave && !store.Save(new AppSettings()).Success, "Invalid schema accepted");
        Check(File.ReadAllText(path) == json, "Invalid schema file changed");
    }
});
Run("Newer schema remains untouched", () =>
{
    var dir = NewCase();
    var path = Path.Combine(dir, "settings.json");
    File.WriteAllText(path, "{\"schemaVersion\":99,\"future\":\"keep\"}");
    var before = File.ReadAllBytes(path);
    var store = new PortableSettingsStore(dir);
    Check(store.Load().Warning == "SettingsSchemaUnsupported", "Schema not rejected");
    Check(!store.Save(new AppSettings()).Success, "Future settings overwritten");
    Check(before.SequenceEqual(File.ReadAllBytes(path)), "Original changed");
});
Run("Oversized settings cannot be loaded or overwritten", () =>
{
    var dir = NewCase();
    var path = Path.Combine(dir, "settings.json");
    File.WriteAllText(path, new string(' ', 65537));
    var store = new PortableSettingsStore(dir);
    Check(!store.Load().CanSave && !store.Save(new AppSettings()).Success, "Size limit bypass");
    Check(new FileInfo(path).Length == 65537, "Oversized file changed");
});
Run("Invalid dimensions, theme and hotkey are normalized without adding consent", () =>
{
    var result = new AppSettings
    {
        Theme = "unknown", Language = "xx", Accent = "bad",
        QuickWidth = double.NaN, QuickHeight = -100, LibraryWidth = double.PositiveInfinity,
        LibraryHeight = 999999, HotkeyModifiers = 16, HotkeyKey = 0x56
    }.Normalize();
    Check(result.Theme == "System" && result.Language == "ru" && result.Accent == new AppSettings().Accent,
        "Appearance validation failed");
    Check(result.QuickWidth == 380 && result.QuickHeight == 360 &&
          result.LibraryWidth == 1080 && result.LibraryHeight == 2160, "Size validation failed");
    Check(result.HotkeyModifiers == 3 && result.HotkeyKey == 0x56, "Reserved hotkey accepted");
    Check(!result.AutostartConsentGiven, "Normalization granted consent");
    Check(AppSettings.IsSupportedHotkey(8,0x56), "Win+V cannot be represented"); Check(AppSettings.IsSupportedHotkey(2,0x2D), "Ctrl+Insert cannot be represented"); Check(!AppSettings.IsSupportedHotkey(16,0x56), "Unsupported modifier bit accepted");
    Check(AppSettings.IsSupportedHotkey(0,0x41)&&AppSettings.IsSupportedHotkey(0,0x2C)&&AppSettings.IsSupportedHotkey(15,0x2C),
        "Single keys and Print Screen with optional modifiers must be accepted");
    Check(!AppSettings.IsSupportedHotkey(0,0)&&!AppSettings.IsSupportedHotkey(0,0x11)&&!AppSettings.IsSupportedHotkey(0,0x1B),
        "An empty shortcut, a modifier and the recorder's cancel key cannot be assigned alone");
    Check(!AppSettings.IsSupportedHotkey(0,0x09)&&!AppSettings.IsSupportedHotkey(0,0x0D)&&
        AppSettings.IsSupportedHotkey(2,0x09)&&AppSettings.IsSupportedHotkey(2,0x0D),
        "Tab and Enter remain available for normal navigation unless a modifier is chosen");
    Check(!AppSettings.IsSupportedHotkey(3, 0x7B), "Reserved F12 accepted");
});
Run("Single-key shortcuts survive a portable settings round trip", () =>
{
    var store = new PortableSettingsStore(NewCase());
    var wanted = new AppSettings
    {
        HotkeyModifiers=0,HotkeyKey=0x7C,
        ScreenshotHotkeyModifiers=0,ScreenshotHotkeyKey=0x2C,
        OcrHotkeyModifiers=0,OcrHotkeyKey=0x7D,
        VoiceHotkeyModifiers=0,VoiceHotkeyKey=0x7E
    };
    Check(store.Save(wanted).Success,"Could not save the single-key shortcuts");
    var saved=store.Load().Settings;
    Check((saved.HotkeyModifiers,saved.HotkeyKey)==(0u,0x7Cu)&&
        (saved.ScreenshotHotkeyModifiers,saved.ScreenshotHotkeyKey)==(0u,0x2Cu)&&
        (saved.OcrHotkeyModifiers,saved.OcrHotkeyKey)==(0u,0x7Du)&&
        (saved.VoiceHotkeyModifiers,saved.VoiceHotkeyKey)==(0u,0x7Eu),"A single-key shortcut changed on reload");
});
Run("Read-only settings preserve previous content on failed save", () =>
{
    var dir = NewCase();
    var store = new PortableSettingsStore(dir);
    Check(store.Save(new AppSettings()).Success, "Setup failed");
    var path = Path.Combine(dir, "settings.json");
    var before = File.ReadAllBytes(path);
    File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
    try
    {
        Check(!store.Save(new AppSettings { Theme = "Dark" }).Success, "Read-only save succeeded");
        Check(before.SequenceEqual(File.ReadAllBytes(path)), "Failed save changed original");
    }
    finally { File.SetAttributes(path, FileAttributes.Normal); }
});
Run("External edit cannot be overwritten", () =>
{
    var dir = NewCase();
    var store = new PortableSettingsStore(dir);
    Check(store.Save(new AppSettings()).Success, "Setup failed");
    var path = Path.Combine(dir, "settings.json");
    File.WriteAllText(path, "{\"schemaVersion\":1,\"theme\":\"Dark\"}");
    var before = File.ReadAllBytes(path);
    Check(store.Save(new AppSettings()).Error == "SettingsChangedExternally", "External edit lost");
    Check(before.SequenceEqual(File.ReadAllBytes(path)), "External content changed");
});
Run("Missing portable folder does not create a fallback", () =>
{
    var dir = Path.Combine(NewCase(), "missing");
    var store = new PortableSettingsStore(dir);
    Check(!store.Load().CanSave && !store.Save(new AppSettings()).Success, "Invalid root accepted");
    Check(!Directory.Exists(dir), "Implicit directory created");
});
Run("Failure while original file is locked preserves contents", () =>
{
    var dir = NewCase();
    var store = new PortableSettingsStore(dir);
    Check(store.Save(new AppSettings()).Success, "Setup failed");
    var path = Path.Combine(dir, "settings.json");
    var before = File.ReadAllBytes(path);
    using (var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        Check(!store.Save(new AppSettings { Theme = "Dark" }).Success, "Locked save succeeded");
    Check(before.SequenceEqual(File.ReadAllBytes(path)), "Locked original changed");
});
Console.WriteLine($"Results: {passed} passed, {failed} failed.");
Console.WriteLine("Synthetic test artifacts: " + root);
return failed == 0 ? 0 : 1;

string NewCase()
{
    var path = Path.Combine(root, Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(path);
    return path;
}
void Run(string name, Action action)
{
    try { action(); passed++; Console.WriteLine("PASS " + name); }
    catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
}
static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}


