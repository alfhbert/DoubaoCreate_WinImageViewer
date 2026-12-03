using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace ImageViewer.Decoding
{
    /// <summary>
    /// 解码器基类：提供按扩展名匹配的默认 <see cref="CanDecode"/> 与
    /// 基于 <see cref="DecodeAsync"/> 的默认缩略图实现，插件通常只需实现三个方法。
    /// </summary>
    public abstract class DecoderBase : IImageDecoder
    {
        public abstract DecoderInfo Info { get; }

        public virtual bool CanDecode(string path)
        {
            if (string.IsNullOrEmpty(path) || Info == null)
            {
                return false;
            }

            string extension = Path.GetExtension(path).ToLowerInvariant();
            for (int i = 0; i < Info.Extensions.Count; i++)
            {
                string declared = Info.Extensions[i];
                if (declared == "*")
                {
                    return true;
                }

                if (string.Equals(declared, extension, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        public abstract Task<ImageMeta> ProbeAsync(string path, CancellationToken cancellationToken);

        public abstract Task<DecodedImage> DecodeAsync(string path, int? targetWidth, CancellationToken cancellationToken);

        /// <summary>默认实现：走一次降采样解码。能更省成本的解码器建议重写。</summary>
        public virtual async Task<BitmapSource> LoadThumbnailAsync(string path, int targetWidth, CancellationToken cancellationToken)
        {
            DecodedImage decoded = await DecodeAsync(path, targetWidth, cancellationToken).ConfigureAwait(false);
            return decoded == null ? null : decoded.Bitmap;
        }
    }
}
