using System;
using System.Collections.Generic;
using System.IO;

namespace ImageViewer.Services
{
    /// <summary>
    /// 文件格式目录：把"支持哪些格式"统一收敛到解码器注册表，
    /// 插件一旦注册，文件对话框过滤器、目录扫描、拖放校验会自动包含新格式。
    /// </summary>
    public sealed class FormatCatalog
    {
        /// <summary>系统原生不提供、需要额外编解码器扩展的格式。</summary>
        private static readonly string[] ExternalCodecExtensions =
        {
            ".heic", ".heif", ".webp", ".avif", ".jxl", ".jp2"
        };

        private readonly IDecoderHost _host;

        public FormatCatalog(IDecoderHost host)
        {
            if (host == null)
            {
                throw new ArgumentNullException("host");
            }

            _host = host;
        }

        public IReadOnlyList<string> SupportedExtensions
        {
            get { return _host.SupportedExtensions; }
        }

        public bool IsSupported(string path)
        {
            return _host.IsSupported(path);
        }

        /// <summary>是否属于"需要安装编解码器"的格式（且当前没有解码器能处理）。</summary>
        public bool NeedsExternalCodec(string path)
        {
            if (string.IsNullOrEmpty(path) || _host.IsSupported(path))
            {
                return false;
            }

            string extension = Path.GetExtension(path).ToLowerInvariant();
            for (int i = 0; i < ExternalCodecExtensions.Length; i++)
            {
                if (string.Equals(ExternalCodecExtensions[i], extension, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>界面展示用的短格式名（如 JPEG/PNG），未知扩展名回退为大写扩展名。</summary>
        public string GetDisplayName(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".jpg":
                case ".jpeg":
                case ".jpe":
                case ".jfif":
                    return "JPEG";
                case ".png":
                    return "PNG";
                case ".bmp":
                case ".dib":
                    return "BMP";
                case ".gif":
                    return "GIF";
                case ".tif":
                case ".tiff":
                    return "TIFF";
                case ".ico":
                    return "ICO";
                case ".jxr":
                case ".wdp":
                    return "JPEG XR";
                case ".wmp":
                case ".hdp":
                    return "HD Photo";
                case ".heic":
                case ".heif":
                    return "HEIF";
                case ".webp":
                    return "WebP";
                case ".avif":
                    return "AVIF";
                default:
                    return Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
            }
        }

        /// <summary>文件对话框过滤器片段，例如 "*.bmp;*.gif;*.jpg"。</summary>
        public string BuildDialogPattern()
        {
            List<string> patterns = new List<string>();
            IReadOnlyList<string> extensions = _host.SupportedExtensions;

            for (int i = 0; i < extensions.Count; i++)
            {
                string extension = extensions[i];
                if (string.IsNullOrEmpty(extension) || extension == "*")
                {
                    continue;
                }

                patterns.Add("*" + extension);
            }

            if (patterns.Count == 0)
            {
                return "*.*";
            }

            return string.Join(";", patterns);
        }
    }
}
