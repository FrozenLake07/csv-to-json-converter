using System;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace CsvJsonGui
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            HostOptions options = HostOptions.Parse(args);

            if (options.ShowHelp)
            {
                HostOptions.PrintUsage();
                return 0;
            }

            Environment.CurrentDirectory = AppContext.BaseDirectory;

            // 默认开桌面窗口；--browser 用系统浏览器；--no-browser 只起服务。
            bool windowMode = !options.Headless && !options.UseSystemBrowser;

            if (windowMode && !WebView2Runtime.IsAvailable())
            {
                NativeMessageBox.Show(
                    "没有检测到 WebView2 运行时，界面将改用系统浏览器打开。\n\n" +
                    "想恢复桌面窗口，安装 Microsoft Edge WebView2 Runtime 即可（Windows 11 一般自带）。",
                    false);
                windowMode = false;
                options.UseSystemBrowser = true;
            }

            AppSession session = new AppSession();
            session.Start(options.InitialCsv);

            LocalServer server = new LocalServer(session, options.Port, options.UseSystemBrowser);

            if (windowMode)
            {
                // 窗口模式：退出以窗口关闭为准，页面断开（比如刷新）不该把程序带走。
                server.ExitWhenClientsDisconnect = false;
            }

            try
            {
                server.Start();
            }
            catch (Exception ex)
            {
                string message = "无法启动本地服务：" + ex.Message;
                Console.Error.WriteLine(message);
                NativeMessageBox.Show(message, true);
                session.Dispose();
                return 1;
            }

            Console.CancelKeyPress += delegate (object sender, ConsoleCancelEventArgs e)
            {
                e.Cancel = true;
                server.Shutdown();
            };

            string url = server.Url + "?t=" + server.Token;

            Console.WriteLine("CSV → JSON 转换器 " + AppInfo.Version);
            Console.WriteLine("界面地址：" + url);
            Console.WriteLine(windowMode ? "关掉窗口后程序会退出。" : "关掉浏览器标签页后程序会退出。");

            if (windowMode)
            {
                Application app = new Application();
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;

                MainWindow window = new MainWindow(server, url + "&shell=window");
                app.Run(window);

                server.Shutdown();
                session.Dispose();
                return 0;
            }

            if (options.UseSystemBrowser && !BrowserLauncher.Open(url))
            {
                NativeMessageBox.Show(
                    "没能自动打开浏览器。\n\n请手动在浏览器里打开这个地址：\n" + url,
                    false);
            }

            server.WaitForShutdown();
            session.Dispose();
            return 0;
        }
    }

    internal static class WebView2Runtime
    {
        public static bool IsAvailable()
        {
            try
            {
                return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString());
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
