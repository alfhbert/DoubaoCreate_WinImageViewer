using System;
using System.Collections.Generic;

namespace ImageViewer.Decoding
{
    /// <summary>
    /// 解码器的自描述信息。插件在注册时会由主程序校验：
    /// Id 唯一、ApiVersion 匹配、Extensions 规范化。
    /// </summary>
    public sealed class DecoderInfo
    {
        public DecoderInfo(string id, string displayName, int priority, params string[] extensions)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("解码器 Id 不能为空", "id");
            }

            Id = id.Trim();
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? id.Trim() : displayName.Trim();
            Priority = priority;
            Extensions = NormalizeExtensions(extensions);
            Version = "1.0";
            Description = string.Empty;
            ApiVersion = DecoderPluginApi.CurrentVersion;
        }

        /// <summary>唯一标识，例如 "builtin.wic"、"plugin.pxv"。用于日志与展示。</summary>
        public string Id { get; }

        /// <summary>界面上显示的解码器名称。</summary>
        public string DisplayName { get; }

        /// <summary>插件作者自填的版本号，仅用于展示与排障。</summary>
        public string Version { get; set; }

        /// <summary>一句话说明（可选）。</summary>
        public string Description { get; set; }

        /// <summary>优先级，数值越大越先被尝试（内置 WIC 为 100）。</summary>
        public int Priority { get; }

        /// <summary>声明支持的扩展名（小写、带前导点），"*" 表示由 CanDecode 自行判定。</summary>
        public IReadOnlyList<string> Extensions { get; }

        /// <summary>契约版本，必须等于 <see cref="DecoderPluginApi.CurrentVersion"/> 才会被加载。</summary>
        public int ApiVersion { get; set; }

        /// <summary>是否声明支持任意扩展名。</summary>
        public bool SupportsAnyExtension
        {
            get
            {
                for (int i = 0; i < Extensions.Count; i++)
                {
                    if (Extensions[i] == "*")
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public override string ToString()
        {
            return DisplayName + " (" + Id + ")";
        }

        private static IReadOnlyList<string> NormalizeExtensions(string[] extensions)
        {
            List<string> result = new List<string>();
            if (extensions == null)
            {
                return result;
            }

            foreach (string raw in extensions)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                string value = raw.Trim().ToLowerInvariant();
                if (value == "*")
                {
                    result.Add("*");
                    continue;
                }

                if (!value.StartsWith(".", StringComparison.Ordinal))
                {
                    value = "." + value;
                }

                if (!result.Contains(value))
                {
                    result.Add(value);
                }
            }

            return result;
        }
    }
}
