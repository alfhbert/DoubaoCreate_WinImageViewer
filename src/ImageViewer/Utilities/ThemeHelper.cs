using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ImageViewer.Utilities
{
    /// <summary>
    /// 让系统标题栏跟随深色主题（DWM 未启用时静默失败，不影响功能）。
    /// </summary>
    public static class ThemeHelper
    {
        private const int DwmwaUseImmersiveDarkMode = 20;
        private const int DwmwaUseImmersiveDarkModeLegacy = 19;

        [DllImport("dwmapi.dll", SetLastError = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        public static void ApplyDarkTitleBar(Window window)
        {
            if (window == null)
            {
                return;
            }

            ApplyDarkTitleBar(new WindowInteropHelper(window).Handle);
        }

        public static void ApplyDarkTitleBar(IntPtr handle)
        {
            if (handle == IntPtr.Zero)
            {
                return;
            }

            try
            {
                int enabled = 1;
                int result = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int));
                if (result != 0)
                {
                    DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkModeLegacy, ref enabled, sizeof(int));
                }
            }
            catch
            {
                // 系统不支持深色标题栏时忽略
            }
        }
    }
}
