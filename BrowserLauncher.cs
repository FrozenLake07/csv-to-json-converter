using System;
using System.Diagnostics;

namespace CsvJsonGui
{
    internal static class BrowserLauncher
    {
        /// <summary>用系统默认浏览器打开界面地址；打不开时返回 false。</summary>
        public static bool Open(string url)
        {
            try
            {
                ProcessStartInfo info = new ProcessStartInfo();
                info.UseShellExecute = true;

                if (OperatingSystem.IsWindows())
                {
                    info.FileName = url;
                }
                else if (OperatingSystem.IsMacOS())
                {
                    info.FileName = "open";
                    info.Arguments = Quote(url);
                    info.UseShellExecute = false;
                }
                else
                {
                    info.FileName = "xdg-open";
                    info.Arguments = Quote(url);
                    info.UseShellExecute = false;
                }

                Process.Start(info);
                return true;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("无法打开浏览器：" + ex.Message);
                return false;
            }
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }
    }
}
