using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using ImageViewer.Decoding;
using ImageViewer.Models;
using ImageViewer.Services;
using ImageViewer.Utilities;

namespace ImageViewer.ViewModels
{
    /// <summary>
    /// 主视图模型：持有当前目录的图片列表、当前索引、当前位图与提示信息，
    /// 负责协调解码、缓存、目录扫描与相邻预加载。UI 层只读取状态、发出交互命令。
    /// </summary>
    public sealed class MainViewModel : INotifyPropertyChanged
    {
        /// <summary>超过 24MP 的图片先降采样解码，避免全分辨率驻留内存。</summary>
        private const long LargeImagePixelThreshold = 24000000L;

        private const int LargeImageDecodeWidth = 4096;

        /// <summary>本轮最多排队的缩略图数量：超大目录只加载当前附近的图，滚动到远处再补。</summary>
        private const int ThumbnailBatchLimit = 320;

        private const int ThumbnailWidth = 128;

        private readonly IDecoderHost _host;
        private readonly IImageCache _cache;
        private readonly IDirectoryScanner _scanner;
        private readonly NavigationService _navigation;
        private readonly FormatCatalog _catalog;

        private IReadOnlyList<ImageEntry> _entries = new List<ImageEntry>();
        private List<ThumbItem> _thumbItems = new List<ThumbItem>();
        private CancellationTokenSource _loadCts;
        private CancellationTokenSource _thumbCts;
        private int _index = -1;
        private int _previewDecodeWidth = LargeImageDecodeWidth;
        private DecodedImage _decoded;
        private string _message = string.Empty;
        private bool _isLoading;

        public MainViewModel(IDecoderHost host, IImageCache cache, IDirectoryScanner scanner, NavigationService navigation, FormatCatalog catalog)
        {
            if (host == null)
            {
                throw new ArgumentNullException("host");
            }

            _host = host;
            _catalog = catalog ?? throw new ArgumentNullException("catalog");
            _cache = cache ?? throw new ArgumentNullException("cache");
            _scanner = scanner ?? throw new ArgumentNullException("scanner");
            _navigation = navigation ?? throw new ArgumentNullException("navigation");
            Thumbs = new ObservableCollection<ThumbItem>();
        }

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>当前位图已更换，视图需要重新计算适应窗口的缩放与位置。</summary>
        public event EventHandler ImageChanged;

        public ObservableCollection<ThumbItem> Thumbs { get; }

        public IReadOnlyList<ImageEntry> Entries
        {
            get { return _entries; }
        }

        public int Index
        {
            get { return _index; }
        }

        public ImageEntry CurrentEntry
        {
            get
            {
                if (_index < 0 || _index >= _entries.Count)
                {
                    return null;
                }

                return _entries[_index];
            }
        }

        public BitmapSource CurrentImage { get; private set; }

        /// <summary>
        /// 大图预览解码宽度：由视图按当前视口宽度注入（默认 4096）。
        /// 窗口小的时候解码更窄，省内存也更快出图；切到 1:1 时会重新解码全分辨率。
        /// </summary>
        public int PreviewDecodeWidth
        {
            get { return _previewDecodeWidth; }
            set
            {
                int normalized = Math.Min(LargeImageDecodeWidth, Math.Max(1024, value));
                if (normalized != _previewDecodeWidth)
                {
                    _previewDecodeWidth = normalized;
                }
            }
        }

        public bool IsDownsampled
        {
            get { return _decoded != null && _decoded.IsDownsampled; }
        }

        public string Message
        {
            get { return _message; }
            private set
            {
                if (_message == value)
                {
                    return;
                }

                _message = value;
                OnPropertyChanged("Message");
            }
        }

        public bool IsLoading
        {
            get { return _isLoading; }
            private set
            {
                if (_isLoading == value)
                {
                    return;
                }

                _isLoading = value;
                OnPropertyChanged("IsLoading");
            }
        }

        public string WindowTitle
        {
            get
            {
                ImageEntry entry = CurrentEntry;
                return entry == null ? "基础图片查看器" : entry.FileName + " - 基础图片查看器";
            }
        }

        public string IndexText
        {
            get
            {
                if (_entries.Count == 0 || _index < 0)
                {
                    return string.Empty;
                }

                return (_index + 1).ToString() + " / " + _entries.Count.ToString();
            }
        }

        public string MetaText
        {
            get
            {
                ImageEntry entry = CurrentEntry;
                DecodedImage decoded = _decoded;
                if (entry == null)
                {
                    return string.Empty;
                }

                if (decoded == null)
                {
                    return _catalog.GetDisplayName(entry.Path) + " · " + FormatHelper.FormatBytes(entry.FileSize);
                }

                ImageMeta meta = decoded.Meta;
                string text = _catalog.GetDisplayName(entry.Path)
                    + " · " + meta.DisplayWidth.ToString() + " × " + meta.DisplayHeight.ToString()
                    + " · " + FormatHelper.FormatBytes(entry.FileSize);

                if (decoded.IsDownsampled)
                {
                    text += " · 预览降采样";
                }

                return text;
            }
        }

