using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using Lethen.App.Services;
using Lethen.App.ViewModels;
using Lethen.Core;
namespace Lethen.App.Views;
public partial class SettingsWindow : Window
{
    private readonly App _app;
    private readonly SettingsViewModel _model;
    private uint _recordedModifiers,_recordedKey;
    private bool _recordingStarted,_manualModifiers,_printScreenRecordedOnPress;
    private static readonly Version InstalledVersion = Version.Parse(typeof(App).Assembly.GetName().Version!.ToString(3));
    private CancellationTokenSource? _updateCheck;
    private string? _downloadUrl;
    public SettingsWindow(App app)
    {
        _app=app;
        _model=new SettingsViewModel(app.Settings,app.Text);
        InitializeComponent();
        DataContext=_model;
        RefreshHistoryProtection();
        StartupStatus.Text=app.GetStartupStatus();
        Closing+=SaveOnClose;
        Closed += (_, _) => _voiceDownload?.Cancel();
        RefreshVoiceState();
        RefreshOcrState();
        Closed+=(_,_)=>_ocrDownload?.Cancel();
        Closed += (_, _) => _updateCheck?.Cancel();
        AppVersionText.Text = InstalledVersion.ToString();
        if(app.LastUpdateCheck is {} result)
        {
            if(result.RetryAt is {} retryAt&&retryAt<=DateTimeOffset.UtcNow)ShowUpdateCheckFailure();
            else ShowUpdateCheckResult(result);
        }
        Loaded += (_, _) => { Lethen.Windows.WindowPlacement.ClampToWorkArea(this); FilterSettings();RefreshAccentSelection();RefreshMaterialHelp(); };
        FilterSettings();
        RefreshAccentSelection();

        PreviewKeyDown+=(_,e)=> {
            if(RemoveVoiceOverlay.IsVisible){if(e.Key==Key.Escape){RemoveVoiceOverlay.Visibility=Visibility.Collapsed;e.Handled=true;}return;}
            if(HotkeyRecorderOverlay.IsVisible)return;
            if(e.Key==Key.Escape&&!ThemePicker.IsDropDownOpen&&!LanguagePicker.IsDropDownOpen){Close();e.Handled=true;}
        };
    }
    private void SaveOnClose(object? sender,CancelEventArgs e)
    {
        if(RemoveVoiceOverlay.IsVisible){RemoveVoiceOverlay.Visibility=Visibility.Collapsed;e.Cancel=true;return;}
        if(HotkeyRecorderOverlay.IsVisible){HideRecorder();e.Cancel=true;return;}
        if(!_model.TryCreate(_app.Settings,out var next)){e.Cancel=true;return;}
        if(!_app.ApplySettings(next,out string message)){_model.Message=message;e.Cancel=true;}
    }
    private void Theme_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(!IsLoaded || ThemePicker.SelectedValue is not string choice)return;
        _model.ThemeChoice=choice;
        ApplyAccent(_model.Accent);
        RefreshMaterialHelp();
    }
    private void RefreshMaterialHelp()
    {
        bool unavailable=_model.WindowMaterial=="Acrylic"&&!Lethen.Windows.WindowAppearance.CanUseAcrylic;
        MaterialHelpText.Text=unavailable?_app.Text["MaterialFallback"]:"";
        MaterialHelpText.Visibility=unavailable?Visibility.Visible:Visibility.Collapsed;
    }
    private void Accent_Click(object sender,RoutedEventArgs e)
    {
        if(sender is Button {Background:SolidColorBrush brush}){ApplyAccent($"#{brush.Color.R:X2}{brush.Color.G:X2}{brush.Color.B:X2}");}
    }
    private void AccentTextChanged(object sender,TextChangedEventArgs e)
    {
        if(IsLoaded&&sender is TextBox input)ApplyAccent(input.Text);
    }
    private void ApplyAccent(string color)
    {
        if(color is not {Length:7}||color[0]!='#'||color.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF")>=0)return;
        _model.Accent=color;
        AccentInput.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
        ThemeService.Apply(_app.Settings with{Accent=color,Theme=_model.Theme,WindowMaterial=_model.WindowMaterial});
        RefreshAccentSelection();
        Dispatcher.BeginInvoke(RefreshAccentSelection,System.Windows.Threading.DispatcherPriority.Loaded);
    }
    private void RefreshAccentSelection()
    {
        if(_model.Accent is not {Length:7} value||value[0]!='#'||value.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF")>=0)return;
        var selected=(Color)ColorConverter.ConvertFromString(value);
        foreach(var button in AccentSwatches(this))button.Tag=button.Background is SolidColorBrush brush&&brush.Color==selected?"Selected":null;
    }
    private static IEnumerable<Button> AccentSwatches(DependencyObject parent)
    {
        if(parent is Button button&&System.Windows.Automation.AutomationProperties.GetItemType(button)=="AccentSwatch")yield return button;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)foreach(var child in AccentSwatches(VisualTreeHelper.GetChild(parent,i)))yield return child;
    }
private void Close_Click(object sender,RoutedEventArgs e)=>Close();
    private void ApplyStartup_Click(object sender,RoutedEventArgs e)
    {
        _app.ApplyStartup(this,_model.AutostartRequested);
        StartupStatus.Text=_app.GetStartupStatus();
    }
    private bool _editingVoiceShortcut;
    private CancellationTokenSource? _voiceDownload;
    private VoiceModule SelectedVoiceModule => new(_app.PortableDirectory, _model.VoiceEngine);
    private async void DownloadVoice_Click(object sender, RoutedEventArgs args)
    {
        if (_voiceDownload is not null) { _voiceDownload.Cancel(); return; }
        using var cancellation = new CancellationTokenSource();
        _voiceDownload = cancellation;
        var module = SelectedVoiceModule;
        VoiceModelPicker.IsEnabled = false; DeleteVoiceButton.IsEnabled = false;
        DownloadVoiceButton.Content = _app.Text["Cancel"];
        try
        {
            if (module.IsInstalled) await module.ValidateAsync(cancellation.Token);
            else await module.InstallAsync(new Progress<double>(value =>
                VoiceDownloadStatus.Text = string.Format(_app.Text["VoiceDownloadProgress"], (int)(value * 100))), cancellation.Token);
            _model.VoiceEnabled = true;
            VoiceDownloadStatus.Text = _app.Text["VoiceReady"];
        }
        catch (OperationCanceledException) { VoiceDownloadStatus.Text = _app.Text[cancellation.IsCancellationRequested ? "VoiceDownloadCancelled" : "VoiceDownloadTimeout"]; }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { VoiceDownloadStatus.Text = _app.Text[DownloadErrorKey(exception)]; }
        finally { _voiceDownload = null; DownloadVoiceButton.Content = _app.Text["VoiceDownload"]; VoiceModelPicker.IsEnabled = true; DownloadVoiceButton.IsEnabled=!module.IsRemovalPending; DeleteVoiceButton.IsEnabled = module.HasFiles; }
    }
    public static string DownloadErrorKey(Exception exception) => exception switch
    {
        System.Net.Http.HttpRequestException => "VoiceDownloadNetworkError",
        System.IO.InvalidDataException => "VoiceDownloadVerifyError",
        System.IO.IOException { Message: "VoiceModuleFileConflict" } => "VoiceDownloadFileConflict",
        System.IO.IOException { Message: "VoiceRemovalPending" } => "VoiceRemovePending",
        System.IO.IOException { Message: "VoiceModuleReparsePoint" or "VoiceModuleOutsideRoot" } => "VoiceDownloadFolderError",
        System.IO.IOException or UnauthorizedAccessException => "VoiceDownloadWriteError",
        _ => "VoiceDownloadFailed"
    };
    private async void StartVoice_Click(object sender, RoutedEventArgs args)
    {
        if (!_model.VoiceEnabled || !SelectedVoiceModule.IsInstalled) { _model.Message = _app.Text["VoiceNotInstalled"]; return; }
        if (!_model.TryCreate(_app.Settings, out var next)) return;
        if (!_app.ApplySettings(next, out string message)) { _model.Message = message; return; }
        Close();
        await _app.ToggleVoiceAsync();
    }
    private void EditVoiceShortcut_Click(object sender, RoutedEventArgs args)
    {
        _editingScreenshotShortcut=false;
        _editingOcrShortcut=false;
        _editingVoiceShortcut = true;
        OpenRecorder(_model.VoiceHotkeyModifiers, _model.VoiceHotkeyKey);
    }
    private void EditShortcut_Click(object sender,RoutedEventArgs e)
    {
        _editingScreenshotShortcut=false;
        _editingOcrShortcut=false;
        _editingVoiceShortcut = false;
        OpenRecorder(_model.HotkeyModifiers, _model.HotkeyKey);
    }
    private void OpenRecorder(uint modifiers, uint key)
    {
        _recordedModifiers=modifiers;_recordedKey=key;_recordingStarted=false;_manualModifiers=false;_printScreenRecordedOnPress=false;
        RefreshRecorder();HotkeyRecorderOverlay.Visibility=Visibility.Visible;
        Dispatcher.BeginInvoke(()=>RecorderPanel.Focus());
    }
    private void ShortcutRecorder_PreviewKeyDown(object sender,KeyEventArgs e)
    {
        Key key=e.Key==Key.System?e.SystemKey:e.Key;
        if(key==Key.Escape){HideRecorder();e.Handled=true;return;}
        // Keep button activation/navigation available after capturing the combination.
        if(Keyboard.Modifiers==ModifierKeys.None){
            if(key is Key.Enter or Key.Space&&e.OriginalSource is System.Windows.Controls.Primitives.ButtonBase)return;
            if(!_manualModifiers&&key is Key.Tab or Key.Enter)return;
        }
        if(e.IsRepeat){e.Handled=true;return;}
        uint modifiers=ToNativeModifiers(Keyboard.Modifiers);
        bool modifier=key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;
        if(modifier){
            if(!_recordingStarted)_recordedKey=0;
            _recordedModifiers=modifiers;_recordingStarted=true;_manualModifiers=false;
        }else{
            RecordMainKey((uint)KeyInterop.VirtualKeyFromKey(key),modifiers);
            _printScreenRecordedOnPress=key==Key.Snapshot;
            e.Handled=true;
            return;
        }
        RefreshRecorder();e.Handled=true;
    }
    private void ShortcutRecorder_PreviewKeyUp(object sender,KeyEventArgs e)
    {
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        if(key!=Key.Snapshot)return;
        // Windows can deliver Print Screen to the recorder only on release.
        if(!_printScreenRecordedOnPress)RecordMainKey((uint)KeyInterop.VirtualKeyFromKey(key),ToNativeModifiers(Keyboard.Modifiers));
        _printScreenRecordedOnPress=false;
        e.Handled=true;
    }
    private void RecordMainKey(uint key,uint modifiers)
    {
        if(!_manualModifiers||modifiers!=0)_recordedModifiers=modifiers;
        _recordedKey=key;_recordingStarted=true;_manualModifiers=false;
        RefreshRecorder();
    }
    internal bool TryRecordRegisteredShortcut(uint modifiers,uint key)
    {
        if(!IsActive||!HotkeyRecorderOverlay.IsVisible)return false;
        _manualModifiers=false;
        RecordMainKey(key,modifiers);
        _printScreenRecordedOnPress=key==0x2C;
        return true;
    }
    public static uint ToNativeModifiers(ModifierKeys modifiers)=>
        ((modifiers&ModifierKeys.Alt)!=0?1u:0)|((modifiers&ModifierKeys.Control)!=0?2u:0)|
        ((modifiers&ModifierKeys.Shift)!=0?4u:0)|((modifiers&ModifierKeys.Windows)!=0?8u:0);
    private void RefreshRecorder()
    {
        ShortcutAltWarning.Visibility = _recordedModifiers == 1 ? Visibility.Visible : Visibility.Collapsed;
        RecordWin.IsChecked=(_recordedModifiers&8)!=0;RecordControl.IsChecked=(_recordedModifiers&2)!=0;
        RecordAlt.IsChecked=(_recordedModifiers&1)!=0;RecordShift.IsChecked=(_recordedModifiers&4)!=0;
        string label=ShortcutLabel.Format(_recordedModifiers,_recordedKey);
        HotkeyChips.ItemsSource=label.Length==0?new[]{_app.Text["ShortcutCaptureEmpty"]}:label.Split(" + ");
        bool valid=AppSettings.IsSupportedHotkey(_recordedModifiers,_recordedKey);
        SaveShortcutButton.IsEnabled=valid;
        ShortcutCaptureStatus.Text=valid?"":_app.Text["ShortcutCaptureInvalid"];
    }
    private void ResetShortcut_Click(object sender,RoutedEventArgs e)
    {
        var defaults=new AppSettings();
        (_recordedModifiers,_recordedKey)=_editingScreenshotShortcut?(defaults.ScreenshotHotkeyModifiers,defaults.ScreenshotHotkeyKey):
            _editingOcrShortcut?(defaults.OcrHotkeyModifiers,defaults.OcrHotkeyKey):
            _editingVoiceShortcut?(defaults.VoiceHotkeyModifiers,defaults.VoiceHotkeyKey):(defaults.HotkeyModifiers,defaults.HotkeyKey);
        _recordingStarted=false;_manualModifiers=false;RefreshRecorder();RecorderPanel.Focus();
    }
    private void ClearShortcut_Click(object sender,RoutedEventArgs e)
    {
        _recordedModifiers=0;_recordedKey=0;_recordingStarted=false;_manualModifiers=false;RefreshRecorder();RecorderPanel.Focus();
    }
    private void RecorderModifier_Click(object sender,RoutedEventArgs e)
    {
        _recordedModifiers=(RecordWin.IsChecked==true?8u:0)|(RecordControl.IsChecked==true?2u:0)|
            (RecordAlt.IsChecked==true?1u:0)|(RecordShift.IsChecked==true?4u:0);
        _manualModifiers=true;_recordingStarted=true;RefreshRecorder();RecorderPanel.Focus();
    }
    private void SaveShortcut_Click(object sender,RoutedEventArgs e)
    {
        if(!AppSettings.IsSupportedHotkey(_recordedModifiers,_recordedKey))return;
        if(_editingScreenshotShortcut)_model.SetScreenshotHotkey(_recordedModifiers,_recordedKey);
        else if(_editingOcrShortcut)_model.SetOcrHotkey(_recordedModifiers,_recordedKey);
        else if (_editingVoiceShortcut) _model.SetVoiceHotkey(_recordedModifiers, _recordedKey);
        else _model.SetHotkey(_recordedModifiers,_recordedKey);
        HideRecorder();
    }
    private void CancelShortcut_Click(object sender,RoutedEventArgs e)=>HideRecorder();
    private void HideRecorder()
    {
        HotkeyRecorderOverlay.Visibility=Visibility.Collapsed;
        _recordedModifiers=0;_recordedKey=0;_recordingStarted=false;_manualModifiers=false;
        Dispatcher.BeginInvoke(()=>ShortcutButton.Focus());
    }

    private string _section = "general";
    private void Section_Click(object sender,RoutedEventArgs e)
    {
        if(sender is not Button {Tag:string section})return;
        _section=section;SettingsSearchBox.Clear();FilterSettings();SettingsScroll.ScrollToTop();
    }
    private void SearchSettings_Changed(object sender,TextChangedEventArgs e) { if(IsInitialized)FilterSettings(); }
    private void FilterSettings()
    {
        if(SettingsSections is null || SectionHeading is null)return;
        string query=SettingsSearchBox.Text.Trim().Replace('ё','е');
        int matches=0;
        foreach(var section in SettingsSections.Children.OfType<StackPanel>())
        {
            bool visible=(section!=HistoryPasswordPanel||_app.ProfilesEnabled)&&
                (query.Length==0?Equals(section.Tag,_section):SearchableText(section).Replace('ё','е').Contains(query,StringComparison.CurrentCultureIgnoreCase));
            section.Visibility=visible?Visibility.Visible:Visibility.Collapsed;if(visible)matches++;
        }
        SectionHeading.Text=_app.Text[query.Length>0?"SettingsSearch":_section switch{"history"=>"SettingsHistory","modules"=>"LocalModules","about"=>"SettingsAbout",_=>"SettingsGeneral"}];
        SettingsNoResults.Visibility=matches==0?Visibility.Visible:Visibility.Collapsed;
        foreach(var button in Descendants<Button>(this).Where(b=>b.Tag is string tag && tag is "general" or "history" or "modules" or "about"))
            button.SetValue(System.Windows.Controls.Primitives.Selector.IsSelectedProperty,query.Length==0&&Equals(button.Tag,_section));
    }
    private void RefreshHistoryProtection()
    {
        CurrentProfileText.Text=string.Format(_app.Text["ProfilesCurrent"],_app.CurrentProfileName);
        RenameProfileButton.Visibility=_app.UsingUnprotectedProfile?Visibility.Collapsed:Visibility.Visible;
        bool protectedHistory=_app.HistoryIsProtected;
        ProtectHistoryButton.Visibility=!protectedHistory&&!_app.UsingUnprotectedProfile?Visibility.Visible:Visibility.Collapsed;
        ChangeHistoryPasswordButton.Visibility=protectedHistory?Visibility.Visible:Visibility.Collapsed;
        BackupHistoryButton.Visibility=protectedHistory?Visibility.Visible:Visibility.Collapsed;
        ProfileStartupButton.Visibility=_app.UsingUnprotectedProfile?Visibility.Visible:Visibility.Collapsed;
        ProfileStartupButton.SetResourceReference(ContentControl.ContentProperty,
            _app.StartsWithoutProfilePassword?"EncryptionAskOnStart":"EncryptionPlainOnStart");
        HistoryPasswordStatus.SetResourceReference(TextBlock.TextProperty,
            _app.UsingUnprotectedProfile?"EncryptionPlainStatus":protectedHistory?"EncryptionEnabledStatus":"EncryptionDisabledStatus");
    }

    private void ProfileStartup_Click(object sender,RoutedEventArgs e)
    {
        try
        {
            _app.SetProfileStartupPreference(!_app.StartsWithoutProfilePassword);
            RefreshHistoryProtection();
            HistoryPasswordStatus.Text=_app.Text["EncryptionStartupSaved"];
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {HistoryPasswordStatus.Text=_app.Text["EncryptionSaveFailed"];}
    }

    private void ProtectHistory_Click(object sender,RoutedEventArgs e)
    {
        var dialog=new HistoryUnlockWindow(_app.Text,Path.Combine(_app.PortableDirectory,"Data"),_app.ProtectHistory,
            profileName:_app.CurrentProfileName){Owner=this};
        if(dialog.ShowDialog()==true) RefreshHistoryProtection();
    }

    private void CreateProfile_Click(object sender,RoutedEventArgs e)
    {
        var catalog=_app.Profiles;
        var create=new ProfileNameWindow(_app.Text,catalog.CanCreate){Owner=this};
        if(create.ShowDialog()!=true)return;
        var profile=catalog.NewProfile(create.ProfileName);
        try
        {
            if(create.Protect)
            {
                var protect=new HistoryUnlockWindow(_app.Text,profile.DataDirectory,(password,key)=>
                    catalog.Register(profile,data=>
                    {
                        Directory.CreateDirectory(data);
                        var archive=new HistoryArchive(HistoryArchive.CurrentSchemaVersion,[],[]);
                        using var store=Lethen.Storage.EncryptedHistoryStore.ProtectProfile(data,archive,password,key);
                    }),profileName:profile.Name){Owner=this};
                if(protect.ShowDialog()!=true)return;
            }
            else catalog.Register(profile);
            ShowProfileStatus(string.Format(_app.Text["ProfilesCreated"],profile.Name));
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
        {ShowProfileStatus(_app.Text["ProfilesUnavailable"]);}
    }

    private void RenameProfile_Click(object sender,RoutedEventArgs e)
    {
        if(_app.CurrentProfileName is not {} name)return;
        var catalog=_app.Profiles;
        var dialog=new ProfileNameWindow(_app.Text,candidate=>catalog.CanRename(_app.PortableDirectory,candidate),name){Owner=this};
        if(dialog.ShowDialog()!=true)return;
        try
        {
            _app.RenameProfile(dialog.ProfileName);
            RefreshHistoryProtection();
            ShowProfileStatus(string.Format(_app.Text["ProfilesRenamed"],dialog.ProfileName));
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
        {ShowProfileStatus(_app.Text["ProfilesUnavailable"]);}
    }

    private void ShowProfileStatus(string message)
    {
        ProfileCreationStatus.Text=message;
        ProfileCreationStatus.Visibility=Visibility.Visible;
    }

    private void SwitchProfile_Click(object sender,RoutedEventArgs e)=>_app.SwitchProfile();

    private void DeleteProfile_Click(object sender,RoutedEventArgs e)
    {
        try
        {
            var picker=new ProfilePickerWindow(_app.Text,_app.Profiles.ManageableProfiles(),forDeletion:true)
            { Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner };
            if(picker.ShowDialog()!=true||picker.Selection is not {} profile)return;
            string warning=string.Format(_app.Text["ProfilesDeleteWarning"],profile.Name);
            if(MessageBox.Show(this,warning,_app.Text["ProfilesDeleteConfirm"],MessageBoxButton.YesNo,
                MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            if(_app.DeleteProfile(profile))ShowProfileStatus(string.Format(_app.Text["ProfilesDeleted"],profile.Name));
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
        {ShowProfileStatus(_app.Text["ProfilesDeleteFailed"]);}
    }

    private void ChangeHistoryPassword_Click(object sender,RoutedEventArgs e)
    {
        var dialog=new HistoryUnlockWindow(_app.Text,Path.Combine(_app.PortableDirectory,"Data"),
            changePassword:_app.ChangeHistoryPassword,profileName:_app.CurrentProfileName){Owner=this};
        if(dialog.ShowDialog()==true)
            HistoryPasswordStatus.Text=_app.Text[dialog.RecoveryKeyReplaced?"EncryptionPasswordAndKeyChanged":"EncryptionPasswordChanged"];
    }

    private async void BackupProtectedHistory_Click(object sender,RoutedEventArgs e)
    {
        var picker=new Microsoft.Win32.SaveFileDialog{FileName="Lethen-history-backup.lethen",Filter="Lethen (*.lethen)|*.lethen"};
        if(picker.ShowDialog(this)!=true)return;
        BackupHistoryButton.IsEnabled=false;
        try
        {
            await Task.Run(()=>_app.BackupProtectedHistory(picker.FileName));
            HistoryPasswordStatus.Text=_app.Text["EncryptionBackupSaved"];
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
        {HistoryPasswordStatus.Text=_app.Text["EncryptionSaveFailed"];}
        finally{BackupHistoryButton.IsEnabled=true;}
    }
    private static string SearchableText(DependencyObject element)
    {
        var words=new List<string>();
        foreach(var text in Descendants<TextBlock>(element))words.Add(text.Text);
        foreach(var control in Descendants<ContentControl>(element))if(control.Content is string label)words.Add(label);
        foreach(var combo in Descendants<ComboBox>(element))foreach(var choice in combo.Items.OfType<Choice>())words.Add(choice.Label);
        return string.Join(' ',words);
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T:DependencyObject
    {
        // Logical children include content in collapsed sections and unrealized controls.
        foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        { if(child is T found)yield return found;foreach(var nested in Descendants<T>(child))yield return nested; }
    }
    private void OpenRepository_Click(object sender,RoutedEventArgs e)
    {
        try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/DmitryHorizon/Lethen"){UseShellExecute=true});}
        catch(System.ComponentModel.Win32Exception){_model.Message="https://github.com/DmitryHorizon/Lethen";}
    }
    private void OpenProgramFolder_Click(object sender,RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppContext.BaseDirectory){UseShellExecute=true});
        }
        catch(System.ComponentModel.Win32Exception)
        {
            _model.Message=_app.Text["AboutOpenFolderFailed"];
        }
    }
    private async void CheckUpdate_Click(object sender,RoutedEventArgs e)
    {
        if(_updateCheck is not null)return;using var cancellation=new CancellationTokenSource();_updateCheck=cancellation;
        CheckUpdateButton.IsEnabled=false;
        UpdateStatus.Text=_app.Text["UpdateChecking"];
        try
        {
            var result=await _app.CheckForUpdateAsync(cancellation.Token);
            ShowUpdateCheckResult(result);
            if(result.RetryAt is null&&result.Release is {} release)_app.ShowUpdateNotice(release,true);
        }
        catch(OperationCanceledException)when(cancellation.IsCancellationRequested){}
        catch(Exception ex)when(ex is HttpRequestException or OperationCanceledException or JsonException or System.IO.InvalidDataException or System.IO.IOException)
        {
            ShowUpdateCheckFailure();
        }
        finally{_updateCheck=null;CheckUpdateButton.IsEnabled=true;}
    }

    internal void ShowUpdateCheckResult(ReleaseCheckResult result)
    {
        string? status=result.RetryAt is {} retryAt
            ?string.Format(_app.Text["UpdateRateLimited"],retryAt.LocalDateTime):null;
        ShowUpdateStatus(result.Release,status);
    }

    internal void ShowUpdateCheckFailure()=>ShowUpdateStatus(_app.LastUpdateCheck?.Release,_app.Text["UpdateCheckManualFallback"]);

    private void ShowUpdateStatus(ReleaseNotice? release,string? problem)
    {
        _downloadUrl=release?.PageUrl;
        DownloadUpdateButton.Visibility=UpdateHelp.Visibility=release is null?Visibility.Collapsed:Visibility.Visible;
        OpenReleasesButton.Visibility=problem is null?Visibility.Collapsed:Visibility.Visible;
        string? available=release is null?null:string.Format(_app.Text["UpdateAvailable"],release.Version);
        UpdateStatus.Text=problem is null?available??_app.Text["UpdateCurrent"]:
            available is null?problem:available+Environment.NewLine+problem;
    }
    internal static (string Status, Version? Version, string? Url) ReadRelease(JsonElement release, Version installed)
    {
        if (release.ValueKind != JsonValueKind.Object ||
            !release.TryGetProperty("draft", out var draft) || !release.TryGetProperty("prerelease", out var preview))
            return ("UpdateFailed", null, null);
        if (draft.ValueKind == JsonValueKind.True || preview.ValueKind == JsonValueKind.True)
            return ("UpdateNone", null, null);
        if (draft.ValueKind != JsonValueKind.False || preview.ValueKind != JsonValueKind.False ||
            !release.TryGetProperty("tag_name", out var name) || name.ValueKind != JsonValueKind.String)
            return ("UpdateFailed", null, null);
        string tag = name.GetString()!;
        string number = tag.StartsWith('v') ? tag[1..] : tag;
        if (!Version.TryParse(number, out var version) || version.Build < 0 || version.Revision >= 0 || version.ToString() != number)
            return ("UpdateFailed", null, null);
        if (version <= installed) return ("UpdateCurrent", version, null);
        string zip = $"Lethen-{version}-portable-win-x64.zip";
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array ||
            !assets.EnumerateArray().Any(a => a.ValueKind == JsonValueKind.Object && a.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && n.GetString() == zip))
            return ("UpdateMissingZip", version, null);
        return ("UpdateAvailable", version, $"https://github.com/DmitryHorizon/Lethen/releases/download/{tag}/{zip}");
    }

    private void DownloadUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_downloadUrl is null) return;
        OpenUpdatePage(_downloadUrl);
    }
    private void OpenReleases_Click(object sender, RoutedEventArgs e) =>
        OpenUpdatePage("https://github.com/DmitryHorizon/Lethen/releases");

    private void OpenUpdatePage(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Win32Exception) { UpdateStatus.Text = url; }
    }
    private void VoiceModel_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(!IsInitialized||VoiceDownloadStatus is null)return;
        RefreshVoiceState();
    }
    private void RefreshVoiceState()
    {
        var module=SelectedVoiceModule;
        VoiceDownloadStatus.Text=_app.Text[module.IsRemovalPending?"VoiceRemovePending":module.IsInstalled?"VoiceReady":"VoiceNotInstalled"];
        DownloadVoiceButton.IsEnabled=!module.IsRemovalPending;DeleteVoiceButton.IsEnabled=module.HasFiles;
    }
    private void DeleteVoice_Click(object sender,RoutedEventArgs e)
    {
        if(_voiceDownload is not null||_app.IsVoiceSessionOpen){_model.Message=_app.Text["VoiceBusy"];return;}
        RemoveVoiceOverlay.Visibility=Visibility.Visible;CancelRemoveVoiceButton.Focus();
    }
    private void CancelDeleteVoice_Click(object sender,RoutedEventArgs e)=>RemoveVoiceOverlay.Visibility=Visibility.Collapsed;
    private async void ConfirmDeleteVoice_Click(object sender,RoutedEventArgs e)
    {
        if(_voiceDownload is not null||_app.IsVoiceSessionOpen){_model.Message=_app.Text["VoiceBusy"];return;}
        RemoveVoiceOverlay.Visibility=Visibility.Collapsed;
        VoiceModelPicker.IsEnabled=false;DownloadVoiceButton.IsEnabled=false;DeleteVoiceButton.IsEnabled=false;
        try
        {
            var engine=_model.VoiceEngine;
            // Disable an active model before its files can be removed.
            if(_app.Settings.VoiceEngine==engine && !_app.ApplySettings(_app.Settings with{VoiceEnabled=false},out var message)){_model.Message=message;return;}
            _model.VoiceEnabled=false;
            bool pending=await SelectedVoiceModule.RemoveAsync(CancellationToken.None);
            VoiceDownloadStatus.Text=_app.Text[pending?"VoiceRemovePending":"VoiceRemoved"];
        }
        catch(Exception exception)when(exception is System.IO.IOException or UnauthorizedAccessException){VoiceDownloadStatus.Text=_app.Text["VoiceRemoveFailed"];}
        finally{VoiceModelPicker.IsEnabled=true;DownloadVoiceButton.IsEnabled=!SelectedVoiceModule.IsRemovalPending;DeleteVoiceButton.IsEnabled=SelectedVoiceModule.HasFiles;}
    }
}








