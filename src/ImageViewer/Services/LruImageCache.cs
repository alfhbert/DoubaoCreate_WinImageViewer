using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ImageViewer.Decoding;
using ImageViewer.Models;
using ImageViewer.Utilities;

namespace ImageViewer.Services
{
    public interface IImageCache
    {
        Task<DecodedImage> GetAsync(ImageEntry entry, int? targetWidth, CancellationToken cancellationToken);

        void Prefetch(IEnumerable<ImageEntry> neighbors, int? targetWidth);

        void Clear();

        int Count { get; }

        long ApproximateBytes { get; }
    }

    /// <summary>
    /// LRU 位图缓存：按条目数与字节预算淘汰，支持相邻图片预加载，
    /// 同一张图并发请求时只解码一次。
    /// </summary>
    public sealed class LruImageCache : IImageCache
    {
        private sealed class CacheItem
        {
            public string Key;
            public DecodedImage Image;
            public long Bytes;
        }

        private readonly IDecoderHost _host;
        private readonly object _gate = new object();
        private readonly Dictionary<string, LinkedListNode<CacheItem>> _map = new Dictionary<string, LinkedListNode<CacheItem>>();
        private readonly LinkedList<CacheItem> _order = new LinkedList<CacheItem>();
        private readonly Dictionary<string, Task<DecodedImage>> _inFlight = new Dictionary<string, Task<DecodedImage>>();

        private int _maxItems;
        private long _maxBytes;
        private long _bytes;

        public LruImageCache(IDecoderHost host, int maxItems, long maxBytes)
        {
            if (host == null)
            {
                throw new ArgumentNullException("host");
            }

            _host = host;
            _maxItems = Math.Max(2, maxItems);
            _maxBytes = Math.Max(64L * 1024 * 1024, maxBytes);
        }

        public int Count
        {
            get
            {
                lock (_gate)
                {
                    return _map.Count;
                }
            }
        }

        public long ApproximateBytes
        {
            get
            {
                lock (_gate)
                {
                    return _bytes;
                }
            }
        }

        public void SetBudget(int maxItems, long maxBytes)
        {
            lock (_gate)
            {
                _maxItems = Math.Max(2, maxItems);
                _maxBytes = Math.Max(64L * 1024 * 1024, maxBytes);
                Trim();
            }
        }

        public async Task<DecodedImage> GetAsync(ImageEntry entry, int? targetWidth, CancellationToken cancellationToken)
        {
            if (entry == null)
            {
                return null;
            }

            string key = BuildKey(entry, targetWidth);
            DecodedImage cached = null;
            Task<DecodedImage> pending = null;

            lock (_gate)
            {
                LinkedListNode<CacheItem> node;
                if (_map.TryGetValue(key, out node))
                {
                    _order.Remove(node);
                    _order.AddFirst(node);
                    cached = node.Value.Image;
                }
                else
                {
                    _inFlight.TryGetValue(key, out pending);
                }
            }

            if (cached != null)
            {
                return cached;
            }

            if (pending != null)
            {
                return await pending.ConfigureAwait(false);
            }

            Task<DecodedImage> task = _host.DecodeAsync(entry.Path, targetWidth, cancellationToken);
            lock (_gate)
            {
                _inFlight[key] = task;
            }

            try
            {
                DecodedImage decoded = await task.ConfigureAwait(false);
                Store(key, decoded);
                return decoded;
            }
            finally
            {
                lock (_gate)
                {
                    Task<DecodedImage> running;
                    if (_inFlight.TryGetValue(key, out running) && ReferenceEquals(running, task))
                    {
                        _inFlight.Remove(key);
                    }
                }
            }
        }

        public void Prefetch(IEnumerable<ImageEntry> neighbors, int? targetWidth)
        {
            if (neighbors == null)
            {
                return;
            }

            foreach (ImageEntry entry in neighbors)
            {
                if (entry == null || !_host.IsSupported(entry.Path))
                {
                    continue;
                }

                string key = BuildKey(entry, targetWidth);
                lock (_gate)
                {
                    if (_map.ContainsKey(key) || _inFlight.ContainsKey(key))
                    {
                        continue;
                    }
                }

                // 预加载属于尽力而为：失败只写日志，不影响当前图片
                Task prefetchTask = PrefetchAsync(entry, targetWidth);
                GC.KeepAlive(prefetchTask);
            }
        }

        public void Clear()
        {
            lock (_gate)
            {
                _map.Clear();
                _order.Clear();
                _bytes = 0;
            }
        }

        private async Task PrefetchAsync(ImageEntry entry, int? targetWidth)
        {
            try
            {
                await GetAsync(entry, targetWidth, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogService.Warn("预加载失败：" + entry.Path + " " + ex.Message);
            }
        }

        private void Store(string key, DecodedImage image)
        {
            if (image == null)
            {
                return;
            }

            long bytes = EstimateBytes(image);
            lock (_gate)
            {
                LinkedListNode<CacheItem> existing;
                if (_map.TryGetValue(key, out existing))
                {
                    _order.Remove(existing);
                    _map.Remove(key);
                    _bytes -= existing.Value.Bytes;
                }

                LinkedListNode<CacheItem> node = new LinkedListNode<CacheItem>(new CacheItem
                {
                    Key = key,
                    Image = image,
                    Bytes = bytes
                });

                _order.AddFirst(node);
                _map[key] = node;
                _bytes += bytes;
                Trim();
            }
        }

        private void Trim()
        {
            while ((_map.Count > _maxItems || _bytes > _maxBytes) && _order.Last != null)
            {
                LinkedListNode<CacheItem> last = _order.Last;
                _order.RemoveLast();
                _map.Remove(last.Value.Key);
                _bytes -= last.Value.Bytes;
            }
        }

        private static long EstimateBytes(DecodedImage image)
        {
            long pixels = (long)image.PixelWidth * image.PixelHeight;
            return pixels * 4L + 64L * 1024L;
        }

        private static string BuildKey(ImageEntry entry, int? targetWidth)
        {
            int width = targetWidth.HasValue ? targetWidth.Value : 0;
            return entry.Path + "|" + width + "|" + entry.LastModified.Ticks;
        }
    }
}
