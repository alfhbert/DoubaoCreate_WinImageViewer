using System;
using System.IO;
using System.Text;

namespace ImageViewer.Utilities
{
    /// <summary>
    /// 轻量文件日志，写入 %LOCALAPPDATA%\ImageViewer\logs\app.log。
    /// 日志只记录本地事件，不外发。
    /// </summary>
    public static class LogService
    {
        private static readonly object Gate = new object();
        private static string _logFile;
        private static bool _initialized;

        public static string LogFolder
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ImageViewer", "logs");
            }
        }

        public static void Initialize()
        {
            lock (Gate)
            {
                if (_initialized)
                {
                    return;
                }

                try
                {
                    Directory.CreateDirectory(LogFolder);
                    _logFile = Path.Combine(LogFolder, "app.log");
                    _initialized = true;
                }
                catch
                {
                    // 日志不可用不应影响主流程
                    _initialized = false;
                }
            }
        }

        public static void Info(string message)
        {
            Write("INFO", message, null);
        }

        public static void Warn(string message)
        {
            Write("WARN", message, null);
        }

        public static void Error(string message, Exception exception)
        {
            Write("ERROR", message, exception);
        }

        private static void Write(string level, string message, Exception exception)
        {
            lock (Gate)
            {
                try
                {
                    if (!_initialized)
                    {
                        Directory.CreateDirectory(LogFolder);
                        _logFile = Path.Combine(LogFolder, "app.log");
                        _initialized = true;
                    }

                    RotateIfNeeded();

                    var builder = new StringBuilder();
                    builder.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
                    builder.Append(" [").Append(level).Append("] ");
                    builder.Append(message);
                    if (exception != null)
                    {
                        builder.AppendLine();
                        builder.Append(exception);
                    }

                    File.AppendAllText(_logFile, builder.ToString() + Environment.NewLine, Encoding.UTF8);
                }
                catch
                {
                    // 忽略日志写入失败
                }
            }
        }

        private static void RotateIfNeeded()
        {
            try
            {
                FileInfo info = new FileInfo(_logFile);
                if (!info.Exists || info.Length < 2 * 1024 * 1024)
                {
                    return;
                }

                string backup = Path.Combine(LogFolder, "app.1.log");
                if (File.Exists(backup))
                {
                    File.Delete(backup);
                }

                File.Move(_logFile, backup);
            }
            catch
            {
                // 轮转失败不影响写日志
            }
        }
    }
}
