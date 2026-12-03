using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageViewer.Decoding;

namespace ImageViewer.Services
{
    /// <summary>
    /// 内置解码器：基于 WIC（Windows Imaging Component），全部走系统编解码器，不引入第三方图像库。
    /// 作为插件注册表中的普通一员注册，优先级 100；插件可用更高优先级覆盖个别格式。
    /// </summary>
    public sealed class WicImageDecoder : DecoderBase
    {
        private static readonly DecoderInfo DecoderMetadata = CreateInfo();

        public override DecoderInfo Info
        {
            get { return DecoderMetadata; }
        }

        private static DecoderInfo CreateInfo()
        {
            DecoderInfo info = new DecoderInfo(
                "builtin.wic",
                "WIC 内置解码器",
                100,
                ".bmp", ".dib", ".png", ".jpg", ".jpeg", ".jpe", ".jfif",
                ".gif", ".tif", ".tiff", ".ico", ".jxr", ".wdp", ".wmp", ".hdp");
            info.Version = "1.0";
            info.Description = "Windows Imaging Component 内置编解码器";
            return info;
        }

        public override Task<ImageMeta> ProbeAsync(string path, CancellationToken cancellationToken)
        {
            return Task.Run(() => Probe(path), cancellationToken);
        }

        public override Task<DecodedImage> DecodeAsync(string path, int? targetWidth, CancellationToken cancellationToken)
        {
            return Task.Run(() => Decode(path, targetWidth), cancellationToken);
        }

        public override Task<BitmapSource> LoadThumbnailAsync(string path, int targetWidth, CancellationToken cancellationToken)
        {
            return Task.Run(() => DecodeThumbnail(path, targetWidth), cancellationToken);
        }

        private static BitmapSource DecodeThumbnail(string path, int targetWidth)
        {
            BitmapImage image = new BitmapImage();
            using (FileStream stream = OpenRead(path))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = Math.Max(16, targetWidth);
                image.StreamSource = stream;
                image.EndInit();
            }

            image.Freeze();
            return image;
        }

        /// <summary>只读文件头：尺寸、编解码器、像素格式、EXIF。</summary>
        private ImageMeta Probe(string path)
        {
            ImageMeta meta = new ImageMeta();

            using (FileStream stream = OpenRead(path))
            {
                BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.None);
                BitmapFrame frame = PickFrame(decoder);

                meta.PixelWidth = frame.PixelWidth;
                meta.PixelHeight = frame.PixelHeight;
                meta.DpiX = frame.DpiX > 0 ? frame.DpiX : 96d;
                meta.DpiY = frame.DpiY > 0 ? frame.DpiY : 96d;
                meta.PixelFormat = frame.Format.ToString();

                try
                {
                    BitmapCodecInfo codec = decoder.CodecInfo;
                    if (codec != null && !string.IsNullOrEmpty(codec.FriendlyName))
                    {
                        meta.ContainerFormat = codec.FriendlyName;
                    }
                }
                catch
                {
                    // 某些容器不暴露 CodecInfo
                }

                if (string.IsNullOrEmpty(meta.ContainerFormat))
                {
                    meta.ContainerFormat = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
                }

                ReadMetadata(frame, meta);
            }

