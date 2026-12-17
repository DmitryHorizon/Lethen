using Lethen.Core;
using Lethen.Storage;
using Lethen.Windows;
using System.IO;
namespace Lethen.App.Services;

/// <summary>Ordinary records persist through application exits. Session records expire on a confirmed new Windows boot.</summary>
public sealed class HistoryPersistence : IDisposable
{
 private readonly object _gate=new(),_saveGate=new();
 private readonly MemoryHistoryStore _history;
 private readonly SQLiteHistoryStore _store;
 private EncryptedHistoryStore? _encryptedStore;
 private readonly string _baseDirectory,_dataDirectory,_migrationMarker;
 private readonly ArchivePayloadValidator _validate;
 private readonly Guid? _bootSession;
 private int? _bootSequence;
 private readonly long? _startupEventId;
 private AppSettings _settings=new();
 private CancellationTokenSource? _pending;
 private Task _write=Task.CompletedTask;
 private long _revision,_savedRevision=-1;
 private bool _loaded,_configured,_ordinaryActive,_initializing,_disposed,_disposing;
 private string? _error;
 public event Action? StateChanged;
 public string? Error{get{lock(_gate)return _error;}}
 public bool IsActive{get{lock(_gate)return _ordinaryActive&&_loaded&&!_disposed&&!_disposing;}}
 public bool IsProtected{get{lock(_gate)return _encryptedStore is not null;}}
 public HistoryPersistence(MemoryHistoryStore history,string directory,ArchivePayloadValidator validate,Func<Guid?>? bootSession=null, Func<int?>? bootSequence=null,
  EncryptedHistoryStore? encryptedStore=null, Func<long?>? startupEvent=null)
 {
  _history=history;_baseDirectory=Path.GetFullPath(directory);_dataDirectory=Path.Combine(_baseDirectory,"Data");
  _migrationMarker=Path.Combine(_dataDirectory,"legacy-imported.flag");_store=new(_dataDirectory);_validate=validate;
  _encryptedStore=encryptedStore;
  _bootSession=(bootSession??(()=>WindowsBootSession.Current))();
  _bootSequence=bootSequence is not null ? bootSequence() : bootSession is null ? WindowsBootSession.ReadBootSequence() : null;
  _startupEventId=startupEvent is not null ? startupEvent() : bootSession is null ? WindowsBootSession.ReadStartupEvent() : null;
  _history.Changed+=HistoryChanged;
 }
 private int EffectiveRetention=>_settings.HistoryRetentionDays==0?-1:_settings.HistoryRetentionDays;
 public void Configure(AppSettings settings)
 {
  lock(_gate)
  {
   if(_disposed||_disposing)return;
   CancelPending();_initializing=true;
   try
   {
    var priorSettings=_settings;bool first=!_configured;_settings=settings.Normalize();
    bool policyChanged=priorSettings.HistoryRetentionDays!=_settings.HistoryRetentionDays||priorSettings.SensitiveMode!=_settings.SensitiveMode||
     priorSettings.DetectPotentialPasswords!=_settings.DetectPotentialPasswords||priorSettings.ExcludePasswordManagers!=_settings.ExcludePasswordManagers||
     priorSettings.SensitiveHistorySeconds!=_settings.SensitiveHistorySeconds||!priorSettings.ExcludedApplications.SequenceEqual(_settings.ExcludedApplications,StringComparer.OrdinalIgnoreCase);
    if(!_configured)
    {
     _configured=true;var result=LoadArchive();
     if(result.Error is {} error){_error=error;_ordinaryActive=false;return;}
     var archive=result.Archive;
     if(archive is not null)
     {
      if(_history.Entries.Count>0||_history.Collections.Count>0){_error="HistoryStorageOpenRestartRequired";return;}
      // Only positively identified boot changes may discard ordinary session data.
      // Old schemas carry no boot mark and are imported without destructive guessing.
      if(_settings.HistoryRetentionDays==0&&archive.BootSessionId is not null&&_bootSession is null)
      { _error="HistoryBootSessionUnavailable";return; }
      bool sameBootGuid = archive.BootSessionId is not null && archive.BootSessionId == _bootSession;
      bool changedSequence = archive.BootSequence is int saved && _bootSequence is int current && current != saved;
      bool changedEvent = archive.StartupEventId is long savedEvent && _startupEventId is long currentEvent && currentEvent != savedEvent;
      if(_settings.HistoryRetentionDays==0 && archive.BootSessionId is {} previous && (previous != _bootSession || changedSequence || changedEvent))
       archive=archive with{Entries=archive.Entries.Where(x=>x.IsPinned||x.CollectionIds.Count>0).ToArray()};
      else if (sameBootGuid)
      {
       // A missing event could conceal a hybrid boot. Never mix new records into an
       // archive with an unverified boundary, or expire those new records on retry.
       if (_settings.HistoryRetentionDays==0 && archive.StartupEventId.HasValue && !_startupEventId.HasValue)
       { _error="HistoryBootSessionUnavailable";return; }
       _bootSequence ??= archive.BootSequence;
      }
      _history.RestoreArchive(archive,true,EffectiveRetention,_validate);
     }
     _loaded=true;
    }
    if(!_loaded)return;
    if(_settings.HistoryRetentionDays==0&&_bootSession is null)
    { _ordinaryActive=false;_error="HistoryBootSessionUnavailable";return; }
    _ordinaryActive=true;
    if(first||policyChanged)_revision++;
    if(_history.PurgeRetention(_settings.HistoryRetentionDays)>0)_revision++;
    if(_revision!=_savedRevision||_error is not null)ScheduleWrite();
   }
   finally{_initializing=false;}
  }
 }
 private void HistoryChanged()
 {
  lock(_gate)
  {
   if(_disposed||_disposing||_initializing)return;
   _revision++;if(_ordinaryActive&&_loaded)ScheduleWrite();
  }
  StateChanged?.Invoke();
 }
 private HistoryArchiveLoadResult LoadArchive()
 {
  try
  {
   if(!Directory.Exists(_baseDirectory))return new(null,"HistoryStorageUnavailable");
   Directory.CreateDirectory(_dataDirectory);
   if(_encryptedStore is not null)return new(_encryptedStore.TakeInitialArchive(),null);
   var current=_store.Load();
   if(current.Error is not null||current.Archive is not null||EntryExists(_migrationMarker))return current;
   return new SQLiteHistoryStore(_baseDirectory).Load();
  }
  catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
  {return new(null,"HistoryStorageUnavailable");}
 }
 private static bool EntryExists(string path)
 {
  try{File.GetAttributes(path);return true;}
  catch(FileNotFoundException){return false;}
  catch(DirectoryNotFoundException){return false;}
 }
 private string? SaveSnapshot(HistoryArchive archive)
 {
  if(_encryptedStore is not null)return _encryptedStore.Save(archive).Error;
  var result=_store.Save(archive);if(!result.Success)return result.Error;
  try
  {
   if(EntryExists(_migrationMarker))return (File.GetAttributes(_migrationMarker)&FileAttributes.Directory)!=0?"HistoryStorageMetadataWarning":null;
   FileStream marker;
   try{marker=new FileStream(_migrationMarker,FileMode.CreateNew,FileAccess.Write,FileShare.Read);}
   catch(IOException)when(EntryExists(_migrationMarker)&&(File.GetAttributes(_migrationMarker)&FileAttributes.Directory)==0){return null;}
   using(marker){marker.Write("1\n"u8);marker.Flush(flushToDisk:true);}return null;
  }
  catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException){return "HistoryStorageMetadataWarning";}
 }
 private void CancelPending(){_pending?.Cancel();_pending?.Dispose();_pending=null;}
 private void SaveCurrent(CancellationToken token=default)
 {
  // Disk transactions serialize here, without holding the lock used by capture/UI.
  lock(_saveGate)
  {
   HistoryArchive archive;long revision;
   lock(_gate)
   {
    if(token.IsCancellationRequested||_disposed||!_loaded||!_ordinaryActive||_revision==_savedRevision&&_error is null)return;
    revision=_revision;
    archive=CaptureArchive();
   }
   var error=SaveSnapshot(archive);
   lock(_gate){if(!_disposed){_error=error;if(error is null)_savedRevision=revision;}}
  }
 }
 private HistoryArchive CaptureArchive()
 {
  var ids=_history.Entries.Select(x=>x.Id).ToHashSet();
  return _history.ExportArchive(ids,true,EffectiveRetention) with
  {
   BootSessionId=_settings.HistoryRetentionDays==0?_bootSession:null,
   BootSequence=_settings.HistoryRetentionDays==0?_bootSequence:null,
   StartupEventId=_settings.HistoryRetentionDays==0?_startupEventId:null
  };
 }
 public void EnableProtection(char[] password,string recoveryKey)
 {
  lock(_saveGate)
  {
   SaveCurrent();
   HistoryArchive archive;long revision;
   lock(_gate)
   {
    if(!_ordinaryActive||!_loaded||_disposed||_disposing||_encryptedStore is not null||_error is not null||
       EntryExists(Path.Combine(_baseDirectory,"history.db")))throw new InvalidOperationException();
    archive=CaptureArchive();revision=_revision;
   }
   var store=EncryptedHistoryStore.ProtectProfile(_dataDirectory,archive,password,recoveryKey);
   lock(_gate){_encryptedStore=store;_savedRevision=revision;_error=null;}
   }
 }
 public void ChangeProtectionPassword(char[] current,char[] replacement,string? recoveryKey)
 {
  lock(_saveGate)
  {
   if(_encryptedStore is null)throw new InvalidOperationException();
   _encryptedStore.ChangeProfilePassword(current,replacement,recoveryKey);
  }
 }
 public void BackupProtection(string destination)
 {
  lock(_saveGate)
  {
   SaveCurrent();
   if(Error is not null || _encryptedStore is null)throw new InvalidOperationException();
   _encryptedStore.BackupProtectedProfile(destination);
  }
 }
 private void ScheduleWrite()
 {
  CancelPending();var source=new CancellationTokenSource();_pending=source;var token=source.Token;
  _write=Task.Run(async()=>
  {
   try{await Task.Delay(_encryptedStore is null?250:1000,token).ConfigureAwait(false);SaveCurrent(token);StateChanged?.Invoke();}
   catch(OperationCanceledException){}
  });
 }
 public async Task FlushAsync(){Task task;lock(_gate)task=_write;await task.ConfigureAwait(false);}
 public void Dispose()
 {
  lock(_gate){if(_disposed||_disposing)return;_disposing=true;CancelPending();_history.Changed-=HistoryChanged;}
  try{SaveCurrent();} // Final synchronous flush, including edits still waiting on autosave.
  finally{lock(_gate){_disposed=true;_encryptedStore?.Dispose();}}
 }
}

