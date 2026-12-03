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
        // ------------------------------------------------------------------ 命令

        private async Task OpenPathSafeAsync(string path)
        {
            try
            {
                bool opened = await _vm.OpenPathAsync(path);
                if (opened)
                {
                    UpdateInfoPanel();
                    UpdateCommandStates();
                }
            }
            catch (Exception ex)
            {
                LogService.Error("打开文件失败：" + path, ex);
                TxtToast.Text = "打开文件失败：" + Path.GetFileName(path);
                ToastHost.Visibility = Visibility.Visible;
            }
        }

        private async void OnOpenClick(object sender, RoutedEventArgs e)
        {
            await ShowOpenDialogAsync();
        }

        private async Task ShowOpenDialogAsync()
        {
            OpenFileDialog dialog = new OpenFileDialog();
            dialog.Title = "打开图片";
            dialog.Filter = "图片文件|" + _catalog.BuildDialogPattern() + "|所有文件|*.*";
            dialog.CheckFileExists = true;
            dialog.Multiselect = false;

            ImageEntry entry = _vm.CurrentEntry;
            if (entry != null && Directory.Exists(entry.Folder))
            {
                dialog.InitialDirectory = entry.Folder;
            }
            else if (!string.IsNullOrEmpty(_state.LastFolder) && Directory.Exists(_state.LastFolder))
            {
                dialog.InitialDirectory = _state.LastFolder;
            }

            bool? result = dialog.ShowDialog(this);
            if (result == true && !string.IsNullOrEmpty(dialog.FileName))
            {
                await OpenPathSafeAsync(dialog.FileName);
            }
        }

        private async void OnPrevClick(object sender, RoutedEventArgs e)
        {
            await _vm.PreviousAsync();
        }

        private async void OnNextClick(object sender, RoutedEventArgs e)
        {
            await _vm.NextAsync();
        }

        private void OnFitClick(object sender, RoutedEventArgs e)
        {
            FitToWindow();
        }

        private async void OnActualSizeClick(object sender, RoutedEventArgs e)
        {
            await ShowActualSizeAsync();
        }

        private async Task ShowActualSizeAsync()
        {
            if (_vm.CurrentImage == null)
            {
                return;
            }

            if (_vm.IsDownsampled)
            {
                await _vm.EnsureFullResolutionAsync();
            }

            SetZoomCentered(1.0);
        }

        private void OnZoomInClick(object sender, RoutedEventArgs e)
        {
            if (_vm.CurrentImage == null)
            {
                return;
            }

            ZoomAt(_zoomFactor * 1.25, CenterPoint());
        }

        private void OnZoomOutClick(object sender, RoutedEventArgs e)
        {
            if (_vm.CurrentImage == null)
            {
                return;
            }

            ZoomAt(_zoomFactor / 1.25, CenterPoint());
        }

        private void OnRotateLeftClick(object sender, RoutedEventArgs e)
        {
            Rotate(-1);
        }

        private void OnRotateRightClick(object sender, RoutedEventArgs e)
        {
            Rotate(1);
        }

        private void Rotate(int direction)
        {
            if (_vm.CurrentImage == null)
            {
                return;
            }

            _rotation = ((_rotation + direction) % 4 + 4) % 4;
            ApplyViewTransformChange();
        }

        private void OnFlipClick(object sender, RoutedEventArgs e)
        {
            if (_vm.CurrentImage == null)
            {
                return;
            }

            _flipped = !_flipped;
            ApplyViewTransformChange();
        }

        private void ApplyViewTransformChange()
        {
            UpdateDisplayBitmap();
            FitToWindow();
        }

        private void OnSlideshowClick(object sender, RoutedEventArgs e)
        {
            ToggleSlideshow();
        }

        private void ToggleSlideshow()
        {
            if (_vm.Entries.Count <= 1)
            {
                return;
            }

            _slideshowRunning = !_slideshowRunning;

            if (_slideshowRunning)
            {
                _slideshowTimer.Interval = TimeSpan.FromSeconds(_intervalSeconds);
                _slideshowTimer.Start();
                BtnSlideshow.Content = "停止播放";
            }
            else
            {
                _slideshowTimer.Stop();
                BtnSlideshow.Content = "幻灯片";
            }
        }

        private async void OnSlideshowTick(object sender, EventArgs e)
        {
            try
            {
                await _vm.NextAsync();
            }
            catch (Exception ex)
            {
                LogService.Error("幻灯片切换失败", ex);
            }
        }

        private void OnIntervalClick(object sender, RoutedEventArgs e)
        {
            _intervalSeconds = NextInterval(_intervalSeconds);
            BtnInterval.Content = "间隔 " + _intervalSeconds.ToString() + "s";
            _state.SlideshowIntervalSeconds = _intervalSeconds;

            if (_slideshowRunning)
            {
                _slideshowTimer.Interval = TimeSpan.FromSeconds(_intervalSeconds);
                _slideshowTimer.Stop();
                _slideshowTimer.Start();
            }
        }

        private static int NextInterval(int current)
        {
            switch (current)
            {
                case 2:
                    return 3;
                case 3:
                    return 5;
                case 5:
                    return 8;
                case 8:
                    return 10;
                default:
                    return 2;
            }
        }

        private static int NormalizeInterval(int value)
        {
            if (value == 2 || value == 3 || value == 5 || value == 8 || value == 10)
            {
                return value;
            }

            return 5;
        }

        private void OnFullscreenClick(object sender, RoutedEventArgs e)
        {
            ToggleFullscreen();
        }

        private void ToggleFullscreen()
        {
            if (!_fullscreen)
            {
                _stateBeforeFullscreen = WindowState;
                _styleBeforeFullscreen = WindowStyle;
                _resizeBeforeFullscreen = ResizeMode;

                _fullscreen = true;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Normal;
                WindowState = WindowState.Maximized;

                Toolbar.Visibility = Visibility.Collapsed;
                ThumbStrip.Visibility = Visibility.Collapsed;
                StatusBar.Visibility = Visibility.Collapsed;
                InfoPanel.Visibility = Visibility.Collapsed;
                BtnFullscreen.Content = "退出全屏";
                FitToWindow();
            }
            else
            {
                _fullscreen = false;
                WindowState = WindowState.Normal;
                WindowStyle = _styleBeforeFullscreen;
                ResizeMode = _resizeBeforeFullscreen;

                Toolbar.Visibility = Visibility.Visible;
                StatusBar.Visibility = Visibility.Visible;
                ThumbStrip.Visibility = _state.ShowThumbnails ? Visibility.Visible : Visibility.Collapsed;
                InfoPanel.Visibility = _state.ShowInfoPanel ? Visibility.Visible : Visibility.Collapsed;
                BtnFullscreen.Content = "全屏";

                if (_stateBeforeFullscreen == WindowState.Maximized)
                {
                    WindowState = WindowState.Maximized;
                }

                ThemeHelper.ApplyDarkTitleBar(this);
                FitToWindow();
            }
        }

        private void OnInfoClick(object sender, RoutedEventArgs e)
        {
            bool show = InfoPanel.Visibility != Visibility.Visible;
            InfoPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            _state.ShowInfoPanel = show;

            if (show)
            {
                UpdateInfoPanel();
            }

            if (_fitToWindow)
            {
                FitToWindow();
            }
        }

        private void OnThumbsClick(object sender, RoutedEventArgs e)
        {
            bool show = ThumbStrip.Visibility != Visibility.Visible;
            ThumbStrip.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            _state.ShowThumbnails = show;

            if (show)
            {
                SyncThumbSelection();
            }

            if (_fitToWindow)
            {
                FitToWindow();
            }
        }

        private void OnThumbSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressThumbSelection)
            {
                return;
            }

            int index = ThumbList.SelectedIndex;
            if (index < 0 || index == _vm.Index)
            {
                return;
            }

            GoToIndexSafeAsync(index);
        }

        private async void GoToIndexSafeAsync(int index)
        {
            try
            {
                await _vm.GoToAsync(index);
            }
            catch (Exception ex)
            {
                LogService.Error("切换图片失败", ex);
            }
        }

        private void SyncThumbSelection()
        {
            _suppressThumbSelection = true;
            try
            {
                if (_vm.Index >= 0 && _vm.Index < _vm.Thumbs.Count)
                {
                    ThumbList.SelectedIndex = _vm.Index;
                    object item = ThumbList.SelectedItem;
                    if (item != null)
                    {
                        ThumbList.ScrollIntoView(item);
                    }
                }
                else
                {
                    ThumbList.SelectedIndex = -1;
                }
            }
            finally
            {
                _suppressThumbSelection = false;
            }
        }
