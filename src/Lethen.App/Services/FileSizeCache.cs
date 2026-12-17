using System.Windows.Threading;
using Lethen.Core;
namespace Lethen.App.Services;

// File references stay small in history. Read their actual sizes off the UI thread, once per session entry.
public sealed class FileSizeCache:IDisposable
{
 private readonly Dictionary<Guid,long?> _values=[];
 private readonly HashSet<Guid> _pending=[];
 private HashSet<Guid> _active=[];
 private readonly Dispatcher _dispatcher=Dispatcher.CurrentDispatcher;
 private readonly CancellationTokenSource _stop=new();
 private bool _disposed;
 public event Action? Ready;
 public bool TryGet(HistoryEntry entry,out long? bytes)
 {
  if(_values.TryGetValue(entry.Id,out bytes))return true;
  if(!_disposed&&_pending.Count<20&&_pending.Add(entry.Id))_ = LoadAsync(entry);
  return false;
 }
 private async Task LoadAsync(HistoryEntry entry)
 {
  long? bytes=null;
  try{bytes=await EntryDetails.ReadFileBytesAsync(entry,_stop.Token).ConfigureAwait(false);}
  catch(OperationCanceledException){return;}
  if(_dispatcher.HasShutdownStarted)return;
  _= _dispatcher.BeginInvoke(()=>{
   _pending.Remove(entry.Id);
   if(_disposed||!_active.Contains(entry.Id))return;
   _values[entry.Id]=bytes;Ready?.Invoke();
  });
 }
 public void Retain(HashSet<Guid> ids){_active=ids;foreach(var id in _values.Keys.Where(x=>!ids.Contains(x)).ToArray())_values.Remove(id);}
 public void Dispose(){_disposed=true;_stop.Cancel();_stop.Dispose();_values.Clear();_active.Clear();Ready=null;}
}
