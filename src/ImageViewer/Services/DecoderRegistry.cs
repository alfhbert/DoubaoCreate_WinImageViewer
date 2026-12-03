using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using ImageViewer.Decoding;
using ImageViewer.Utilities;

namespace ImageViewer.Services
{
    /// <summary>
    /// 查看器对解码能力的最小依赖面。视图模型只依赖它，
    /// 因此新增/替换解码器（含插件）无需改动任何上层代码。
    /// </summary>
    public interface IDecoderHost
    {
        IReadOnlyList<DecoderInfo> Decoders { get; }

        IReadOnlyList<string> SupportedExtensions { get; }

        bool IsSupported(string path);

        /// <summary>当前文件将被哪个解码器处理（用于信息面板展示），无匹配时返回 null。</summary>
        DecoderInfo FindDecoderInfo(string path);

        Task<ImageMeta> ProbeAsync(string path, CancellationToken cancellationToken);

        Task<DecodedImage> DecodeAsync(string path, int? targetWidth, CancellationToken cancellationToken);

        Task<BitmapSource> LoadThumbnailAsync(string path, int targetWidth, CancellationToken cancellationToken);
    }

    /// <summary>
    /// 解码器注册表：按扩展名索引、按优先级排序、逐个回退。
    /// 一个文件可被多个解码器声明支持，解码失败时会自动尝试下一个，
    /// 因此插件可以安全地"叠"在内置解码器之上。
    /// </summary>
    public sealed class DecoderRegistry : IDecoderHost
    {
        private readonly object _gate = new object();
        private readonly List<IImageDecoder> _decoders = new List<IImageDecoder>();
        private readonly Dictionary<string, List<IImageDecoder>> _byExtension = new Dictionary<string, List<IImageDecoder>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<IImageDecoder> _wildcardDecoders = new List<IImageDecoder>();
        private readonly Dictionary<IImageDecoder, int> _registrationOrder = new Dictionary<IImageDecoder, int>();
        private int _orderCounter;
        private IReadOnlyList<string> _supportedExtensions = new List<string>();

        public IReadOnlyList<DecoderInfo> Decoders
        {
            get
            {
                lock (_gate)
                {
                    List<DecoderInfo> list = new List<DecoderInfo>(_decoders.Count);
                    for (int i = 0; i < _decoders.Count; i++)
                    {
                        list.Add(_decoders[i].Info);
                    }

                    return list;
                }
            }
        }

        public IReadOnlyList<string> SupportedExtensions
        {
            get { return _supportedExtensions; }
        }

