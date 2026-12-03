using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageViewer.Decoding;

namespace PxvDecoder
{
    /// <summary>
    /// 示例解码器插件：让查看器直接支持 .pxv（纯文本像素格式）。
    /// 把本程序集放进主程序的 plugins 目录即可生效，主程序无需任何改动。
    /// 文件格式：
    ///   PXV1
    ///   &lt;宽度&gt; &lt;高度&gt;
    ///   w*h 个 RRGGBB 十六进制值（空白分隔，可跨行）
    /// </summary>
    public sealed class PxvImageDecoder : DecoderBase
    {
        private static readonly DecoderInfo DecoderMetadata = CreateInfo();

        public override DecoderInfo Info
        {
            get { return DecoderMetadata; }
        }

        private static DecoderInfo CreateInfo()
        {
            DecoderInfo info = new DecoderInfo("sample.pxv", "示例 PXV 解码器", 300, ".pxv");
            info.Version = "1.0";
            info.Description = "演示插件：解析纯文本 PXV 格式（PXV1 + 宽高 + 逐像素 RRGGBB）";
            return info;
        }

        public override Task<ImageMeta> ProbeAsync(string path, CancellationToken cancellationToken)
        {
            return Task.Run(() => PxvFile.Read(path).ToMeta(), cancellationToken);
        }

        public override Task<DecodedImage> DecodeAsync(string path, int? targetWidth, CancellationToken cancellationToken)
        {
            return Task.Run(() => Decode(path, targetWidth), cancellationToken);
        }

        private DecodedImage Decode(string path, int? targetWidth)
        {
            PxvFile file = PxvFile.Read(path);
            ImageMeta meta = file.ToMeta();

            bool downsampled = false;
            BitmapSource bitmap;

            if (targetWidth.HasValue && targetWidth.Value > 0 && file.Width > targetWidth.Value)
            {
                int targetHeight = Math.Max(1, (int)Math.Round(file.Height * (double)targetWidth.Value / file.Width));
                byte[] scaled = NearestNeighbor(file.Pixels, file.Width, file.Height, targetWidth.Value, targetHeight);
                bitmap = CreateBitmap(scaled, targetWidth.Value, targetHeight);
                downsampled = true;
            }
            else
            {
                bitmap = CreateBitmap(file.Pixels, file.Width, file.Height);
            }

            return new DecodedImage(bitmap, meta, downsampled, Info);
        }

        private static BitmapSource CreateBitmap(byte[] bgraPixels, int width, int height)
        {
            WriteableBitmap bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
            bitmap.WritePixels(new Int32Rect(0, 0, width, height), bgraPixels, width * 4, 0);
            bitmap.Freeze();
            return bitmap;
        }

        /// <summary>最近邻缩放：示例插件保持实现简单，真实插件应按需选择高质量缩放。</summary>
        private static byte[] NearestNeighbor(byte[] source, int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
        {
            byte[] target = new byte[targetWidth * targetHeight * 4];
            for (int y = 0; y < targetHeight; y++)
            {
                int sourceY = (int)((long)y * sourceHeight / targetHeight);
                int sourceRow = sourceY * sourceWidth * 4;
                int targetRow = y * targetWidth * 4;

                for (int x = 0; x < targetWidth; x++)
                {
                    int sourceX = (int)((long)x * sourceWidth / targetWidth);
                    int sourceOffset = sourceRow + sourceX * 4;
                    int targetOffset = targetRow + x * 4;

                    target[targetOffset] = source[sourceOffset];
                    target[targetOffset + 1] = source[sourceOffset + 1];
                    target[targetOffset + 2] = source[sourceOffset + 2];
                    target[targetOffset + 3] = source[sourceOffset + 3];
                }
            }

            return target;
        }

        /// <summary>PXV 文件的解析结果。</summary>
        private sealed class PxvFile
        {
            public int Width { get; private set; }

            public int Height { get; private set; }

            /// <summary>Bgra32 像素缓冲区。</summary>
            public byte[] Pixels { get; private set; }

            public ImageMeta ToMeta()
            {
                ImageMeta meta = new ImageMeta();
                meta.PixelWidth = Width;
                meta.PixelHeight = Height;
                meta.ContainerFormat = "PXV（示例插件）";
                meta.PixelFormat = "Bgra32";
                meta.DpiX = 96d;
                meta.DpiY = 96d;
                return meta;
            }

            public static PxvFile Read(string path)
            {
                if (string.IsNullOrEmpty(path))
                {
                    throw new ArgumentException("路径为空", "path");
                }

                using (StreamReader reader = new StreamReader(path, Encoding.UTF8, true))
                {
                    string magic = reader.ReadLine();
                    if (magic == null || magic.Trim() != "PXV1")
                    {
                        throw new InvalidDataException("不是 PXV 文件：缺少 PXV1 文件头");
                    }

                    int[] size = ReadSize(reader);
                    int width = size[0];
                    int height = size[1];

                    if (width <= 0 || height <= 0)
                    {
                        throw new InvalidDataException("PXV 尺寸非法：" + width + "x" + height);
                    }

                    if ((long)width * height > 40000000L)
                    {
                        throw new InvalidDataException("PXV 尺寸过大：" + width + "x" + height);
                    }

                    int expected = width * height;
                    byte[] pixels = new byte[expected * 4];

                    string remainder = reader.ReadToEnd();
                    string[] tokens = remainder.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

                    if (tokens.Length < expected)
                    {
                        throw new InvalidDataException("PXV 像素数据不足：需要 " + expected + " 个，实际 " + tokens.Length + " 个");
                    }

                    for (int i = 0; i < expected; i++)
                    {
                        int rgb = ParseColor(tokens[i], i);
                        int offset = i * 4;
                        pixels[offset] = (byte)(rgb & 0xFF);              // B
                        pixels[offset + 1] = (byte)((rgb >> 8) & 0xFF);   // G
                        pixels[offset + 2] = (byte)((rgb >> 16) & 0xFF);  // R
                        pixels[offset + 3] = 0xFF;                        // A
                    }

                    PxvFile file = new PxvFile();
                    file.Width = width;
                    file.Height = height;
                    file.Pixels = pixels;
                    return file;
                }
            }

            private static int[] ReadSize(StreamReader reader)
            {
                string line = reader.ReadLine();
                if (line == null)
                {
                    throw new InvalidDataException("PXV 文件缺少尺寸行");
                }

                string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                {
                    throw new InvalidDataException("PXV 尺寸行格式应为「宽度 高度」");
                }

                int width;
                int height;
                if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out width)
                    || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out height))
                {
                    throw new InvalidDataException("PXV 尺寸不是整数：" + line.Trim());
                }

                return new[] { width, height };
            }

            private static int ParseColor(string token, int index)
            {
                string value = token.Trim();
                if (value.StartsWith("#", StringComparison.Ordinal))
                {
                    value = value.Substring(1);
                }

                if (value.Length != 6)
                {
                    throw new InvalidDataException("第 " + index.ToString() + " 个像素颜色值非法：" + token);
                }

                int rgb;
                if (!int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb))
                {
                    throw new InvalidDataException("第 " + index.ToString() + " 个像素颜色值非法：" + token);
                }

                return rgb;
            }
        }
    }
}
