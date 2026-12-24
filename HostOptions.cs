using System;
using System.Reflection;

namespace CsvJsonGui
{
    internal static class AppInfo
    {
        /// <summary>界面和命令行里显示的版本号，取自程序集版本（主版本.次版本）。</summary>
        public static string Version
        {
            get
            {
                Version version = typeof(AppInfo).Assembly.GetName().Version;
                if (version == null)
                    return "";

                return version.Major.ToString() + "." + version.Minor.ToString();
            }
        }
    }

    internal sealed class HostOptions
    {
        public string InitialCsv;
        public int Port = 8731;

        /// <summary>--browser：不开窗口，用系统默认浏览器打开界面。</summary>
        public bool UseSystemBrowser;

        /// <summary>--no-browser：只启动本机服务，不开窗口也不打开浏览器（给自动化用）。</summary>
        public bool Headless;

        public bool ShowHelp;

        public static HostOptions Parse(string[] args)
        {
            HostOptions options = new HostOptions();

            if (args == null)
                return options;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];

                if (string.Equals(arg, "--no-browser", StringComparison.Ordinal))
                {
                    options.Headless = true;
                }
                else if (string.Equals(arg, "--browser", StringComparison.Ordinal))
                {
                    options.UseSystemBrowser = true;
                }
                else if (string.Equals(arg, "-h", StringComparison.Ordinal) ||
                         string.Equals(arg, "--help", StringComparison.Ordinal))
                {
                    options.ShowHelp = true;
                }
                else if (string.Equals(arg, "--port", StringComparison.Ordinal) && i + 1 < args.Length)
                {
                    int port;
                    if (int.TryParse(args[++i], out port) && port > 0 && port < 65536)
                        options.Port = port;
                }
                else if (!arg.StartsWith("-", StringComparison.Ordinal) &&
                         string.IsNullOrEmpty(options.InitialCsv))
                {
                    options.InitialCsv = arg;
                }
            }

            return options;
        }

        public static void PrintUsage()
        {
            Console.WriteLine("CSV → JSON 转换器 " + AppInfo.Version);
            Console.WriteLine();
            Console.WriteLine("用法：CsvToJson.exe [CSV 文件] [--port 端口] [--browser | --no-browser]");
            Console.WriteLine();
            Console.WriteLine("  CSV 文件       启动后直接载入的 CSV 路径");
            Console.WriteLine("  --port 端口    本机服务端口，默认 8731，被占用时自动顺延");
            Console.WriteLine("  --browser      不开窗口，用系统默认浏览器打开界面（WebView2 不可用时的备用方式）");
            Console.WriteLine("  --no-browser   只启动本机服务，不开窗口也不打开浏览器");
        }
    }
}
