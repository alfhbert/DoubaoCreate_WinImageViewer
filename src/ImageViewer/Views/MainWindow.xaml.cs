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
        private const double MinScale = 0.02;
        private const double MaxScale = 32.0;

        /// <summary>设置 IMAGEVIEWER_DEBUG_LAYOUT=1 时把布局与缩放参数写进日志，便于排查显示问题。</summary>
        private static readonly bool DebugLogLayout = Environment.GetEnvironmentVariable("IMAGEVIEWER_DEBUG_LAYOUT") == "1";

        private readonly MainViewModel _vm;
        private readonly SettingsService _settings;
        private readonly ViewerState _state;
        private readonly ScaleTransform _scaleTransform;
        private readonly TranslateTransform _panTransform;
        private readonly FormatCatalog _catalog;
        private readonly List<string> _pluginWarnings = new List<string>();
        private readonly DecoderRegistry _registry;
        private readonly IReadOnlyList<PluginLoadResult> _pluginResults;
        private readonly DispatcherTimer _slideshowTimer;
        private readonly DispatcherTimer _toastTimer;
        private readonly DispatcherTimer _scaleQualityTimer;

        private double _zoomFactor = 1.0;
        private double _panX;
        private double _panY;
        private bool _fitToWindow = true;
        private bool _panning;
        private Point _panStartPoint;
        private double _panStartX;
        private double _panStartY;
        private int _rotation;
        private bool _flipped;
        private bool _slideshowRunning;
        private int _intervalSeconds = 5;
        private bool _suppressThumbSelection;

        private bool _fullscreen;
        private WindowState _stateBeforeFullscreen;
        private WindowStyle _styleBeforeFullscreen;
        private ResizeMode _resizeBeforeFullscreen;

        public MainWindow()
        {
            InitializeComponent();

            // 解码能力装配：内置 WIC 解码器 + 插件目录中的第三方解码器
            DecoderRegistry registry = new DecoderRegistry();
            registry.Register(new WicImageDecoder());

            string userPluginDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ImageViewer",
                "plugins");

            IReadOnlyList<PluginLoadResult> pluginResults = PluginLoader.LoadPlugins(
                registry,
                new[] { Path.Combine(AppContext.BaseDirectory, "plugins"), userPluginDirectory });

            for (int i = 0; i < pluginResults.Count; i++)
            {
                PluginLoadResult pluginResult = pluginResults[i];
                if (!string.IsNullOrEmpty(pluginResult.Error))
                {
                    _pluginWarnings.Add(Path.GetFileName(pluginResult.FilePath) + "：" + pluginResult.Error);
                }
            }

            LogService.Info("共注册 " + registry.Decoders.Count.ToString() + " 个解码器，其中插件程序集 " + pluginResults.Count.ToString() + " 个");

            _catalog = new FormatCatalog(registry);
            IImageCache cache = new LruImageCache(registry, 8, 512L * 1024L * 1024L);
            IDirectoryScanner scanner = new DirectoryScanner(_catalog);
            NavigationService navigation = new NavigationService();

            _vm = new MainViewModel(registry, cache, scanner, navigation, _catalog);
            DataContext = _vm;
            _registry = registry;
            _pluginResults = pluginResults;

            _settings = new SettingsService();
            _state = _settings.Load();

            _scaleTransform = new ScaleTransform(1, 1);
            _panTransform = new TranslateTransform(0, 0);
            TransformGroup transformGroup = new TransformGroup();
            transformGroup.Children.Add(_scaleTransform);
            transformGroup.Children.Add(_panTransform);
            ImgView.RenderTransform = transformGroup;

            ThumbList.ItemsSource = _vm.Thumbs;

            _slideshowTimer = new DispatcherTimer();
            _slideshowTimer.Tick += OnSlideshowTick;

            _toastTimer = new DispatcherTimer();
            _toastTimer.Tick += OnToastTick;

            // 缩放/拖动时先用线性采样保证跟手，停下 220ms 再切回高质量重采样
            _scaleQualityTimer = new DispatcherTimer();
            _scaleQualityTimer.Interval = TimeSpan.FromMilliseconds(220);
            _scaleQualityTimer.Tick += OnScaleQualityTick;

            ViewportMenu.Opened += OnViewportMenuOpened;
            StateChanged += OnWindowStateChanged;

            _vm.ImageChanged += OnViewModelImageChanged;
            _vm.PropertyChanged += OnViewModelPropertyChanged;

            ApplyPersistedState();
            UpdateCommandStates();
        }

        /// <summary>命令行/文件关联启动：取第一个存在的文件。</summary>
        public async void OpenFromArguments(string[] args)
        {
            if (args == null)
            {
                return;
            }

            string target = null;
            foreach (string arg in args)
            {
                if (string.IsNullOrWhiteSpace(arg))
                {
                    continue;
                }

                try
                {
                    if (File.Exists(arg))
                    {
                        target = arg;
                        break;
                    }
                }
                catch
                {
                    // 忽略无法判定的参数
                }
            }

            if (target == null)
            {
                return;
            }

            await OpenPathSafeAsync(target);
        }

        // ------------------------------------------------------------------ 状态与呈现

        private void ApplyPersistedState()
        {
            // 记住的窗口尺寸可能来自别的 DPI 的屏幕，这里按当前显示器工作区收拢，避免窗口超出屏幕
            Rect workArea = SystemParameters.WorkArea;
            double maxWidth = Math.Max(MinWidth, workArea.Width - 32);
            double maxHeight = Math.Max(MinHeight, workArea.Height - 32);

            if (_state.WindowWidth >= 480)
            {
                Width = Math.Min(Math.Max(_state.WindowWidth, MinWidth), maxWidth);
            }

            if (_state.WindowHeight >= 360)
            {
                Height = Math.Min(Math.Max(_state.WindowHeight, MinHeight), maxHeight);
            }

            if (_state.WindowLeft >= 0 && _state.WindowTop >= 0 && IsPositionVisible(_state.WindowLeft, _state.WindowTop))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = ClampToWorkArea(_state.WindowLeft, workArea.Left, workArea.Width, Width);
                Top = ClampToWorkArea(_state.WindowTop, workArea.Top, workArea.Height, Height);
            }
            else
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            _intervalSeconds = NormalizeInterval(_state.SlideshowIntervalSeconds);
            BtnInterval.Content = "间隔 " + _intervalSeconds.ToString() + "s";

            ThumbStrip.Visibility = _state.ShowThumbnails ? Visibility.Visible : Visibility.Collapsed;
            InfoPanel.Visibility = _state.ShowInfoPanel ? Visibility.Visible : Visibility.Collapsed;

            Viewport.Background = CreateBrush(_state.BackgroundColor);
        }

        private static bool IsPositionVisible(double left, double top)
        {
            return left <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 120
                && left >= SystemParameters.VirtualScreenLeft - 40
                && top <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 120
                && top >= SystemParameters.VirtualScreenTop - 40;
        }

        /// <summary>把窗口起点限制在工作区内，并让窗口整体可见。</summary>
        private static double ClampToWorkArea(double value, double areaStart, double areaSize, double windowSize)
        {
            double min = areaStart + 8d;
            double max = areaStart + Math.Max(0d, areaSize - windowSize - 8d);
            return Math.Min(Math.Max(value, min), Math.Max(min, max));
        }

        private static Brush CreateBrush(string colorText)
        {
            try
            {
                Color color = (Color)ColorConverter.ConvertFromString(colorText);
                return new SolidColorBrush(color);
            }
            catch
            {
                return new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10));
            }
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            ThemeHelper.ApplyDarkTitleBar(this);

            if (_state.WindowMaximized)
            {
                WindowState = WindowState.Maximized;
            }

            ApplyTransform();

            if (_pluginWarnings.Count > 0)
            {
                ShowToast("插件未加载：" + string.Join("；", _pluginWarnings.ToArray()));
            }

            // 最大化/还原后控件尺寸可能晚一拍才生效，这里再校正一次，避免图片偏心
            EnsureWindowFitsScreen();
            RefitAfterLayout();
        }

        /// <summary>
        /// 把窗口收进当前显示器工作区。SystemParameters.WorkArea 在 150% 缩放的屏幕上
        /// 仍按系统 DPI 计算，直接比较会得出"没超出"的错误结论，所以这里用 Win32 工作区
        /// 的屏幕像素坐标 + WPF 的 DIP 换算，跨 DPI 也准确。
        /// </summary>
        private void EnsureWindowFitsScreen()
        {
            try
            {
                if (WindowState != WindowState.Normal)
                {
                    return;
                }

                IntPtr handle = new WindowInteropHelper(this).Handle;
                if (handle == IntPtr.Zero)
                {
                    return;
                }

                MonitorInfo info = new MonitorInfo();
                info.Size = Marshal.SizeOf(typeof(MonitorInfo));
                if (!GetMonitorInfo(MonitorFromWindow(handle, MonitorDefaultToNearest), ref info))
                {
                    return;
                }

                // 工作区是屏幕像素；窗口尺寸/坐标是本窗口 DIP。按当前窗口的 DPI 比换算，
                // 这样 150% 缩放的屏幕上 1180 DIP（=1770px）不会被误判成"没超出"。
                double dpiScale = GetWindowDpiScale(handle);
                if (dpiScale <= 0.1)
                {
                    dpiScale = 1d;
                }

                double workWidth = (info.Work.Right - info.Work.Left) / dpiScale;
                double workHeight = (info.Work.Bottom - info.Work.Top) / dpiScale;

                if (workWidth < 200 || workHeight < 200)
                {
                    return;
                }

                double targetWidth = Math.Min(Width, workWidth - 16);
                double targetHeight = Math.Min(Height, workHeight - 16);
                if (targetWidth != Width)
                {
                    Width = Math.Max(MinWidth, targetWidth);
                }

                if (targetHeight != Height)
                {
                    Height = Math.Max(MinHeight, targetHeight);
                }

                double maxLeft = workWidth - Width - 8d;
                double maxTop = workHeight - Height - 8d;
                Left = Math.Min(Math.Max(Left, 8d), Math.Max(8d, maxLeft));
                Top = Math.Min(Math.Max(Top, 8d), Math.Max(8d, maxTop));

                if (DebugLogLayout)
                {
                    LogService.Info("窗口收拢：工作区 " + workWidth.ToString("F0") + "x" + workHeight.ToString("F0")
                        + " DIP（DPI " + dpiScale.ToString("F2") + "）"
                        + "，窗口 " + Width.ToString("F0") + "x" + Height.ToString("F0")
                        + " @ " + Left.ToString("F0") + "," + Top.ToString("F0"));
                }
            }
            catch (Exception ex)
            {
                LogService.Warn("校正窗口位置失败：" + ex.Message);
            }
        }

        private void OnWindowStateChanged(object sender, EventArgs e)
        {
            RefitAfterLayout();
        }

        private void RefitAfterLayout()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_fitToWindow)
                {
                    FitToWindow();
                }
                else
                {
                    ApplyTransform();
                }

                if (DebugLogLayout)
                {
                    Rect bounds = ImgView.TransformToAncestor(Viewport).TransformBounds(new Rect(ImgView.RenderSize));
                    LogService.Info("布局复核：视口 " + Viewport.ActualWidth.ToString("F0") + "x" + Viewport.ActualHeight.ToString("F0")
                        + "，图片 " + ImgView.ActualWidth.ToString("F0") + "x" + ImgView.ActualHeight.ToString("F0")
                        + "，屏幕位置 " + bounds.X.ToString("F0") + "," + bounds.Y.ToString("F0")
                        + " " + bounds.Width.ToString("F0") + "x" + bounds.Height.ToString("F0")
                        + "，缩放 " + _zoomFactor.ToString("F3")
                        + "，偏移 " + _panX.ToString("F1") + "," + _panY.ToString("F1"));
                }
            }), DispatcherPriority.Loaded);
        }

        private void OnWindowClosing(object sender, CancelEventArgs e)
        {
            _slideshowTimer.Stop();
            _toastTimer.Stop();
            PersistState();
        }

        private void PersistState()
        {
            try
            {
                Rect bounds = WindowState == WindowState.Normal
                    ? new Rect(Left, Top, ActualWidth, ActualHeight)
                    : RestoreBounds;

                if (bounds.Width >= 480 && bounds.Height >= 360 && bounds.Left > -32000)
                {
                    _state.WindowLeft = bounds.Left;
                    _state.WindowTop = bounds.Top;
                    _state.WindowWidth = bounds.Width;
                    _state.WindowHeight = bounds.Height;
                }

                _state.WindowMaximized = WindowState == WindowState.Maximized;
                _state.ShowInfoPanel = InfoPanel.Visibility == Visibility.Visible;
                _state.ShowThumbnails = ThumbStrip.Visibility == Visibility.Visible;
                _state.SlideshowIntervalSeconds = _intervalSeconds;

                ImageEntry entry = _vm.CurrentEntry;
                if (entry != null)
                {
                    _state.LastFolder = entry.Folder;
                }

                _settings.Save(_state);
            }
            catch (Exception ex)
            {
                LogService.Warn("保存界面状态失败：" + ex.Message);
            }
        }

        private void OnViewModelImageChanged(object sender, EventArgs e)
        {
            _rotation = 0;
            _flipped = false;

            UpdateDisplayBitmap();

            if (_vm.CurrentImage == null)
            {
                UpdateEmptyState();
            }
            else
            {
                TxtEmpty.Visibility = Visibility.Collapsed;
                FitToWindow();
                RefitAfterLayout();
            }

            SyncThumbSelection();
            UpdateInfoPanel();
            UpdateCommandStates();
        }

        /// <summary>
        /// 视口为空时的占位文字：没有文件时给操作提示，解码失败时直接把原因留在画面上，
        /// 不再只靠几秒后自动消失的 Toast。
        /// </summary>
        private void UpdateEmptyState()
        {
            if (_vm.CurrentImage != null)
            {
                TxtEmpty.Visibility = Visibility.Collapsed;
                return;
            }

            TxtEmpty.Visibility = Visibility.Visible;
            bool isError = !string.IsNullOrEmpty(_vm.Message);
            TxtEmpty.Text = isError ? _vm.Message : "拖入图片，或点击工具栏「打开」";
            TxtEmpty.Foreground = isError ? CreateBrush("#FFFFC46B") : (Brush)FindResource("TextDimBrush");
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "Message")
            {
                UpdateToast();
                UpdateEmptyState();
            }
            else if (e.PropertyName == "IsDownsampled")
            {
                UpdateCommandStates();
            }
        }

        /// <summary>把当前位图叠加用户旋转/镜像后交给 Image 控件。</summary>
        private void UpdateDisplayBitmap()
        {
            BitmapSource source = _vm.CurrentImage;
            if (source == null)
            {
                ImgView.Source = null;
                ImgView.Width = 0;
                ImgView.Height = 0;
                return;
            }

            BitmapSource display = source;

            try
            {
                if (_flipped)
                {
                    display = new TransformedBitmap(display, new ScaleTransform(-1, 1));
                }

                if (_rotation != 0)
                {
                    display = new TransformedBitmap(display, new RotateTransform(_rotation * 90));
                }
            }
            catch (Exception ex)
            {
                LogService.Warn("视图变换失败，退回原始位图：" + ex.Message);
                display = source;
            }

            ImgView.Source = display;
            // 以像素宽度作为布局尺寸：缩放 100% 即 1 图像像素对 1 DIP
            ImgView.Width = display.PixelWidth;
            ImgView.Height = display.PixelHeight;
        }

        private void UpdateInfoPanel()
        {
            InfoStack.Children.Clear();

            List<KeyValuePair<string, string>> fields = _vm.BuildInfoFields();
            Brush dimBrush = (Brush)FindResource("TextDimBrush");
            Brush textBrush = (Brush)FindResource("TextBrush");

            for (int i = 0; i < fields.Count; i++)
            {
                TextBlock label = new TextBlock();
                label.Text = fields[i].Key;
                label.FontSize = 11;
                label.Foreground = dimBrush;
                label.Margin = new Thickness(0, i == 0 ? 0 : 10, 0, 2);

                TextBlock value = new TextBlock();
                value.Text = fields[i].Value;
                value.FontSize = 12;
                value.Foreground = textBrush;
                value.TextWrapping = TextWrapping.Wrap;

                InfoStack.Children.Add(label);
                InfoStack.Children.Add(value);
            }
        }

        private void UpdateCommandStates()
        {
            bool hasImage = _vm.CurrentImage != null;
            bool hasEntries = _vm.Entries.Count > 1;
            BtnPrev.IsEnabled = hasEntries;
            BtnNext.IsEnabled = hasEntries;
            BtnFit.IsEnabled = hasImage;
            BtnActual.IsEnabled = hasImage;
            BtnZoomIn.IsEnabled = hasImage;
            BtnZoomOut.IsEnabled = hasImage;
            BtnRotateLeft.IsEnabled = hasImage;
            BtnRotateRight.IsEnabled = hasImage;
            BtnFlip.IsEnabled = hasImage;
            BtnSlideshow.IsEnabled = hasEntries;
            BtnFullscreen.IsEnabled = hasImage;
        }

        private void UpdateToast()
        {
            if (string.IsNullOrEmpty(_vm.Message))
            {
                ToastHost.Visibility = Visibility.Collapsed;
                _toastTimer.Stop();
                return;
            }

            TxtToast.Text = _vm.Message;
            ToastHost.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Interval = TimeSpan.FromSeconds(6);
            _toastTimer.Start();
        }

        private void OnToastTick(object sender, EventArgs e)
        {
            _toastTimer.Stop();
            ToastHost.Visibility = Visibility.Collapsed;
        }

        private void ShowToast(string text)
        {
            TxtToast.Text = text;
            ToastHost.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Interval = TimeSpan.FromSeconds(6);
            _toastTimer.Start();
        }

    }
}