        /// <summary>信息面板展示的分组字段（标题/值），由视图渲染。</summary>
        public List<KeyValuePair<string, string>> BuildInfoFields()
        {
            List<KeyValuePair<string, string>> fields = new List<KeyValuePair<string, string>>();
            ImageEntry entry = CurrentEntry;
            if (entry == null)
            {
                return fields;
            }

            fields.Add(new KeyValuePair<string, string>("文件名", entry.FileName));
            fields.Add(new KeyValuePair<string, string>("路径", entry.Path));

            DecodedImage decoded = _decoded;
            if (decoded != null)
            {
                ImageMeta meta = decoded.Meta;
                fields.Add(new KeyValuePair<string, string>("尺寸", meta.DisplayWidth + " × " + meta.DisplayHeight + " 像素"));

                if (meta.DisplayWidth != meta.PixelWidth || meta.DisplayHeight != meta.PixelHeight)
                {
                    fields.Add(new KeyValuePair<string, string>("原始尺寸", meta.PixelWidth + " × " + meta.PixelHeight + " 像素（已按 EXIF 方向旋转）"));
                }

                fields.Add(new KeyValuePair<string, string>("格式", meta.ContainerFormat ?? _catalog.GetDisplayName(entry.Path)));
                fields.Add(new KeyValuePair<string, string>("像素格式", meta.PixelFormat ?? "未知"));
                fields.Add(new KeyValuePair<string, string>("DPI", Math.Round(meta.DpiX).ToString() + " × " + Math.Round(meta.DpiY).ToString()));

                if (decoded.IsDownsampled)
                {
                    fields.Add(new KeyValuePair<string, string>("解码尺寸", decoded.PixelWidth + " × " + decoded.PixelHeight + " 像素（大图降采样）"));
                }

                DecoderInfo decoderInfo = decoded.Decoder;
                if (decoderInfo != null)
                {
                    fields.Add(new KeyValuePair<string, string>("解码器", decoderInfo.DisplayName + "（" + decoderInfo.Id + "，优先级 " + decoderInfo.Priority.ToString() + "）"));
                }

                foreach (KeyValuePair<string, string> pair in meta.Exif)
                {
                    fields.Add(new KeyValuePair<string, string>(pair.Key, pair.Value));
                }
            }

            fields.Add(new KeyValuePair<string, string>("文件大小", FormatHelper.FormatBytes(entry.FileSize) + "（" + entry.FileSize.ToString("N0") + " 字节）"));
            fields.Add(new KeyValuePair<string, string>("修改时间", FormatHelper.FormatDateTime(entry.LastModified)));
            fields.Add(new KeyValuePair<string, string>("同目录图片", _entries.Count.ToString() + " 张"));

            return fields;
        }

        /// <summary>打开指定文件，并以其所在目录的图片构成浏览序列。</summary>
        public async Task<bool> OpenPathAsync(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(path);
            }
            catch (Exception ex)
            {
                LogService.Warn("路径无效：" + path + " " + ex.Message);
                SetMessage("路径无效：" + path);
                return false;
            }

            if (!File.Exists(fullPath))
            {
                SetMessage("文件不存在：" + fullPath);
                LogService.Warn("文件不存在：" + fullPath);
                return false;
            }

            IReadOnlyList<ImageEntry> entries = _scanner.Scan(fullPath);
            if (entries == null || entries.Count == 0)
            {
                SetMessage("无法访问该文件所在的目录：" + fullPath);
                return false;
            }

            _entries = entries;
            _index = IndexOfPath(fullPath);
            RebuildThumbnails();

            if (!_host.IsSupported(fullPath))
            {
                _decoded = null;
                CurrentImage = null;
                SetMessage(_catalog.NeedsExternalCodec(fullPath)
                    ? "该格式需要额外编解码器（HEIF/WebP 需安装 Microsoft Store 图像扩展）：" + Path.GetFileName(fullPath)
                    : "不支持的图片格式：" + Path.GetFileName(fullPath));
                NotifyStateChanged();
                RaiseImageChanged();
                return false;
            }

            bool loaded = await LoadCurrentAsync();
            StartThumbnailLoading();
            return loaded;
        }

        public async Task<bool> GoToAsync(int index)
        {
            if (_entries.Count == 0)
            {
                return false;
            }

            int normalized = _navigation.Normalize(index, _entries.Count);
            if (normalized == _index)
            {
                return false;
            }

            _index = normalized;
            OnPropertyChanged("Index");
            return await LoadCurrentAsync();
        }

