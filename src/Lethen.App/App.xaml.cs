using System.IO;
using System.ComponentModel;
using System.Windows;
using Microsoft.Win32;
using Lethen.Core;
using Lethen.Storage;
using Lethen.Windows;
using Lethen.App.Services;
using Lethen.App.ViewModels;
using Lethen.App.Views;

namespace Lethen.App;
public partial class App : Application
{
    static App()
    {
        // Paint selection behind glyphs. The legacy adorner paints an opaque
        // SelectionBrush over the text and ignores SelectionTextBrush.
        AppContext.SetSwitch("Switch.System.Windows.Controls.Text.UseAdornerForTextboxSelectionRendering", false);
    }
    private readonly bool _enableClipboard;
    private readonly MemoryHistoryStore _history = new();
    private volatile CapturePolicy _capturePolicy = new(Array.Empty<string>());
    private ClipboardService? _clipboard;
    private HistoryPersistence? _persistence;
    private System.Windows.Threading.DispatcherTimer? _retentionTimer;
    private nint _pasteTarget;
    private uint _pasteTargetPid;
    private ClipboardService.PasteField? _pasteField;
    private System.Windows.Threading.DispatcherTimer? _sensitiveTimer;
    private bool _operationBusy;
    private string _captureStatusKey = "CaptureActive";
    public MemoryHistoryStore History => _history;
    public App() : this(true) { }
    public App(bool enableClipboard) { _enableClipboard=enableClipboard; }
    public string PortableDirectory {get;private set;}=AppContext.BaseDirectory;
    internal bool ProfilesEnabled => _enableClipboard;
    internal bool UsingUnprotectedProfile {get;private set;}
    internal bool HistoryIsProtected => _persistence?.IsProtected == true;
    internal bool StartsWithoutProfilePassword {get;private set;}
    internal string? CurrentProfileName {get;private set;}
    private string? _profileDirectory;
    private bool _restartForProfiles;
    private LocalProfile? _deleteAfterClose;
    private SingleInstance? _instance;
    private NativeShell? _shell;
    private PortableSettingsStore? _store;
    private ShellViewModel _model = null!;
    private QuickWindow? _quick;
    private LibraryWindow? _library;
    private SettingsWindow? _settingsWindow;
    private volatile bool _exiting;
    private string? _warningKey;
    private bool _hotkeyAvailable;
    private readonly object _clipboardEntryGate=new();
    private Guid _clipboardEntry;
    private uint _clipboardEntrySequence;
    public AppSettings Settings { get; private set; } = new();
    public Services.Localization Text { get; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            int updatePreview=Array.IndexOf(e.Args,"--preview-update");
            if(updatePreview>=0){ShowUpdatePreview(e.Args[(updatePreview+1)..]);return;}
            if(e.Args.Contains("--verify-package")){Shutdown(VerifyPackage());return;}
            if(!_enableClipboard){PortableDirectory=Path.Combine(Path.GetTempPath(),"Lethen-app-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(PortableDirectory);}
            if(_enableClipboard)_instance=new SingleInstance();
            if(_instance is {IsPrimary:false})
            {
                MessageBox.Show("Закройте запущенный Lethen через трей. / Exit the running Lethen from the tray first.","Lethen");
                Shutdown(); return;
            }
            if(ProfilesEnabled)
            {
                PortableDirectory=ProfileCatalog.ResolveRoot(AppContext.BaseDirectory);
                _profileDirectory=PortableDirectory;
                Directory.CreateDirectory(PortableDirectory);
            }
            EncryptedHistoryStore? encrypted=null;
            if(ProfilesEnabled&&!SelectProfile(e.Args.Contains("--profiles"),out encrypted)){Shutdown();return;}
            _persistence=new HistoryPersistence(_history,PortableDirectory,ClipboardPayloadValidator.TryValidateAndDescribe,encryptedStore:encrypted);
            _store=new PortableSettingsStore(PortableDirectory);
            var loaded=_store.Load();
            Settings=loaded.Settings;
            _ = Services.VoiceModule.FinishPendingRemovalsAsync(PortableDirectory);
            _ = Services.OcrModule.FinishPendingRemovalAsync(PortableDirectory);
            _capturePolicy=new CapturePolicy(Settings.ExcludedApplications,Settings.ExcludePasswordManagers);
            _history.ConfigureSecurity(Settings);
            _warningKey=loaded.Warning;
            Text.Apply(Settings.Language);
            ThemeService.Apply(Settings);
            _persistence.Configure(Settings);
            _persistence.StateChanged+=PersistenceChanged;
            _model=new ShellViewModel(_history,ShowQuick,ShowLibrary,ShowSettings,RequestExit,
                ()=>_ = TransferSelectedAsync(false,false),()=>_ = TransferSelectedAsync(true,false),
                ()=>_ = TransferSelectedAsync(true,true),TogglePause,ClearHistory,value=>_ = TransferSymbolAsync(value),SaveSymbolPreferences);
            _model.TextEdited+=(original,updated)=>_ = UpdateEditedClipboardAsync(updated);
            _model.ConfigureModules(Settings);
            _history.Changed+=HistoryTimersChanged;
            _shell=new NativeShell(Path.Combine(AppContext.BaseDirectory,"Assets","Tray.ico"));
            _shell.RecordHotkey=(modifiers,key)=>_settingsWindow?.TryRecordRegisteredShortcut(modifiers,key)==true;
            RefreshAccentTrayIcon();
            _shell.VoiceRequested += async () => await ToggleVoiceAsync();
            _shell.ScreenshotRequested += async () => await ToggleScreenshotAsync();
            _shell.OcrRequested += async () => await ToggleOcrAsync();
            _shell.PickerCancelRequested += () => { if(CancelScreenshotSelection())return; if(CancelOcr())return; if (_voiceWindow is not null) _voiceWindow.Close(); else _quick?.Hide(); };
            _shell.QuickViewRequested+=ShowQuick;
            _shell.TrayClickRequested+=()=> { if(Settings.TrayOpensQuick) ShowQuick(); else ShowLibrary(); };
            _shell.LibraryRequested+=ShowLibrary;
            _shell.SettingsRequested+=()=>ShowSettings(fromTray:true);
            _shell.PauseRequested+=TogglePause;
            _shell.ClearRequested+=ClearHistory;
            _shell.ExitRequested+=RequestExit;
            if(_instance is not null)_instance.ActivationRequested+=ShowQuick;
            _hotkeyAvailable=_shell.TrySetHotkey(Settings.HotkeyModifiers,Settings.HotkeyKey,out _);
            if (!_shell.TrySetVoiceHotkey(Settings.VoiceEnabled, Settings.VoiceHotkeyModifiers, Settings.VoiceHotkeyKey)) _warningKey = "VoiceShortcutConflict";
            if(OcrHotkeyConflicts(Settings)||!_shell.TrySetOcrHotkey(Settings.OcrEnabled,Settings.OcrHotkeyModifiers,Settings.OcrHotkeyKey))_warningKey="OcrShortcutConflict";
            if(ScreenshotHotkeyConflicts(Settings)||!_shell.TrySetScreenshotHotkey(Settings.ScreenshotEnabled,Settings.ScreenshotHotkeyModifiers,Settings.ScreenshotHotkeyKey))_warningKey="ShotShortcutConflict";
            RefreshLabels();
            UpdateRetentionTimer();
            SystemEvents.UserPreferenceChanged+=PreferenceChanged;
            SystemEvents.PowerModeChanged+=MaterialPowerChanged;
            SystemParameters.StaticPropertyChanged+=SystemParameterChanged;
            if(_enableClipboard)
            {
                _clipboard=new ClipboardService(sourceAllowed:path=>!_capturePolicy.IsExcluded(path));
                _clipboard.Captured+=snapshot=>
                {
                    if(_exiting || _clipboard.IsPaused) return;
                    bool accepted=_history.Add(snapshot);
                    if(accepted){var entry=_history.Entries.FirstOrDefault(entry=>SameFormats(entry.Formats,snapshot.Formats));if(entry is not null)RememberClipboardEntry(entry.Id,snapshot.Sequence);}
                    if(_exiting) return;
                    Dispatcher.BeginInvoke(()=> { if(!_exiting) { _captureStatusKey=accepted?"CaptureActive":"CaptureSkipped"; RefreshLabels(); UpdateSensitiveTimer(); } });
                };
                _clipboard.StatusChanged+=key=>Dispatcher.BeginInvoke(()=> { if(!_exiting) { _captureStatusKey=key; RefreshLabels(); } });
            }
            else _captureStatusKey="CaptureDisabledForTest";
            RefreshLabels();
            if(_enableClipboard)StartUpdateChecks();
            // Autostart remains an explicit, confirmed user action.
            if(!e.Args.Contains("--background") || !_shell.IsTrayAvailable || !_hotkeyAvailable || _warningKey is not null || _persistence.Error is not null) ShowLibrary();
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            if (!_enableClipboard)
            {
                Console.Error.WriteLine(ex);
                Shutdown(1);
                return;
            }
            MessageBox.Show("Не удалось запустить Lethen. / Lethen could not start.\n"+ex.GetType().Name,"Lethen",MessageBoxButton.OK,MessageBoxImage.Error);
            Shutdown(1);
        }
    }
    private void MaterialPowerChanged(object sender,PowerModeChangedEventArgs e)
    {
        if(!_exiting&&!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(()=>{if(!_exiting)ThemeService.Apply(Settings);});
    }
    private void PreferenceChanged(object sender,UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(()=>ThemeService.Apply(Settings));
    private void PersistenceChanged()=>Dispatcher.BeginInvoke(()=>{if(!_exiting)RefreshLabels();});
    private void HistoryTimersChanged()=>Dispatcher.BeginInvoke(()=>{if(!_exiting)UpdateSensitiveTimer();});
    private void SystemParameterChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName==nameof(SystemParameters.HighContrast)) Dispatcher.BeginInvoke(()=>ThemeService.Apply(Settings));
    }
    private void RefreshLabels()
    {
        _shell?.SetMenuLabels("Quick View",Text["Library"],Text["Settings"],Text["Exit"]);
        _model.Shortcut=(_hotkeyAvailable? ShortcutText(Settings):Text["ShortcutConflict"]);
        var warning=_warningKey??_persistence?.Error;
        string statusKey = warning ?? (_shell is { IsTrayAvailable: false } ? "TrayUnavailable" : _captureStatusKey);
        string status = Text[statusKey];
        _model.Status = statusKey switch
        {
            "CaptureActive" or "CapturePaused" => "",
            _ when status == statusKey => Text["ClipboardUnavailable"],
            _ => status
        };
        string historyMode=Settings.HistoryRetentionDays switch
        {
            0 => Text["StatusHistorySession"],
            _ when _persistence?.IsActive != true => Text["StatusHistoryUnavailable"],
            -1 => Text["StatusHistoryForever"],
            1 => Text["StatusHistoryDay"],
            _ => string.Format(Text["StatusHistoryDays"],Settings.HistoryRetentionDays)
        };
        string recording=Text[_clipboard?.IsPaused==true?"StatusPaused":"StatusRecording"];
        _model.HistoryMode=$"{historyMode} · {recording}";
        _model.IsPaused=_clipboard?.IsPaused??false;
        _model.PauseLabel=Text[_model.IsPaused?"ResumeCapture":"PauseCapture"];
        _shell?.SetHistoryMenuLabels(_model.PauseLabel,Text["ClearHistory"]);
    }
    public static string ShortcutText(AppSettings s) => ShortcutLabel.Format(s.HotkeyModifiers,s.HotkeyKey);

    public void ShowQuick()
    {
        if(_exiting) return;
        if(_quick is null)
        {
            _quick=new QuickWindow(_enableClipboard) { DataContext=_model,Width=Settings.QuickWidth,Height=Settings.QuickHeight };
            _quick.IsVisibleChanged+=(_,_)=> { if(_quick is {IsVisible:false} q && !_exiting) SaveQuickDimensions(q); UpdatePickerEscape(); };
        }
        if(_quick.IsVisible) { _quick.Hide(); return; }
        _pasteTarget=ClipboardService.GetTargetWindow();
        if(_pasteTarget!=0)
        {
            GetWindowThreadProcessId(_pasteTarget,out uint process);
            if(process==(uint)Environment.ProcessId) _pasteTarget=_shell?.LastExternalForeground??0;
        }
        GetWindowThreadProcessId(_pasteTarget,out _pasteTargetPid);
        _pasteField=ClipboardService.RememberFocusedField(_pasteTarget);
        _model.QuickPasteMessage="";
        _model.ResetSearch();
        WindowPlacement.PlaceNearCursor(_quick);
        _quick.Show(); ThemeService.ApplyWindow(_quick); _model.RequestScrollToTop();
    }
    public void ShowLibrary()
    {
        if(_exiting) return;
        _model.ActivateLibrary();
        RememberPasteTarget();
        _quick?.Hide();
        if(_library is null)
        {
            var window=new LibraryWindow { DataContext=_model,Width=Settings.LibraryWidth,Height=Settings.LibraryHeight };
            if(CurrentProfileName is {} profileName)window.Title=$"Lethen · {profileName}";
            _library=window;
            window.Closed+=(_,_)=>_library=null;
            if(!WindowPlacement.Restore(window,Settings.LibraryPlacement))WindowPlacement.PlaceNearForeground(window);
            RememberWindow(window,Settings.LibraryPlacement,(settings,placement)=>settings with{LibraryPlacement=placement});
        }
        _library.Show(); ThemeService.ApplyWindow(_library);
        if(_library.WindowState==WindowState.Minimized) _library.WindowState=WindowState.Normal;
        _library.Activate();
    }
    public void ShowSettings() => ShowSettings(fromTray:false);

    private void ShowSettings(bool fromTray)
    {
        if(_exiting) return;
        _quick?.Hide();
        if(_settingsWindow is null)
        {
            _settingsWindow=new SettingsWindow(this);
            _settingsWindow.Closed+=(_,_)=>_settingsWindow=null;
            if(!WindowPlacement.Restore(_settingsWindow,Settings.SettingsPlacement))
            {
                if(!fromTray&&_library is {IsVisible:true})_settingsWindow.Owner=_library;
                else
                {
                    _settingsWindow.WindowStartupLocation=WindowStartupLocation.Manual;
                    WindowPlacement.PlaceNearCursor(_settingsWindow);
                }
            }
            RememberWindow(_settingsWindow,Settings.SettingsPlacement,(settings,placement)=>settings with{SettingsPlacement=placement});
        }
        _settingsWindow.Show(); ThemeService.ApplyWindow(_settingsWindow); WindowPlacement.BringToFront(_settingsWindow);
    }
    internal void RememberWindow(Window window,SavedWindowPlacement? prior,Func<AppSettings,SavedWindowPlacement,AppSettings> update)
    {
        var normalBounds=prior;
        bool maximized=window.WindowState==WindowState.Maximized;
        bool restoring=false;
        void RememberBounds()
        {
            if(!maximized&&!restoring&&WindowPlacement.ReadNormalPlacement(window) is {IsValid:true} placement)normalBounds=placement;
        }
        window.ContentRendered+=(_,_)=>RememberBounds();
        window.LocationChanged+=(_,_)=>RememberBounds();
        window.SizeChanged+=(_,_)=>RememberBounds();
        window.StateChanged+=(_,_)=>
        {
            if(window.WindowState==WindowState.Minimized)return;
            if(window.WindowState==WindowState.Maximized)
            {
                maximized=true;
                return;
            }
            if(!maximized)return;
            maximized=false;
            restoring=true;
            window.Dispatcher.InvokeAsync(()=>
            {
                if(window.IsVisible&&window.WindowState==WindowState.Normal&&normalBounds is {IsValid:true} saved&&WindowPlacement.HasMaximizedSize(window))
                    WindowPlacement.Restore(window,saved with{Maximized=false});
                restoring=false;
                RememberBounds();
            },System.Windows.Threading.DispatcherPriority.Loaded);
        };
        window.Closed+=(_,_) =>
        {
            if(normalBounds is not null)SaveWindowSettings(update(Settings,normalBounds with{Maximized=maximized}));
        };
    }
    private void SaveQuickDimensions(Window window)
    {
        double width=window.WindowState==WindowState.Normal?window.Width:window.RestoreBounds.Width;
        double height=window.WindowState==WindowState.Normal?window.Height:window.RestoreBounds.Height;
        var next=(Settings with {QuickWidth=width,QuickHeight=height}).Normalize();
        if(next.QuickWidth==Settings.QuickWidth&&next.QuickHeight==Settings.QuickHeight)return;
        SaveWindowSettings(next);
    }
    private void SaveWindowSettings(AppSettings next)
    {
        if(next==Settings||_store is null)return;
        Settings=next;
        var result=_store.Save(Settings);
        if(!result.Success) _warningKey=result.Error;
        RefreshLabels();
    }
    internal bool RefreshAccentTrayIcon()=>AccentIcons.TrayIcon is {} icon && _shell is not null && _shell.TrySetIcon(icon);

    public bool ApplySettings(AppSettings next,out string message)
    {
        message="";
        next=next.Normalize();
        if(ScreenshotHotkeyConflicts(next)){message=Text["ShotShortcutConflict"];return false;}
        if(OcrHotkeyConflicts(next)){message=Text["OcrShortcutConflict"];return false;}
        if(!_shell!.TrySetHotkey(next.HotkeyModifiers,next.HotkeyKey,out _))
        { message=Text["ShortcutConflict"]; return false; }
        if (!_shell.TrySetVoiceHotkey(next.VoiceEnabled, next.VoiceHotkeyModifiers, next.VoiceHotkeyKey))
        {
            _shell.TrySetHotkey(Settings.HotkeyModifiers, Settings.HotkeyKey, out _);
            message = Text["VoiceShortcutConflict"];
            return false;
        }
        if(!_shell.TrySetOcrHotkey(next.OcrEnabled,next.OcrHotkeyModifiers,next.OcrHotkeyKey))
        {
            _shell.TrySetHotkey(Settings.HotkeyModifiers,Settings.HotkeyKey,out _);
            _shell.TrySetVoiceHotkey(Settings.VoiceEnabled,Settings.VoiceHotkeyModifiers,Settings.VoiceHotkeyKey);
            message=Text["OcrShortcutConflict"];return false;
        }
        if(!_shell.TrySetScreenshotHotkey(next.ScreenshotEnabled,next.ScreenshotHotkeyModifiers,next.ScreenshotHotkeyKey)){
            _shell.TrySetHotkey(Settings.HotkeyModifiers,Settings.HotkeyKey,out _);_shell.TrySetVoiceHotkey(Settings.VoiceEnabled,Settings.VoiceHotkeyModifiers,Settings.VoiceHotkeyKey);_shell.TrySetOcrHotkey(Settings.OcrEnabled,Settings.OcrHotkeyModifiers,Settings.OcrHotkeyKey);message=Text["ShotShortcutConflict"];return false;
        }
        if(!next.ScreenshotEnabled)CancelScreenshotSelection();
        if(!next.OcrEnabled)CancelOcr();
        if (!next.VoiceEnabled) _voiceWindow?.Close();
        _hotkeyAvailable=true;
        Settings=next;
        _capturePolicy=new CapturePolicy(Settings.ExcludedApplications,Settings.ExcludePasswordManagers);
        _history.ConfigureSecurity(Settings);
        _persistence?.Configure(Settings);
        var result=_store!.Save(Settings);
        _warningKey=result.Success?null:result.Error;
        Text.Apply(Settings.Language); ThemeService.Apply(Settings); _model.ConfigureModules(Settings); _model.Refresh(); RefreshLabels(); UpdateSensitiveTimer(); UpdateRetentionTimer();
        // On a read-only folder settings apply to this process and the warning remains visible.
        return true;
    }
    public void TogglePause()
    {
        if(_clipboard is null) return;
        _clipboard.SetPaused(!_clipboard.IsPaused);
        _captureStatusKey=_clipboard.IsPaused?"CapturePaused":"CaptureActive";
        RefreshLabels();
    }
    public void ClearHistory()
    {
        var removed=_history.Entries.Where(x=>!x.IsProtected).Select(x=>x.Id).ToHashSet();
        if(_quick is {IsVisible:true})_quick.AnimateClear(removed);
        if(_library is {IsVisible:true})_library.AnimateClear(removed);
        _history.Clear();
        _captureStatusKey="HistoryCleared";
        RefreshLabels();
    }
    private async Task TransferSelectedAsync(bool paste,bool plain)
    {
        var entry=_model.Selected?.Entry;
        if(entry is null || _clipboard is null || _operationBusy) return;
        _history.PurgeExpired();
        if(!_history.Entries.Any(x=>x.Id==entry.Id)) return;
        uint before=_clipboard.LastRestoredSequence;
        await TransferFormatsAsync(entry.Formats,paste,plain);
        uint after=_clipboard.LastRestoredSequence;
        if(after!=0&&after!=before&&after==_clipboard.CurrentSequence){RememberClipboardEntry(entry.Id,after);if(!paste){_history.RecordCopy(entry);_model.ConfirmCopied(entry.Id);}}
    }
    private Task TransferSymbolAsync(string value)=>TransferFormatsAsync(new Dictionary<string,byte[]>{{"UnicodeText",System.Text.Encoding.Unicode.GetBytes(value+"\0")}},_quick?.IsVisible==true,false);
    private void SaveSymbolPreferences(string[] recent,string[] favorites)
    {
        Settings=(Settings with{SymbolRecentIds=recent,SymbolFavoriteIds=favorites}).Normalize();
        var saved=_store!.Save(Settings);_warningKey=saved.Error;RefreshLabels();
    }
    private static bool SameFormats(IReadOnlyDictionary<string,byte[]> first,IReadOnlyDictionary<string,byte[]> second)=>first.Count==second.Count&&first.All(pair=>second.TryGetValue(pair.Key,out var bytes)&&pair.Value.AsSpan().SequenceEqual(bytes));
    private void RememberClipboardEntry(Guid id,uint sequence){lock(_clipboardEntryGate){if(sequence!=0&&_clipboard?.CurrentSequence==sequence){_clipboardEntry=id;_clipboardEntrySequence=sequence;}}}
    private async Task UpdateEditedClipboardAsync(HistoryEntry updated)
    {
        if(_clipboard is null||_operationBusy||_exiting)return;
        uint sequence;
        lock(_clipboardEntryGate){if(_clipboardEntry!=updated.Id)return;sequence=_clipboardEntrySequence;}
        if(sequence==0||_clipboard.CurrentSequence!=sequence)return;
        _operationBusy=true;
        try{
            if(await _clipboard.RestoreAsync(updated.Formats,false,sequence))RememberClipboardEntry(updated.Id,_clipboard.LastRestoredSequence);
            else if(_clipboard.CurrentSequence==sequence){_captureStatusKey="ClipboardWriteFailed";RefreshLabels();}
        }catch(Exception ex) when(ex is not OutOfMemoryException){_captureStatusKey="ClipboardWriteFailed";RefreshLabels();}
        finally{_operationBusy=false;}
    }
    private async Task TransferFormatsAsync(IReadOnlyDictionary<string,byte[]> formats,bool paste,bool plain)
    {
        if(_clipboard is null||_operationBusy)return;
        _operationBusy=true;
        _model.QuickPasteMessage="";
        try
        {
            if(!await _clipboard.RestoreAsync(formats,plain))
            { _captureStatusKey="ClipboardWriteFailed"; _model.QuickPasteMessage=Text[_captureStatusKey]; RefreshLabels(); return; }
            bool inserted=false;
            string? pasteFailure=null;
            if(paste)
            {
                bool fromQuick=_quick?.IsVisible==true;
                bool fromLibrary=_library?.IsVisible==true;
                if(_pasteTarget==0){_pasteTarget=_shell?.LastExternalForeground??0;GetWindowThreadProcessId(_pasteTarget,out _pasteTargetPid);}
                // Keep our foreground window until PasteAsync validates and
                // activates the remembered target. Hiding first lets Windows
                // activate an unrelated window and correctly trips its safety gate.
                var attempt=await _clipboard.PasteWithResultAsync(_pasteTarget,_pasteTargetPid,_pasteField);
                inserted=attempt.Success;
                pasteFailure=attempt.Reason;
                if(!inserted)_model.QuickPasteMessage=Text[attempt.Reason??"CopiedManual"];
                if(inserted){_quick?.Hide();_library?.Hide();}
                if(!inserted&&attempt.Reason is not ("PasteFocusChanged" or "PasteCancelled")){
                    if(fromQuick&&_quick is not null){_quick.Show();}
                    else if(fromLibrary&&_library is not null){_library.Show();_library.Activate();}
                }
            }
            _captureStatusKey=paste?(inserted?"PasteSent":pasteFailure??"CopiedManual"):"CopiedItem";
            RefreshLabels();
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        { _captureStatusKey="ClipboardWriteFailed"; RefreshLabels(); }
        finally { _operationBusy=false; }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window,out uint processId);

    private void RememberPasteTarget()
    {
        var target=ClipboardService.GetTargetWindow();
        GetWindowThreadProcessId(target,out uint pid);
        _pasteTarget=pid!=(uint)Environment.ProcessId?target:_shell?.LastExternalForeground??0;
        GetWindowThreadProcessId(_pasteTarget,out _pasteTargetPid);
        _pasteField=ClipboardService.RememberFocusedField(_pasteTarget);
    }
    private void UpdateSensitiveTimer()
    {
        if(_exiting)return;
        if(Settings.SensitiveMode!=SensitiveHistoryMode.Temporary||!_history.Entries.Any(x=>x.IsSensitive&&!x.IsProtected)){_sensitiveTimer?.Stop();return;}
        if(_sensitiveTimer is null)
        {
            _sensitiveTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
            _sensitiveTimer.Tick+=(_,_)=>{_history.PurgeExpired();if(!_history.Entries.Any(x=>x.IsSensitive&&!x.IsProtected))_sensitiveTimer.Stop();};
        }
        _sensitiveTimer.Start();
    }
    private void UpdateRetentionTimer()
    {
        if(_exiting||_persistence?.IsActive!=true){_retentionTimer?.Stop();return;}
        if(_retentionTimer is null){
            _retentionTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMinutes(1)};
            _retentionTimer.Tick+=(_,_)=>{if(_persistence?.IsActive==true)_history.PurgeRetention(Settings.HistoryRetentionDays);};
        }
        _retentionTimer.Start();
    }
    public string GetStartupStatus()
    {
        try
        {
            var service=new AutostartService();
            return service.IsEnabledForCurrentExecutable?Text["StartupEnabled"]:service.GetCurrentCommand() is null?Text["StartupDisabled"]:Text["StartupOther"];
        }
        catch(Exception ex) when(ex is not OutOfMemoryException) { return Text["StartupFailed"]; }
    }
    public void ApplyStartup(Window owner,bool enabled)
    {
        var question=Text[enabled?"StartupConfirmEnable":"StartupConfirmDisable"];
        if(MessageBox.Show(owner,question,"Lethen",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
        try
        {
            var service=new AutostartService();
            bool mismatch=service.GetCurrentCommand() is not null&&!service.IsEnabledForCurrentExecutable;
            if(mismatch && MessageBox.Show(owner,Text["StartupReplaceConfirm"],"Lethen",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
            if(enabled) service.Enable(mismatch); else service.Disable(mismatch);
            Settings=Settings with {AutostartRequested=enabled,AutostartConsentGiven=true};
            var saved=_store!.Save(Settings);
            _warningKey=saved.Success?null:saved.Error;
            RefreshLabels();
        }
        catch(Exception ex) when(ex is not OutOfMemoryException) { MessageBox.Show(owner,Text["StartupFailed"],"Lethen",MessageBoxButton.OK,MessageBoxImage.Warning); }
    }
    internal void ProtectHistory(char[] password,string recoveryKey) =>
        _persistence!.EnableProtection(password,recoveryKey);

    internal void ChangeHistoryPassword(char[] current,char[] replacement,string? recoveryKey) =>
        _persistence!.ChangeProtectionPassword(current,replacement,recoveryKey);

    internal void BackupProtectedHistory(string destination) =>
        _persistence!.BackupProtection(destination);

    internal ProfileCatalog Profiles => new(_profileDirectory!,Text);

    internal void RenameProfile(string name)
    {
        Profiles.Rename(PortableDirectory,name);
        CurrentProfileName=name;
        if(_library is not null)_library.Title=$"Lethen · {name}";
    }

    private bool SelectProfile(bool forcePicker,out EncryptedHistoryStore? encrypted)
    {
        encrypted=null;
        var promptSettings=new PortableSettingsStore(PortableDirectory).Load().Settings;
        Text.Apply(promptSettings.Language);
        ThemeService.Apply(promptSettings);
        var catalog=Profiles;
        var available=catalog.List();
        var plain=catalog.WithoutPassword(available);
        var login=catalog.LoginProfiles(available,plain);
        StartsWithoutProfilePassword=ReadProfileStartupPreference();
        bool showPicker=forcePicker||available.Count!=1;
        LocalProfile selected;
        while(true)
        {
            if(!forcePicker&&StartsWithoutProfilePassword&&plain.Count==1)
            {
                selected=plain[0];
                break;
            }
            selected=login[0];
            bool byPassword=false;
            if(showPicker)
            {
                var picker=new ProfilePickerWindow(Text,login);
                if(picker.ShowDialog()!=true)return false;
                byPassword=picker.ByPassword;
                if(!byPassword)selected=picker.Selection!;
            }
            if(!byPassword&&!selected.IsProtected)break;
            var unlock=new HistoryUnlockWindow(Text,selected.DataDirectory,
                openByPassword:byPassword?catalog.OpenByPassword:null,profileName:byPassword?null:selected.Name);
            if(unlock.ShowDialog()!=true)
            {
                if(showPicker)continue;
                return false;
            }
            if(unlock.UsePlainProfile)
            {
                if(plain.Count==1)selected=plain[0];
                else
                {
                    var picker=new ProfilePickerWindow(Text,plain);
                    if(picker.ShowDialog()!=true)continue;
                    selected=picker.Selection!;
                }
            }
            else if(byPassword)selected=unlock.MatchedProfile!;
            encrypted=unlock.Store;
            break;
        }
        UsingUnprotectedProfile=selected.Directory==catalog.Unprotected.Directory;
        CurrentProfileName=selected.Name;
        PortableDirectory=selected.Directory;
        Directory.CreateDirectory(PortableDirectory);
        return true;
    }

    internal void SwitchProfile()
    {
        if(_screenshotWindow?.ApproveApplicationExit()==false)return;
        _restartForProfiles=true;
        Shutdown();
    }

    internal bool DeleteProfile(LocalProfile profile)
    {
        if(profile.Directory!=PortableDirectory)
        {
            Profiles.Delete(profile);
            return true;
        }
        if(_screenshotWindow?.ApproveApplicationExit()==false)return false;
        _deleteAfterClose=profile;
        _restartForProfiles=true;
        Shutdown();
        return false;
    }

    private string StartupPreferencePath => Path.Combine(_profileDirectory!,"startup-profile.txt");

    private bool ReadProfileStartupPreference()
    {
        try
        {
            using var stream=File.OpenRead(StartupPreferencePath);
            Span<byte> value=stackalloc byte[5];
            return stream.Length==value.Length && stream.ReadAtLeast(value,value.Length,false)==value.Length &&
                value.SequenceEqual("plain"u8);
        }
        catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }

    internal void SetProfileStartupPreference(bool plain)
    {
        string path=StartupPreferencePath;
        string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(temporary,plain?"plain":"ask");
        File.Move(temporary,path,overwrite:true);
        StartsWithoutProfilePassword=plain;
    }

    private void RequestExit()
    {
        if(_screenshotWindow?.ApproveApplicationExit()==false)return;
        Shutdown();
    }
    protected override void OnExit(ExitEventArgs e)
    {
        _exiting=true;StopUpdateChecks();
        CancelScreenshotSelection();_screenshotWindow?.Close();
        CancelOcr();
        _voiceWindow?.Close();
        SystemEvents.UserPreferenceChanged-=PreferenceChanged;
        SystemEvents.PowerModeChanged-=MaterialPowerChanged;
        SystemParameters.StaticPropertyChanged-=SystemParameterChanged;
        if(_quick is not null) _quick.AllowClose=true;
        _sensitiveTimer?.Stop();
        _retentionTimer?.Stop();
        _clipboard?.Dispose();
        _history.Changed-=HistoryTimersChanged;
        if(_persistence is not null){_persistence.StateChanged-=PersistenceChanged;_persistence.Dispose();}
        _model?.Dispose();
        _history.Dispose();
        _shell?.Dispose();
        if(_deleteAfterClose is {} profile)
        {
            try { Profiles.Delete(profile); }
            catch(Exception error) when(error is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
            { MessageBox.Show(Text["ProfilesDeleteFailed"],"Lethen",MessageBoxButton.OK,MessageBoxImage.Warning); }
        }
        _instance?.Dispose();
        if(_restartForProfiles&&Environment.ProcessPath is string executable)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(executable,"--profiles") { UseShellExecute=false }); }
            catch(System.ComponentModel.Win32Exception)
            { MessageBox.Show(Text["ProfilesUnavailable"],"Lethen",MessageBoxButton.OK,MessageBoxImage.Warning); }
        }
        base.OnExit(e);
    }
}





