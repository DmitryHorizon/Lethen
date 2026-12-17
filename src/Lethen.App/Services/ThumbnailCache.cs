using System.Windows;
using System.Windows.Media.Imaging;
using Lethen.Core;
using Lethen.Windows;
namespace Lethen.App.Services;

// Realized cards request previews; one decoder, 8 MiB RAM-only LRU.
public sealed class ThumbnailCache
{
    private const long MaximumBytes=8*1024*1024;
    private readonly Dictionary<Guid,(BitmapSource Bitmap,long Bytes,LinkedListNode<Guid> Node)> _cache=new();
    private readonly HashSet<Guid> _pending=new(),_failed=new();
    private readonly LinkedList<Guid> _lru=new();
    private readonly SemaphoreSlim _decoder=new(1,1);
    private HashSet<Guid> _active=new();
    private long _bytes;
    private int _generation;
    public event Action? Ready;
    public BitmapSource? Get(HistoryEntry entry)
    {
        if(entry.Kind is not ("Image" or "Files"))return null;
        if(_cache.TryGetValue(entry.Id,out var hit)){_lru.Remove(hit.Node);_lru.AddLast(hit.Node);return hit.Bitmap;}
        if(_failed.Contains(entry.Id)||_pending.Contains(entry.Id)||_pending.Count>=20)return null;
        int generation=_generation;_pending.Add(entry.Id);
        _=Task.Run(async ()=>
        {
            BitmapSource? image=null;
            await _decoder.WaitAsync();
            try
            {
                if(generation==Volatile.Read(ref _generation))
                {
                    if(entry.Kind=="Files")image=FileImagePreview.Load(entry,320);
                    else
                    {
                        var formats=entry.Formats;
                        foreach(var format in new[]{"PNG","CF_DIBV5","CF_DIB"})
                            if(formats.TryGetValue(format,out var bytes))
                            {image=ClipboardPayloadValidator.CreateImagePreview(format,bytes,320);if(image is not null)break;}
                    }
                }
            }
            catch(Exception ex)when(ex is not OutOfMemoryException){}
            finally{_decoder.Release();}
            var dispatcher=Application.Current?.Dispatcher;
            if(dispatcher is null||dispatcher.HasShutdownStarted)return;
            _=dispatcher.BeginInvoke(()=>
            {
                _pending.Remove(entry.Id);
                if(generation!=_generation||!_active.Contains(entry.Id))return;
                if(image is null){_failed.Add(entry.Id);return;}
                long cost=(long)image.PixelWidth*image.PixelHeight*4;
                if(cost>MaximumBytes){_failed.Add(entry.Id);return;}
                while(_bytes+cost>MaximumBytes&&_lru.First is {} first)Remove(first.Value);
                var node=_lru.AddLast(entry.Id);_cache[entry.Id]=(image,cost,node);_bytes+=cost;Ready?.Invoke();
            });
        });
        return null;
    }
    public void Retain(HashSet<Guid> ids)
    {
        _active=ids;
        foreach(var id in _cache.Keys.Where(x=>!ids.Contains(x)).ToArray())Remove(id);
        _failed.RemoveWhere(x=>!ids.Contains(x));
    }
    private void Remove(Guid id){var entry=_cache[id];_cache.Remove(id);_lru.Remove(entry.Node);_bytes-=entry.Bytes;}
    public void Clear(){Interlocked.Increment(ref _generation);_cache.Clear();_lru.Clear();_active.Clear();_failed.Clear();_bytes=0;}
}