        public async Task NextAsync()
        {
            if (_entries.Count <= 1)
            {
                return;
            }

            _index = _navigation.Next(_index < 0 ? 0 : _index, _entries.Count);
            OnPropertyChanged("Index");
            await LoadCurrentAsync();
        }

        public async Task PreviousAsync()
        {
            if (_entries.Count <= 1)
            {
                return;
            }

            _index = _navigation.Previous(_index < 0 ? -1 : _index, _entries.Count);
            OnPropertyChanged("Index");
            await LoadCurrentAsync();
        }

        /// <summary>用户要求查看原始分辨率时，替换掉降采样位图。</summary>
        public async Task<bool> EnsureFullResolutionAsync()
        {
            if (_decoded == null || !_decoded.IsDownsampled)
            {
                return false;
            }

            ImageEntry entry = CurrentEntry;
            if (entry == null)
            {
                return false;
            }

            try
            {
                DecodedImage full = await _host.DecodeAsync(entry.Path, null, CancellationToken.None);
                ApplyDecoded(full, entry);
                return true;
            }
            catch (Exception ex)
            {
                LogService.Error("加载原始分辨率失败：" + entry.Path, ex);
                SetMessage(ex is OutOfMemoryException
                    ? "内存不足，已继续使用降采样预览：" + entry.FileName
                    : "无法加载原始分辨率：" + entry.FileName);
                return false;
            }
        }

        public void ClearCache()
        {
            _cache.Clear();
        }

        private async Task<bool> LoadCurrentAsync()
        {
            if (_index < 0 || _index >= _entries.Count)
            {
                return false;
            }

            ImageEntry entry = _entries[_index];

            if (!_host.IsSupported(entry.Path))
            {
                _decoded = null;
                CurrentImage = null;
                SetMessage(_catalog.NeedsExternalCodec(entry.Path)
                    ? "该格式需要额外编解码器：" + entry.FileName
                    : "不支持的图片格式：" + entry.FileName);
                NotifyStateChanged();
                RaiseImageChanged();
                return false;
            }

            if (_loadCts != null)
            {
                // 只取消不释放：正在执行的解码任务仍会读取该 token 的状态
                _loadCts.Cancel();
            }

            CancellationTokenSource cts = new CancellationTokenSource();
            _loadCts = cts;
            CancellationToken token = cts.Token;

            IsLoading = true;
            Message = string.Empty;

            try
            {
                ImageMeta meta = await _host.ProbeAsync(entry.Path, token);
                if (token.IsCancellationRequested)
                {
                    return false;
                }

                int? targetWidth = meta.PixelCount > LargeImagePixelThreshold ? (int?)_previewDecodeWidth : null;

                DecodedImage decoded = await _cache.GetAsync(entry, targetWidth, token);
                if (token.IsCancellationRequested)
                {
                    return false;
                }

                ApplyDecoded(decoded, entry);
                PrefetchNeighbors(targetWidth);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                LogService.Error("解码失败：" + entry.Path, ex);

                if (ex is OutOfMemoryException)
                {
                    // 内存压力：清空缓存并收缩预算后继续工作
                    _cache.Clear();
                    SetMessage("内存不足，已清空缓存：" + entry.FileName);
                }
                else
                {
                    SetMessage(BuildErrorText(entry, ex));
                }

                _decoded = null;
                CurrentImage = null;
                NotifyStateChanged();
                RaiseImageChanged();
                return false;
            }
            finally
            {
                if (ReferenceEquals(_loadCts, cts))
                {
                    IsLoading = false;
                }
            }
        }

        private void ApplyDecoded(DecodedImage decoded, ImageEntry entry)
        {
            _decoded = decoded;
            CurrentImage = decoded.Bitmap;
            NotifyStateChanged();
            RaiseImageChanged();
        }

        private void PrefetchNeighbors(int? targetWidth)
        {
            if (_entries.Count <= 1)
            {
                return;
            }

            List<ImageEntry> neighbors = new List<ImageEntry>(2);
            int next = _navigation.Next(_index, _entries.Count);
            int previous = _navigation.Previous(_index, _entries.Count);

            if (next != _index && next >= 0 && next < _entries.Count)
            {
                neighbors.Add(_entries[next]);
            }

            if (previous != _index && previous >= 0 && previous < _entries.Count)
            {
                neighbors.Add(_entries[previous]);
            }

            _cache.Prefetch(neighbors, targetWidth);
        }

        private void RebuildThumbnails()
        {
            Thumbs.Clear();
            _thumbItems = new List<ThumbItem>(_entries.Count);
            foreach (ImageEntry entry in _entries)
            {
                ThumbItem item = new ThumbItem(entry);
                _thumbItems.Add(item);
                Thumbs.Add(item);
            }
        }

