using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ImageViewer.Decoding;
using ImageViewer.Models;
using ImageViewer.Services;
using ImageViewer.Utilities;
using ImageViewer.ViewModels;
using Microsoft.Win32;

namespace ImageViewer.Views
{
    /// <summary>
    /// 主窗口：只负责呈现与交互（缩放、平移、全屏、快捷键），
    /// 浏览状态交给 MainViewModel，解码/缓存交给服务层。
    /// </summary>
    public partial class MainWindow : Window
    {
        // ------------------------------------------------------------------ 缩放与平移

        private void FitToWindow()
        {
            if (ImgView.Source == null)
            {
                return;
            }

            double viewportWidth = Viewport.ActualWidth;
            double viewportHeight = Viewport.ActualHeight;
            double contentWidth = ImgView.Width;
            double contentHeight = ImgView.Height;

            if (viewportWidth <= 1 || viewportHeight <= 1 || contentWidth <= 0 || contentHeight <= 0)
            {
                return;
            }

            SetZoomCentered(Math.Min(viewportWidth / contentWidth, viewportHeight / contentHeight));
            _fitToWindow = true;

            if (DebugLogLayout)
            {
                LogService.Info("适应窗口：窗口 " + ActualWidth.ToString("F0") + "x" + ActualHeight.ToString("F0")
                    + "，视口 " + viewportWidth.ToString("F0") + "x" + viewportHeight.ToString("F0")
                    + "，内容 " + contentWidth.ToString("F0") + "x" + contentHeight.ToString("F0")
                    + "，缩放 " + _zoomFactor.ToString("F3")
                    + "，偏移 " + _panX.ToString("F1") + "," + _panY.ToString("F1")
                    + "，DPI " + VisualTreeHelper.GetDpi(this).DpiScaleX.ToString("F2"));
            }
        }

        private void SetZoomCentered(double scale)
        {
            double viewportWidth = Viewport.ActualWidth;
            double viewportHeight = Viewport.ActualHeight;

            _zoomFactor = Clamp(scale, MinScale, MaxScale);
            _panX = (viewportWidth - ImgView.Width * _zoomFactor) / 2d;
            _panY = (viewportHeight - ImgView.Height * _zoomFactor) / 2d;
            _fitToWindow = false;
            ApplyTransform();
        }

        private void ZoomAt(double scale, Point anchor)
        {
            double newScale = Clamp(scale, MinScale, MaxScale);
            if (Math.Abs(newScale - _zoomFactor) < 0.0001)
            {
                return;
            }

            // 保持鼠标位置下的图像点不动
            _panX = anchor.X - (anchor.X - _panX) * (newScale / _zoomFactor);
            _panY = anchor.Y - (anchor.Y - _panY) * (newScale / _zoomFactor);
            _zoomFactor = newScale;
            _fitToWindow = false;
            ApplyTransform();
            BeginInteractiveScaling();
        }

        /// <summary>交互过程中用线性采样（跟手、省 CPU），停下后自动恢复高质量。</summary>
        private void BeginInteractiveScaling()
        {
            if (ImgView.Source == null)
            {
                return;
            }

            if (RenderOptions.GetBitmapScalingMode(ImgView) != BitmapScalingMode.Linear)
            {
                RenderOptions.SetBitmapScalingMode(ImgView, BitmapScalingMode.Linear);
                _scaleQualityTimer.Stop();
                _scaleQualityTimer.Start();
            }
            else
            {
                _scaleQualityTimer.Stop();
                _scaleQualityTimer.Start();
            }
        }

        private void OnScaleQualityTick(object sender, EventArgs e)
        {
            _scaleQualityTimer.Stop();
            RenderOptions.SetBitmapScalingMode(ImgView, BitmapScalingMode.HighQuality);
        }

        // ------------------------------------------------------------------ 解码器菜单

        /// <summary>右键菜单打开时重建解码器列表：谁在处理当前文件、优先级、扩展名、加载失败的插件。</summary>
        private void OnViewportMenuOpened(object sender, RoutedEventArgs e)
        {
            MenuDecoders.Items.Clear();

            string currentId = null;
            ImageEntry entry = _vm.CurrentEntry;
            if (entry != null)
            {
                DecoderInfo current = _registry.FindDecoderInfo(entry.Path);
                currentId = current == null ? null : current.Id;
            }

            IReadOnlyList<DecoderInfo> decoders = _registry.Decoders;
            for (int i = 0; i < decoders.Count; i++)
            {
                DecoderInfo info = decoders[i];
                bool isCurrent = currentId != null && string.Equals(info.Id, currentId, StringComparison.Ordinal);

                MenuItem item = new MenuItem();
                item.Header = (isCurrent ? "● " : "　") + info.DisplayName + "（" + info.Id + "，优先级 " + info.Priority.ToString() + "）";
                item.ToolTip = string.Join(", ", info.Extensions)
                    + (string.IsNullOrEmpty(info.Description) ? string.Empty : Environment.NewLine + info.Description);
                item.IsEnabled = false;
                MenuDecoders.Items.Add(item);
            }

            for (int i = 0; i < _pluginResults.Count; i++)
            {
                PluginLoadResult result = _pluginResults[i];
                if (string.IsNullOrEmpty(result.Error))
                {
                    continue;
                }

                MenuItem failed = new MenuItem();
                failed.Header = "✕ " + Path.GetFileName(result.FilePath) + "：" + result.Error;
                failed.IsEnabled = false;
                MenuDecoders.Items.Add(failed);
            }

            MenuItem summary = new MenuItem();
            summary.Header = "共 " + decoders.Count.ToString() + " 个解码器，支持 "
                + _catalog.SupportedExtensions.Count.ToString() + " 种扩展名";
            summary.IsEnabled = false;
            MenuDecoders.Items.Add(new Separator());
            MenuDecoders.Items.Add(summary);
        }

