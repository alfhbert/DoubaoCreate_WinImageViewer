using System;
using System.IO;

namespace ImageViewer.Models
{
    /// <summary>
    /// 目录中的一个图片文件条目（轻量元数据，不含像素）。
    /// </summary>
    public sealed class ImageEntry
    {
        public ImageEntry(string path, long fileSize, DateTime lastModified)
        {
            Path = path;
            FileSize = fileSize;
            LastModified = lastModified;
        }

        public string Path { get; }

        public string FileName
        {
            get { return System.IO.Path.GetFileName(Path); }
        }

        public string Folder
        {
            get { return System.IO.Path.GetDirectoryName(Path); }
        }

        public string Extension
        {
            get { return System.IO.Path.GetExtension(Path).ToLowerInvariant(); }
        }

        public long FileSize { get; }

        public DateTime LastModified { get; }

        public override string ToString()
        {
            return FileName;
        }
    }
}