            return meta;
        }

        /// <summary>解码像素并统一为 Bgra32，应用 EXIF 方向。</summary>
        private DecodedImage Decode(string path, int? targetWidth)
        {
            ImageMeta meta = Probe(path);

            int decodeWidth = 0;
            bool downsampled = false;
            if (targetWidth.HasValue && targetWidth.Value > 0 && meta.PixelWidth > targetWidth.Value)
            {
                decodeWidth = targetWidth.Value;
                downsampled = true;
            }

            BitmapImage image = new BitmapImage();
            using (FileStream stream = OpenRead(path))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                if (decodeWidth > 0)
                {
                    // 由 WIC 缩放器在解码阶段降采样，避免大图全分辨率驻留内存
                    image.DecodePixelWidth = decodeWidth;
                }

                image.EndInit();
            }

            image.Freeze();

            BitmapSource source = ApplyOrientation(image, meta.Orientation);

            if (source.Format != PixelFormats.Bgra32 && source.Format != PixelFormats.Bgr32)
            {
                source = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0d);
            }

            try
            {
                if (source.CanFreeze)
                {
                    source.Freeze();
                }
            }
            catch
            {
                // 冻结失败只会退化为 UI 线程内复制，不阻断显示
            }

            return new DecodedImage(source, meta, downsampled, Info);
        }

        private static FileStream OpenRead(string path)
        {
            // 允许读取被其它程序以写方式占用的文件
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);
        }

        /// <summary>多帧容器（ICO/TIFF）取面积最大的一帧。</summary>
        private static BitmapFrame PickFrame(BitmapDecoder decoder)
        {
            BitmapFrame best = null;
            for (int i = 0; i < decoder.Frames.Count; i++)
            {
                BitmapFrame frame = decoder.Frames[i];
                long area = (long)frame.PixelWidth * frame.PixelHeight;
                if (best == null || area > (long)best.PixelWidth * best.PixelHeight)
                {
                    best = frame;
                }
            }

            return best ?? decoder.Frames[0];
        }

        private static void ReadMetadata(BitmapFrame frame, ImageMeta meta)
        {
            BitmapMetadata metadata;
            try
            {
                metadata = frame.Metadata as BitmapMetadata;
            }
            catch
            {
                metadata = null;
            }

            if (metadata == null)
            {
                return;
            }

            object orientation = Query(metadata, "/app1/ifd/{ushort=274}", "/ifd/{ushort=274}");
            int orientationValue = ToInt(orientation, 1);
            if (orientationValue >= 1 && orientationValue <= 8)
            {
                meta.Orientation = orientationValue;
            }

            AddExif(meta, "相机制造商", NormalizeValue(Query(metadata,
                "/app1/ifd/{ushort=271}",
                "/ifd/{ushort=271}")));

            AddExif(meta, "相机型号", NormalizeValue(Query(metadata,
                "/app1/ifd/{ushort=272}",
                "/ifd/{ushort=272}")));

            string taken = NormalizeValue(Query(metadata,
                "/app1/ifd/exif/{ushort=36867}",
                "/ifd/exif/{ushort=36867}",
                "/app1/ifd/{ushort=306}",
                "/ifd/{ushort=306}"));
            AddExif(meta, "拍摄时间", PrettifyExifDate(taken));

            string exposure = NormalizeValue(Query(metadata,
                "/app1/ifd/exif/{ushort=33434}",
                "/ifd/exif/{ushort=33434}"));
            if (!string.IsNullOrEmpty(exposure) && exposure.IndexOf('/') > 0)
            {
                AddExif(meta, "曝光时间", exposure + " s");
            }

            string iso = NormalizeValue(Query(metadata,
                "/app1/ifd/exif/{ushort=34855}",
                "/ifd/exif/{ushort=34855}"));
            AddExif(meta, "ISO", iso);
        }

        private static object Query(BitmapMetadata metadata, params string[] paths)
        {
            foreach (string path in paths)
            {
                try
                {
                    object value = metadata.GetQuery(path);
                    if (value != null)
                    {
                        return value;
                    }
                }
                catch
                {
                    // 该容器没有此查询项，继续尝试下一个路径
                }
            }

            return null;
        }

        private static void AddExif(ImageMeta meta, string key, string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }

            meta.Exif[key] = value;
        }

        private static string NormalizeValue(object value)
        {
            if (value == null)
            {
                return null;
            }

            if (value is string)
            {
                string text = ((string)value).Trim();
                return text.Length == 0 ? null : text;
            }

            if (value is ushort || value is short || value is int || value is uint || value is byte || value is long)
            {
                return value.ToString();
            }

            if (value is double || value is float)
            {
                return ((double)value).ToString("0.##", CultureInfo.InvariantCulture);
            }

            return null;
        }

        private static int ToInt(object value, int fallback)
        {
            if (value == null)
            {
                return fallback;
            }

            try
            {
                if (value is ushort)
                {
                    return (int)(ushort)value;
                }

                if (value is int)
                {
                    return (int)value;
                }

                if (value is uint)
                {
                    return (int)(uint)value;
                }

                if (value is short)
                {
                    return (int)(short)value;
                }

                if (value is string)
                {
                    int parsed;
                    if (int.TryParse((string)value, out parsed))
                    {
                        return parsed;
                    }
                }
            }
            catch
            {
                // 忽略异常值
            }

            return fallback;
        }

        private static string PrettifyExifDate(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return null;
            }

            string text = value.Trim();
            if (text.Length >= 16 && text[4] == ':' && text[7] == ':')
            {
                return text.Substring(0, 4) + "-" + text.Substring(5, 2) + "-" + text.Substring(8, 2)
                    + " " + text.Substring(11, 5);
            }

            return text;
        }

        /// <summary>按 EXIF Orientation 1..8 旋转/镜像位图。</summary>
        private static BitmapSource ApplyOrientation(BitmapSource source, int orientation)
        {
            if (source == null || orientation <= 1 || orientation > 8)
            {
                return source;
            }

            switch (orientation)
            {
                case 2:
                    return new TransformedBitmap(source, new ScaleTransform(-1, 1));
                case 3:
                    return new TransformedBitmap(source, new RotateTransform(180));
                case 4:
                    return new TransformedBitmap(source, new ScaleTransform(1, -1));
                case 5:
                    return new TransformedBitmap(
                        new TransformedBitmap(source, new RotateTransform(90)),
                        new ScaleTransform(-1, 1));
                case 6:
                    return new TransformedBitmap(source, new RotateTransform(90));
                case 7:
                    return new TransformedBitmap(
                        new TransformedBitmap(source, new RotateTransform(270)),
                        new ScaleTransform(-1, 1));
                case 8:
                    return new TransformedBitmap(source, new RotateTransform(270));
                default:
                    return source;
            }
        }
    }
}