        /// <summary>按 D 快速查看当前文件由谁解码、一共有哪些解码器（与右键菜单内容一致）。</summary>
        private void ShowDecoderSummary()
        {
            ImageEntry entry = _vm.CurrentEntry;
            DecoderInfo current = entry == null ? null : _registry.FindDecoderInfo(entry.Path);

            IReadOnlyList<DecoderInfo> decoders = _registry.Decoders;
            int pluginCount = 0;
            for (int i = 0; i < decoders.Count; i++)
            {
                if (!string.Equals(decoders[i].Id, "builtin.wic", StringComparison.Ordinal))
                {
                    pluginCount++;
                }
            }

            string text = "当前解码器：" + (current == null
                ? "无（未识别的格式）"
                : current.DisplayName + "（" + current.Id + "，优先级 " + current.Priority.ToString() + "）")
                + "　|　共 " + decoders.Count.ToString() + " 个解码器（插件 " + pluginCount.ToString() + " 个），支持 "
                + _catalog.SupportedExtensions.Count.ToString() + " 种扩展名";

            if (_pluginWarnings.Count > 0)
            {
                text += "；" + _pluginWarnings.Count.ToString() + " 个插件加载失败";
            }

            ShowToast(text);
        }

        private void OnOpenPluginDirClick(object sender, RoutedEventArgs e)
        {
            try
            {
                string directory = Path.Combine(AppContext.BaseDirectory, "plugins");
                Directory.CreateDirectory(directory);
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = "\"" + directory + "\"",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                LogService.Warn("打开插件目录失败：" + ex.Message);
                ShowToast("打开插件目录失败：" + ex.Message);
            }
        }

        private void ApplyTransform()
        {
            double viewportWidth = Viewport.ActualWidth;
            double viewportHeight = Viewport.ActualHeight;
            double contentWidth = ImgView.Width * _zoomFactor;
            double contentHeight = ImgView.Height * _zoomFactor;

            if (contentWidth > 0 && contentHeight > 0 && viewportWidth > 1 && viewportHeight > 1)
            {
                _panX = ClampPan(_panX, viewportWidth, contentWidth);
                _panY = ClampPan(_panY, viewportHeight, contentHeight);
            }

            _scaleTransform.ScaleX = _zoomFactor;
            _scaleTransform.ScaleY = _zoomFactor;
            _panTransform.X = _panX;
            _panTransform.Y = _panY;

            TxtZoom.Text = FormatHelper.FormatPercent(_zoomFactor);
        }

        /// <summary>
        /// 图片小于视口时强制居中（不同窗口尺寸切换不会留下偏心），
        /// 大于视口时不允许露出空白边。
        /// </summary>
        private static double ClampPan(double pan, double viewport, double content)
        {
            if (content <= viewport)
            {
                return (viewport - content) / 2d;
            }

            return Math.Min(0d, Math.Max(viewport - content, pan));
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min)
            {
                return min;
            }

            if (value > max)
            {
                return max;
            }

            return value;
        }

        private Point CenterPoint()
        {
            return new Point(Viewport.ActualWidth / 2d, Viewport.ActualHeight / 2d);
        }

        private void OnViewportSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_fitToWindow)
            {
                FitToWindow();
            }
            else
            {
                ApplyTransform();
            }

            // 预览解码宽度跟视口走：大图在窄窗口里不必按 4096 宽解码
            if (_vm != null)
            {
                _vm.PreviewDecodeWidth = (int)Math.Round(Viewport.ActualWidth * 1.5);
            }
        }

        private void OnViewportMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_vm.CurrentImage == null)
            {
                return;
            }

            double factor = e.Delta > 0 ? 1.15 : 1d / 1.15;
            ZoomAt(_zoomFactor * factor, e.GetPosition(Viewport));
            e.Handled = true;
        }

        private async void OnViewportMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_vm.CurrentImage == null)
            {
                return;
            }

            if (e.ClickCount == 2)
            {
                // 双击在「适应窗口 / 实际大小」之间切换
                StopPanning();
                if (_fitToWindow)
                {
                    await ShowActualSizeAsync();
                }
                else
                {
                    FitToWindow();
                }

                e.Handled = true;
                return;
            }

            _panning = true;
            _panStartPoint = e.GetPosition(Viewport);
            _panStartX = _panX;
            _panStartY = _panY;
            Viewport.CaptureMouse();
            Viewport.Cursor = Cursors.SizeAll;
        }

        private void StopPanning()
        {
            if (!_panning)
            {
                return;
            }

            _panning = false;
            Viewport.ReleaseMouseCapture();
            Viewport.Cursor = Cursors.Arrow;
        }

        private void OnViewportMouseMove(object sender, MouseEventArgs e)
        {
            if (!_panning)
            {
                return;
            }

            Point current = e.GetPosition(Viewport);
            _panX = _panStartX + (current.X - _panStartPoint.X);
            _panY = _panStartY + (current.Y - _panStartPoint.Y);
            _fitToWindow = false;
            ApplyTransform();
            BeginInteractiveScaling();
        }

        private void OnViewportMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            StopPanning();
        }

    }
}
