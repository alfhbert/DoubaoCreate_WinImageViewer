using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using ImageViewer.Utilities;
using ImageViewer.Views;

namespace ImageViewer
{
    /// <summary>
    /// 应用入口：加载主题资源、挂全局异常处理、把命令行参数交给主窗口。
    /// </summary>
    public partial class App : Application
    {
        public App()
        {
            // 加载 App.xaml 中的主题资源字典
            InitializeComponent();
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            LogService.Initialize();

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            var window = new MainWindow();
            window.Show();

            if (e.Args != null && e.Args.Length > 0)
            {
                window.OpenFromArguments(e.Args);
            }
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            LogService.Error("未处理的 UI 线程异常", e.Exception);
            // 解码/渲染异常不应终止进程：记录日志后继续
            e.Handled = true;
        }

        private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            Exception ex = e.ExceptionObject as Exception;
            LogService.Error("未处理的托管异常", ex);
        }

        private void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            LogService.Error("未被观察的任务异常", e.Exception);
            e.SetObserved();
        }
    }
}