        private void StartThumbnailLoading()
        {
            if (_thumbCts != null)
            {
                _thumbCts.Cancel();
            }

            _thumbCts = new CancellationTokenSource();
            CancellationToken token = _thumbCts.Token;
            List<ThumbItem> items = BuildThumbnailQueue();

            Task loading = LoadThumbnailsAsync(items, token);
            GC.KeepAlive(loading);
        }

        /// <summary>
        /// 按「离当前图片的距离」给缩略图排队，并限制单轮数量。
        /// 这样打开一个上千张的目录时，第一屏立刻就有图，而不是排在队尾等几十秒。
        /// </summary>
        private List<ThumbItem> BuildThumbnailQueue()
        {
            int count = _thumbItems.Count;
            int budget = Math.Min(count, ThumbnailBatchLimit);
            List<ThumbItem> queue = new List<ThumbItem>(budget);

            if (count == 0)
            {
                return queue;
            }

            int center = _index < 0 || _index >= count ? 0 : _index;
            queue.Add(_thumbItems[center]);

            for (int offset = 1; queue.Count < budget; offset++)
            {
                bool added = false;

                int right = center + offset;
                if (right < count && queue.Count < budget)
                {
                    queue.Add(_thumbItems[right]);
                    added = true;
                }

                int left = center - offset;
                if (left >= 0 && queue.Count < budget)
                {
                    queue.Add(_thumbItems[left]);
                    added = true;
                }

                if (!added)
                {
                    break;
                }
            }

            if (budget < count)
            {
                LogService.Info("缩略图队列：" + count.ToString() + " 张，本轮先加载 " + budget.ToString() + " 张");
            }

            return queue;
        }

        private async Task LoadThumbnailsAsync(List<ThumbItem> items, CancellationToken token)
        {
            SemaphoreSlim gate = new SemaphoreSlim(3, 3);
            List<Task> tasks = new List<Task>(items.Count);
            foreach (ThumbItem item in items)
            {
                tasks.Add(LoadThumbnailAsync(item, gate, token));
            }

            try
            {
                await Task.WhenAll(tasks);
            }
            catch (OperationCanceledException)
            {
                // 切换目录导致取消，无需处理
            }
            finally
            {
                gate.Dispose();
            }
        }

        private async Task LoadThumbnailAsync(ThumbItem item, SemaphoreSlim gate, CancellationToken token)
        {
            try
            {
                await gate.WaitAsync(token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                if (token.IsCancellationRequested || item.Entry == null)
                {
                    return;
                }

                BitmapSource thumb = await _host.LoadThumbnailAsync(item.Entry.Path, ThumbnailWidth, token);
                if (!token.IsCancellationRequested)
                {
                    item.Thumb = thumb;
                }
            }
            catch (OperationCanceledException)
            {
                // 忽略
            }
            catch (Exception ex)
            {
                LogService.Warn("缩略图解码失败：" + item.Entry.Path + " " + ex.Message);
            }
            finally
            {
                gate.Release();
            }
        }

        private int IndexOfPath(string fullPath)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].Path, fullPath, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return _entries.Count > 0 ? 0 : -1;
        }

        private string BuildErrorText(ImageEntry entry, Exception ex)
        {
            if (ex is OutOfMemoryException)
            {
                return "内存不足，无法打开：" + entry.FileName;
            }

            if (ex is FileNotFoundException)
            {
                return "文件已被移动或删除：" + entry.FileName;
            }

            if (ex is UnauthorizedAccessException)
            {
                return "没有读取该文件的权限：" + entry.FileName;
            }

            if (ex is IOException)
            {
                return "文件读取出错或正被其它程序占用：" + entry.FileName;
            }

            // 解码层把"最后一次失败原因"放在 InnerException 里，透出来方便排查插件/损坏文件
            if (ex is InvalidOperationException && ex.InnerException != null && !string.IsNullOrEmpty(ex.InnerException.Message))
            {
                return "无法解码：" + entry.FileName + "（" + ex.InnerException.Message + "）";
            }

            return "无法打开图片（文件可能已损坏或格式不被支持）：" + entry.FileName;
        }

        private void SetMessage(string message)
        {
            Message = message;
        }

        private void NotifyStateChanged()
        {
            OnPropertyChanged("CurrentImage");
            OnPropertyChanged("WindowTitle");
            OnPropertyChanged("IndexText");
            OnPropertyChanged("MetaText");
            OnPropertyChanged("IsDownsampled");
            OnPropertyChanged("CurrentEntry");
        }

        private void RaiseImageChanged()
        {
            EventHandler handler = ImageChanged;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        private void OnPropertyChanged(string propertyName)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs(propertyName));
            }
        }
    }
}
