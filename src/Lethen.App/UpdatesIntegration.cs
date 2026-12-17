using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Lethen.App.Services;
using Lethen.App.Views;

namespace Lethen.App;

public partial class App
{
    private readonly CancellationTokenSource _updatesLifetime=new();
    private DispatcherTimer? _updatesTimer;
    private ReleaseCheck? _releaseChecks;
    private string? _shownUpdateVersion;
    private UpdateNoticeWindow? _updateNotice;
    private ReleaseNotice? _availableUpdate;
    internal ReleaseCheckResult? LastUpdateCheck=>_releaseChecks?.LastResult;
    internal void ObserveUpdate(ReleaseNotice? release)
    {
        _availableUpdate=release;
        RefreshUpdateBadge();
    }
    private void RefreshUpdateBadge()
    {
        AccentIcons.SetUpdateAvailable(_availableUpdate is not null && _availableUpdate.Version > ReleaseUpdates.InstalledVersion
            && _availableUpdate.Version.ToString() != Settings.SkippedUpdateVersion);
        RefreshAccentTrayIcon();
    }
    private void StartUpdateChecks()
    {
        _updatesTimer=new DispatcherTimer(DispatcherPriority.Background);
        _updatesTimer.Tick+=async(_,_)=>{_updatesTimer.Stop();await CheckUpdatesInBackgroundAsync();};
        ScheduleUpdateCheck(TimeSpan.FromSeconds(5));
    }

    private void ScheduleUpdateCheck(TimeSpan delay)
    {
        if(_updatesTimer is null||_exiting)return;
        _updatesTimer.Stop();
        _updatesTimer.Interval=TimeSpan.FromMilliseconds(Math.Clamp(delay.TotalMilliseconds,1000,int.MaxValue));
        _updatesTimer.Start();
    }

    internal Task<ReleaseCheckResult> CheckForUpdateAsync(CancellationToken waiter)
    {
        _releaseChecks??=new(token=>ReleaseUpdates.FetchAsync(ReleaseUpdates.InstalledVersion,token),
            _updatesLifetime.Token,TimeProvider.System,OnUpdateCheckCompleted);
        return _releaseChecks.CheckAsync(waiter);
    }

    private void OnUpdateCheckCompleted(ReleaseCheckResult result)
    {
        if(_exiting)return;
        if(result.RetryAt is null)ObserveUpdate(result.Release);
        _settingsWindow?.ShowUpdateCheckResult(result);
        ScheduleUpdateCheck(result.RetryAt is {} retryAt?retryAt-DateTimeOffset.UtcNow:TimeSpan.FromHours(12));
    }
    private async Task CheckUpdatesInBackgroundAsync()
    {
        if(_exiting)return;
        try
        {
            var result=await CheckForUpdateAsync(_updatesLifetime.Token);
            if(_exiting)return;
            if(result.RetryAt is {} retryAt)
            {
                if(_updatesTimer is {IsEnabled:false})ScheduleUpdateCheck(retryAt-DateTimeOffset.UtcNow);
                return;
            }
            var release=result.Release;
            if(release is null||release.Version.ToString()==Settings.SkippedUpdateVersion||release.Version.ToString()==_shownUpdateVersion)return;
            ShowUpdateNotice(release,false);
        }
        catch(Exception ex)when(ex is System.Net.Http.HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or System.IO.InvalidDataException or System.IO.IOException)
        {
            if(_exiting)return;
            _settingsWindow?.ShowUpdateCheckFailure();
            ScheduleUpdateCheck(TimeSpan.FromHours(12));
        }
    }
    internal void ShowUpdateNotice(ReleaseNotice release,bool activate)
    {
        if(_exiting)return;
        if(_availableUpdate is null || release.Version >= _availableUpdate.Version)ObserveUpdate(release);
        if(_updateNotice is {IsVisible:true}){if(activate)_updateNotice.Activate();return;}
        bool Skip(){var updated=Settings with{SkippedUpdateVersion=release.Version.ToString()};var saved=_store!.Save(updated);if(!saved.Success){_warningKey=saved.Error;RefreshLabels();return false;}Settings=updated;RefreshUpdateBadge();return true;}
        void Open(){try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(release.PageUrl){UseShellExecute=true});}catch(Win32Exception){_warningKey="UpdateFailed";RefreshLabels();}}
        var window=new UpdateNoticeWindow(release,Text,ReleaseUpdates.InstalledVersion,Open,Skip){ShowActivated=activate,WindowStartupLocation=WindowStartupLocation.Manual};
        if(_library is {IsVisible:true})window.Owner=_library;else window.ShowInTaskbar=true;
        _updateNotice=window;_shownUpdateVersion=release.Version.ToString();window.Closed+=(_,_)=>{if(ReferenceEquals(_updateNotice,window))_updateNotice=null;};
        Lethen.Windows.WindowPlacement.PlaceNearTray(window);window.Show();ThemeService.ApplyWindow(window);if(activate)window.Activate();
    }
    private void ShowUpdatePreview(string[] arguments)
    {
        Text.Apply("ru");ThemeService.Apply(new Lethen.Core.AppSettings{Theme="Dark"});
        var example=new ReleaseNotice(new Version(0,19,1),"https://github.com/DmitryHorizon/Lethen/releases",@"## Что изменилось
Версия и список изменений здесь **демонстрационные**.

- Исправления *Quick View*.
- Улучшения интерфейса редактора.

Сочетание `Ctrl+S` сохраняет PNG. Кнопки закрывают пример.");
        var installed=ReleaseUpdates.InstalledVersion;
        if(arguments is [var notesPath,var nextVersion,var installedVersion]&&
            Version.TryParse(nextVersion,out var next)&&Version.TryParse(installedVersion,out var current))
        {
            using var reader=new StreamReader(notesPath);
            var buffer=new char[4000];
            int length=reader.ReadBlock(buffer,0,buffer.Length);
            var notes=new string(buffer,0,length);
            example=new ReleaseNotice(next,$"https://github.com/DmitryHorizon/Lethen/releases/tag/v{next}",notes);
            installed=current;
        }
        UpdateNoticeWindow? window=null;window=new UpdateNoticeWindow(example,Text,installed,()=>window!.Close(),()=>true){Width=480,Height=470,ShowInTaskbar=true,WindowStartupLocation=WindowStartupLocation.Manual};
        window.Closed+=(_,_)=>Shutdown(0);Lethen.Windows.WindowPlacement.PlaceNearTray(window);window.Show();ThemeService.ApplyWindow(window);
    }
    private void StopUpdateChecks(){_updatesTimer?.Stop();_updatesLifetime.Cancel();_updateNotice?.Close();}
}
