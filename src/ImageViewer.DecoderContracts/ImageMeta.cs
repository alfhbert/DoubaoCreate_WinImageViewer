using System.Collections.Generic;

namespace ImageViewer.Decoding
{
    /// <summary>
    /// 图片元信息：来自容器/帧头与 EXIF（若解码器提供）。
    /// 插件解码器需要尽量填充 PixelWidth/PixelHeight，其余字段可留空。
    /// </summary>
    public sealed class ImageMeta
    {
        public ImageMeta()
        {
            Exif = new Dictionary<string, string>();
            DpiX = 96d;
            DpiY = 96d;
            Orientation = 1;
        }

        /// <summary>原始像素宽度（未应用 EXIF 方向）。</summary>
        public int PixelWidth { get; set; }

        /// <summary>原始像素高度（未应用 EXIF 方向）。</summary>
        public int PixelHeight { get; set; }

        /// <summary>容器/编解码器名称，例如 "Built-in JPEG Codec"。</summary>
        public string ContainerFormat { get; set; }

        /// <summary>原始像素格式描述。</summary>
        public string PixelFormat { get; set; }

        public double DpiX { get; set; }

        public double DpiY { get; set; }

        /// <summary>EXIF 方向标记 1..8。</summary>
        public int Orientation { get; set; }

        /// <summary>基础 EXIF 项，缺失项不会出现在字典中。</summary>
        public Dictionary<string, string> Exif { get; set; }

        public long PixelCount
        {
            get { return (long)PixelWidth * (long)PixelHeight; }
        }

        public bool IsOrientationSwapped
        {
            get { return Orientation >= 5 && Orientation <= 8; }
        }

        /// <summary>应用 EXIF 方向后的显示宽高。</summary>
        public int DisplayWidth
        {
            get { return IsOrientationSwapped ? PixelHeight : PixelWidth; }
        }

        public int DisplayHeight
        {
            get { return IsOrientationSwapped ? PixelWidth : PixelHeight; }
        }

        public string SizeText
        {
            get { return DisplayWidth + " × " + DisplayHeight; }
        }
    }
}
