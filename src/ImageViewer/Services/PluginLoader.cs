using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using ImageViewer.Decoding;
using ImageViewer.Utilities;

namespace ImageViewer.Services
{
    /// <summary>单个插件程序集的加载结果。</summary>
    public sealed class PluginLoadResult
    {
        public string FilePath { get; set; }

        public string AssemblyName { get; set; }

        public int RegisteredDecoders { get; set; }

        public string Error { get; set; }

        /// <summary>true 表示程序集成功加载并至少注册成功一个解码器。</summary>
        public bool Success
        {
            get { return string.IsNullOrEmpty(Error) && RegisteredDecoders > 0; }
        }
    }

    /// <summary>
    /// 解码器插件加载器：扫描目录中的 *.dll，实例化其中所有 IImageDecoder 实现并注册。
    /// 单个插件失败只记录日志并继续，不影响内置解码器。
    /// 注意：插件在进程内运行、拥有与主程序相同权限，只应放置可信来源的程序集。
    /// </summary>
    public static class PluginLoader
    {
        public const string ContractAssembly = "ImageViewer.DecoderContracts";
        public const string HostAssembly = "ImageViewer";

        /// <summary>按顺序扫描若干目录并加载插件（不存在或不可读的目录会被跳过）。</summary>
        public static IReadOnlyList<PluginLoadResult> LoadPlugins(DecoderRegistry registry, IEnumerable<string> directories)
        {
            List<PluginLoadResult> results = new List<PluginLoadResult>();
            if (registry == null || directories == null)
            {
                return results;
            }

            foreach (string directory in directories)
            {
                if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
                {
                    continue;
                }

                string[] files;
                try
                {
                    files = Directory.GetFiles(directory, "*.dll", SearchOption.TopDirectoryOnly);
                }
                catch (Exception ex)
                {
                    LogService.Warn("无法枚举插件目录 " + directory + "：" + ex.Message);
                    continue;
                }

                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (string file in files)
                {
                    string assemblyName = Path.GetFileNameWithoutExtension(file);
                    if (string.Equals(assemblyName, HostAssembly, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(assemblyName, ContractAssembly, StringComparison.OrdinalIgnoreCase))
                    {
                        // 主程序与契约程序集不当作插件
                        continue;
                    }

                    results.Add(LoadAssembly(registry, file));
                }
            }

            return results;
        }

        private static PluginLoadResult LoadAssembly(DecoderRegistry registry, string filePath)
        {
            PluginLoadResult result = new PluginLoadResult();
            result.FilePath = filePath;

            try
            {
                Assembly assembly = Assembly.LoadFrom(filePath);
                result.AssemblyName = assembly.GetName().Name;

                Type[] types = GetLoadableTypes(assembly);
                int registered = 0;

                foreach (Type type in types)
                {
                    if (type == null || type.IsAbstract || type.IsInterface)
                    {
                        continue;
                    }

                    if (!typeof(IImageDecoder).IsAssignableFrom(type))
                    {
                        continue;
                    }

                    if (type.GetConstructor(Type.EmptyTypes) == null)
                    {
                        LogService.Warn("跳过解码器 " + type.FullName + "：缺少无参构造函数");
                        continue;
                    }

                    try
                    {
                        IImageDecoder decoder = (IImageDecoder)Activator.CreateInstance(type);
                        if (registry.Register(decoder))
                        {
                            registered++;
                        }
                    }
                    catch (Exception ex)
                    {
                        LogService.Error("实例化解码器失败：" + type.FullName, ex);
                    }
                }

                result.RegisteredDecoders = registered;

                LogService.Info("插件加载：" + filePath + "，注册 " + registered + " 个解码器");
            }
            catch (BadImageFormatException ex)
            {
                result.Error = "不是有效的 .NET 程序集：" + ex.Message;
                LogService.Warn("插件加载失败 " + filePath + "：" + result.Error);
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
                LogService.Error("插件加载失败：" + filePath, ex);
            }

            return result;
        }

        private static Type[] GetLoadableTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                LogService.Warn("插件部分类型无法加载：" + assembly.GetName().Name);

                List<Type> loadable = new List<Type>();
                if (ex.Types != null)
                {
                    foreach (Type type in ex.Types)
                    {
                        if (type != null)
                        {
                            loadable.Add(type);
                        }
                    }
                }

                return loadable.ToArray();
            }
        }
    }
}