        /// <summary>注册解码器；Id 重复、契约版本不符或声明为空时拒绝并写日志。</summary>
        public bool Register(IImageDecoder decoder)
        {
            if (decoder == null)
            {
                LogService.Warn("注册解码器失败：实例为空");
                return false;
            }

            DecoderInfo info;
            try
            {
                info = decoder.Info;
            }
            catch (Exception ex)
            {
                LogService.Warn("注册解码器失败：读取 Info 异常 " + ex.Message);
                return false;
            }

            if (info == null)
            {
                LogService.Warn("注册解码器失败：Info 为空");
                return false;
            }

            if (info.ApiVersion != DecoderPluginApi.CurrentVersion)
            {
                LogService.Warn("拒绝解码器 " + info.Id + "：契约版本 " + info.ApiVersion + " 与当前 " + DecoderPluginApi.CurrentVersion + " 不匹配");
                return false;
            }

            if (info.Extensions.Count == 0)
            {
                LogService.Warn("拒绝解码器 " + info.Id + "：未声明任何扩展名");
                return false;
            }

            lock (_gate)
            {
                for (int i = 0; i < _decoders.Count; i++)
                {
                    if (string.Equals(_decoders[i].Info.Id, info.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        LogService.Warn("拒绝解码器 " + info.Id + "：Id 已存在");
                        return false;
                    }
                }

                _decoders.Add(decoder);
                _registrationOrder[decoder] = _orderCounter++;
                RebuildIndex();
            }

            LogService.Info("已注册解码器：" + info + "，优先级 " + info.Priority);
            return true;
        }

        public bool IsSupported(string path)
        {
            return GetCandidates(path).Count > 0;
        }

        public DecoderInfo FindDecoderInfo(string path)
        {
            List<IImageDecoder> candidates = GetCandidates(path);
            return candidates.Count > 0 ? candidates[0].Info : null;
        }

        public async Task<ImageMeta> ProbeAsync(string path, CancellationToken cancellationToken)
        {
            List<IImageDecoder> candidates = GetCandidates(path);
            if (candidates.Count == 0)
            {
                throw new NotSupportedException("没有可用的解码器：" + Path.GetFileName(path));
            }

            Exception lastError = null;
            foreach (IImageDecoder decoder in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    ImageMeta meta = await decoder.ProbeAsync(path, cancellationToken).ConfigureAwait(false);
                    if (meta != null)
                    {
                        return meta;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    LogService.Warn("解码器 " + decoder.Info.Id + " 读取文件头失败，尝试下一个：" + ex.Message);
                }
            }

            throw new InvalidOperationException("所有解码器都无法读取该文件：" + Path.GetFileName(path), lastError);
        }

        public async Task<DecodedImage> DecodeAsync(string path, int? targetWidth, CancellationToken cancellationToken)
        {
            List<IImageDecoder> candidates = GetCandidates(path);
            if (candidates.Count == 0)
            {
                throw new NotSupportedException("没有可用的解码器：" + Path.GetFileName(path));
            }

            Exception lastError = null;
            foreach (IImageDecoder decoder in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    DecodedImage decoded = await decoder.DecodeAsync(path, targetWidth, cancellationToken).ConfigureAwait(false);
                    if (decoded != null && decoded.Bitmap != null)
                    {
                        if (decoder != candidates[0])
                        {
                            LogService.Info("解码器回退生效：" + Path.GetFileName(path) + " 由 " + decoder.Info.Id + " 处理");
                        }

                        return decoded;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    LogService.Warn("解码器 " + decoder.Info.Id + " 解码失败，尝试下一个：" + ex.Message);
                }
            }

            throw new InvalidOperationException("所有解码器都无法解码该文件：" + Path.GetFileName(path), lastError);
        }

        public async Task<BitmapSource> LoadThumbnailAsync(string path, int targetWidth, CancellationToken cancellationToken)
        {
            List<IImageDecoder> candidates = GetCandidates(path);
            foreach (IImageDecoder decoder in candidates)
            {
                try
                {
                    BitmapSource thumb = await decoder.LoadThumbnailAsync(path, targetWidth, cancellationToken).ConfigureAwait(false);
                    if (thumb != null)
                    {
                        return thumb;
                    }
                }
                catch (OperationCanceledException)
                {
                    return null;
                }
                catch (Exception ex)
                {
                    LogService.Warn("解码器 " + decoder.Info.Id + " 生成缩略图失败：" + ex.Message);
                }
            }

            // 缩略图属于可选能力：失败不抛出，界面显示占位即可
            return null;
        }

        private void RebuildIndex()
        {
            _byExtension.Clear();
            _wildcardDecoders.Clear();

            List<string> extensions = new List<string>();
            foreach (IImageDecoder decoder in _decoders)
            {
                DecoderInfo info = decoder.Info;
                if (info.SupportsAnyExtension)
                {
                    _wildcardDecoders.Add(decoder);
                    continue;
                }

                foreach (string extension in info.Extensions)
                {
                    List<IImageDecoder> bucket;
                    if (!_byExtension.TryGetValue(extension, out bucket))
                    {
                        bucket = new List<IImageDecoder>();
                        _byExtension[extension] = bucket;
                    }

                    bucket.Add(decoder);

                    if (!extensions.Contains(extension))
                    {
                        extensions.Add(extension);
                    }
                }
            }

            extensions.Sort(StringComparer.Ordinal);
            _supportedExtensions = extensions;
        }

        private List<IImageDecoder> GetCandidates(string path)
        {
            List<IImageDecoder> result = new List<IImageDecoder>();
            if (string.IsNullOrEmpty(path))
            {
                return result;
            }

            string extension = Path.GetExtension(path).ToLowerInvariant();

            lock (_gate)
            {
                List<IImageDecoder> bucket;
                if (_byExtension.TryGetValue(extension, out bucket))
                {
                    result.AddRange(bucket);
                }

                result.AddRange(_wildcardDecoders);
            }

            if (result.Count == 0)
            {
                return result;
            }

            // 高优先级在前；同优先级时后注册者优先（便于插件覆盖内置行为）
            result.Sort((left, right) =>
            {
                int byPriority = right.Info.Priority.CompareTo(left.Info.Priority);
                if (byPriority != 0)
                {
                    return byPriority;
                }

                int leftOrder = _registrationOrder.ContainsKey(left) ? _registrationOrder[left] : 0;
                int rightOrder = _registrationOrder.ContainsKey(right) ? _registrationOrder[right] : 0;
                return rightOrder.CompareTo(leftOrder);
            });

            List<IImageDecoder> matched = new List<IImageDecoder>(result.Count);
            for (int i = 0; i < result.Count; i++)
            {
                IImageDecoder decoder = result[i];
                try
                {
                    if (decoder.CanDecode(path))
                    {
                        matched.Add(decoder);
                    }
                }
                catch (Exception ex)
                {
                    LogService.Warn("解码器 " + decoder.Info.Id + " 的 CanDecode 抛异常：" + ex.Message);
                }
            }

            return matched;
        }
    }
}
