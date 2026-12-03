using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace ImageViewer.Decoding
{
    /// <summary>解码结果：可直接呈现的位图 + 元信息 + 产出它的解码器。</summary>
    public sealed class DecodedImage
    {
        public DecodedImage(BitmapSource bitmap, ImageMeta meta, bool isDownsampled, DecoderInfo decoder)
        {
            Bitmap = bitmap;
            Meta = meta;
            IsDownsampled = isDownsampled;
            Decoder = decoder;
        }

        /// <summary>
        /// 位图。约定：解码器应返回已 <c>Freeze</c> 的 32bpp(Bgra32/Bgr32) 位图，
        /// 已在解码器内部应用 EXIF 方向；这样主程序可跨线程安全使用。
        /// </summary>
        public BitmapSource Bitmap { get; }

        public ImageMeta Meta { get; }

        /// <summary>是否为降采样结果（主程序据此提示"预览降采样"）。</summary>
        public bool IsDownsampled { get; }

        /// <summary>实际产出此结果的解码器。</summary>
        public DecoderInfo Decoder { get; }

        public int PixelWidth
        {
            get { return Bitmap == null ? 0 : Bitmap.PixelWidth; }
        }

        public int PixelHeight
        {
            get { return Bitmap == null ? 0 : Bitmap.PixelHeight; }
        }
    }

    /// <summary>
    /// 解码器插件契约。实现该接口并把程序集放进 plugins 目录即可被主程序接管，
    /// 无需修改主程序任何代码。
    /// </summary>
    public interface IImageDecoder
    {
        /// <summary>自描述信息：唯一 Id、显示名、优先级、扩展名、契约版本。</summary>
        DecoderInfo Info { get; }

        /// <summary>
        /// 是否由本解码器处理该文件。默认实现按扩展名匹配，
        /// 需要按文件头（magic bytes）判定时请重写。
        /// </summary>
        bool CanDecode(string path);

        /// <summary>只读文件头，返回尺寸/格式/EXIF，不应解码整幅像素。</summary>
        Task<ImageMeta> ProbeAsync(string path, CancellationToken cancellationToken);

        /// <summary>
        /// 解码像素。<paramref name="targetWidth"/> 为期望宽度（用于降采样），null 表示原始分辨率。
        /// </summary>
        Task<DecodedImage> DecodeAsync(string path, int? targetWidth, CancellationToken cancellationToken);

        /// <summary>解码缩略图（宽度约 <paramref name="targetWidth"/>）。</summary>
        Task<BitmapSource> LoadThumbnailAsync(string path, int targetWidth, CancellationToken cancellationToken);
    }
}
