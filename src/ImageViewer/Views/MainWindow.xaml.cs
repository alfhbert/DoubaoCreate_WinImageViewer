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
