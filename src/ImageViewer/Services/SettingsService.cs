using System;
using System.IO;
using System.Text.Json;
using ImageViewer.Models;
using ImageViewer.Utilities;

namespace ImageViewer.Services
{
    /// <summary>偏好设置持久化到 %LOCALAPPDATA%\ImageViewer\settings.json。</summary>
    public sealed class SettingsService
    {
        private readonly string _filePath;

        public SettingsService()
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ImageViewer");
            _filePath = Path.Combine(folder, "settings.json");
        }

        public string FilePath
        {
            get { return _filePath; }
        }

        public ViewerState Load()
        {
            try
            {
                if (!File.Exists(_filePath))
                {
                    return new ViewerState();
                }

                string json = File.ReadAllText(_filePath);
                ViewerState state = JsonSerializer.Deserialize<ViewerState>(json);
                return state ?? new ViewerState();
            }
            catch (Exception ex)
            {
                LogService.Warn("读取设置失败：" + ex.Message);
                return new ViewerState();
            }
        }

        public void Save(ViewerState state)
        {
            if (state == null)
            {
                return;
            }

            try
            {
                string folder = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                string json = JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_filePath, json);
            }
            catch (Exception ex)
            {
                LogService.Warn("保存设置失败：" + ex.Message);
            }
        }
    }
}
