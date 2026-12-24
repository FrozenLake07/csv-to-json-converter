using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;

namespace CsvJsonGui
{
    /// <summary>
    /// 桌面窗口：自绘的黑色铭牌标题栏 + 一个铺满的 WebView2，界面本体仍然是 ui/ 里的那套网页。
    /// </summary>
    internal partial class MainWindow : Window
    {
        private static readonly Geometry MaximizeGeometry = Geometry.Parse("M0.5,0.5 H9.5 V9.5 H0.5 Z");
        private static readonly Geometry RestoreGeometry = Geometry.Parse("M0,3 H7 V10 H0 Z M3,0 H10 V7 H3 Z");

        private readonly LocalServer _server;
        private readonly string _url;
        private bool _started;

        public MainWindow(LocalServer server, string url)
        {
            _server = server;
            _url = url;

            InitializeComponent();

            VersionText.Text = AppInfo.Version.Length == 0 ? "" : "v" + AppInfo.Version;

            // 小屏幕上不要超出工作区。
            Rect area = SystemParameters.WorkArea;
            Width = Math.Min(1280, Math.Max(900, area.Width - 48));
            Height = Math.Min(860, Math.Max(640, area.Height - 48));
            MinWidth = Math.Min(MinWidth, area.Width);
            MinHeight = Math.Min(MinHeight, area.Height);

            // 页面渲染出来之前先露出机身的底色，避免白闪。
            Web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(0xE3, 0xE3, 0xDE);

            Loaded += OnLoaded;
            Closed += OnClosed;
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_started)
                return;

            _started = true;

            try
            {
                // 用户数据放在本机应用数据目录，不往程序所在目录（桌面）里丢东西。
                string dataFolder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CsvToJson",
                    "WebView2");

                // 允许用环境变量覆盖用户数据目录（自动化测试或隔离运行时用）。
                string overrideFolder = Environment.GetEnvironmentVariable("CSVTOJSON_WEBVIEW2_DATA");
                if (!string.IsNullOrWhiteSpace(overrideFolder))
                    dataFolder = overrideFolder;

                CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, dataFolder);
                await Web.EnsureCoreWebView2Async(environment);

                Web.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
                Web.CoreWebView2.Navigate(_url);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("WebView2 初始化失败：" + ex);
                NativeMessageBox.Show(
                    "界面组件初始化失败：\n" + ex.Message + "\n\n可以用参数 --browser 从系统浏览器打开。",
                    true);
                Close();
                return;
            }

            // 界面里点了“退出”时，服务会停掉；这里跟着把窗口关掉。
            _ = Task.Run(delegate
            {
                _server.WaitForShutdown();

                try
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (IsLoaded)
                            Close();
                    }));
                }
                catch (Exception)
                {
                    // 应用已经在退出。
                }
            });
        }

        private void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (e.IsSuccess)
                return;

            NativeMessageBox.Show("界面加载失败：" + e.WebErrorStatus, true);
        }

        private void OnClosed(object sender, EventArgs e)
        {
            _server.Shutdown();
        }

        private void Minimize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void Maximize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Window_StateChanged(object sender, EventArgs e)
        {
            if (MaxIcon == null)
                return;

            if (WindowState == WindowState.Maximized)
                MaxIcon.Data = RestoreGeometry;
            else if (WindowState == WindowState.Normal)
                MaxIcon.Data = MaximizeGeometry;
        }
    }
}
