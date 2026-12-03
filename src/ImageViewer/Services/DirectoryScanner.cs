using System;
using System.Collections.Generic;
using System.IO;
using ImageViewer.Models;
using ImageViewer.Utilities;

namespace ImageViewer.Services
{
    public interface IDirectoryScanner
    {
        /// <summary>
        /// 扫描目标文件所在目录内的全部受支持图片，按文件名自然排序。
        /// 目录不可读时退化为只包含该文件的列表。
        /// </summary>
        IReadOnlyList<ImageEntry> Scan(string filePath);
    }

    public sealed class DirectoryScanner : IDirectoryScanner
    {
        private readonly FormatCatalog _catalog;

        public DirectoryScanner(FormatCatalog catalog)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException("catalog");
            }

            _catalog = catalog;
        }

        public IReadOnlyList<ImageEntry> Scan(string filePath)
        {
            List<ImageEntry> result = new List<ImageEntry>();
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return result;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(filePath);
            }
            catch (Exception ex)
            {
                LogService.Warn("路径无法解析：" + filePath + " " + ex.Message);
                return result;
            }

            ImageEntry target = CreateEntry(fullPath);
            string folder = Path.GetDirectoryName(fullPath);

            if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
            {
                try
                {
                    foreach (FileInfo file in new DirectoryInfo(folder).GetFiles())
                    {
                        if (_catalog.IsSupported(file.FullName))
                        {
                            result.Add(new ImageEntry(file.FullName, file.Length, file.LastWriteTime));
                        }
                    }
                }
                catch (Exception ex)
                {
                    LogService.Warn("目录扫描失败：" + folder + " " + ex.Message);
                }
            }

            if (target != null && !result.Exists(item => string.Equals(item.Path, fullPath, StringComparison.OrdinalIgnoreCase)))
            {
                result.Add(target);
            }

            result.Sort((left, right) => NaturalCompare(left.FileName, right.FileName));
            return result;
        }

        private static ImageEntry CreateEntry(string fullPath)
        {
            try
            {
                FileInfo info = new FileInfo(fullPath);
                if (!info.Exists)
                {
                    return null;
                }

                return new ImageEntry(info.FullName, info.Length, info.LastWriteTime);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>文件名自然排序：IMG_2 排在 IMG_10 之前。</summary>
        private static int NaturalCompare(string left, string right)
        {
            if (left == null)
            {
                return right == null ? 0 : -1;
            }

            if (right == null)
            {
                return 1;
            }

            int i = 0;
            int j = 0;
            while (i < left.Length && j < right.Length)
            {
                char a = left[i];
                char b = right[j];

                if (char.IsDigit(a) && char.IsDigit(b))
                {
                    int startA = i;
                    int startB = j;
                    while (i < left.Length && char.IsDigit(left[i]))
                    {
                        i++;
                    }

                    while (j < right.Length && char.IsDigit(right[j]))
                    {
                        j++;
                    }

                    string numberA = left.Substring(startA, i - startA).TrimStart('0');
                    string numberB = right.Substring(startB, j - startB).TrimStart('0');
                    if (numberA.Length != numberB.Length)
                    {
                        return numberA.Length - numberB.Length;
                    }

                    int digitResult = string.CompareOrdinal(numberA, numberB);
                    if (digitResult != 0)
                    {
                        return digitResult;
                    }

                    continue;
                }

                int charResult = char.ToUpperInvariant(a).CompareTo(char.ToUpperInvariant(b));
                if (charResult != 0)
                {
                    return charResult;
                }

                i++;
                j++;
            }

            return (left.Length - i) - (right.Length - j);
        }
    }
}
