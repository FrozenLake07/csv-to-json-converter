using System;
using System.Runtime.InteropServices;

namespace CsvJsonGui
{
    /// <summary>
    /// 启动阶段出问题时用系统消息框提示。程序是 WinExe，没有控制台，
    /// 只往标准错误里写东西用户是看不到的。
    /// </summary>
    internal static class NativeMessageBox
    {
        private const uint MB_OK = 0x00000000;
        private const uint MB_ICONERROR = 0x00000010;
        private const uint MB_ICONWARNING = 0x00000030;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr window, string text, string caption, uint type);

        public static void Show(string text, bool isError)
        {
            if (!OperatingSystem.IsWindows())
            {
                Console.Error.WriteLine(text);
                return;
            }

            try
            {
                MessageBoxW(IntPtr.Zero, text, "CSV → JSON 转换器", isError ? MB_ICONERROR : MB_ICONWARNING);
            }
            catch (Exception)
            {
                Console.Error.WriteLine(text);
            }
        }
    }
}
