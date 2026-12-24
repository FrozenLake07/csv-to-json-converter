using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace CsvJsonGui
{
    internal static class EncodingNames
    {
        public static string ToName(EncodingMode mode)
        {
            if (mode == EncodingMode.Utf8)
                return "utf8";

            if (mode == EncodingMode.Gb18030)
                return "gb18030";

            return "auto";
        }

        public static EncodingMode Parse(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return EncodingMode.Auto;

            switch (name.Trim().ToLowerInvariant())
            {
                case "utf8":
                case "utf-8":
                    return EncodingMode.Utf8;
                case "gb18030":
                case "gbk":
                    return EncodingMode.Gb18030;
                default:
                    return EncodingMode.Auto;
            }
        }
    }

    /// <summary>
    /// 界面背后的全部状态：当前格式配置、选中的 CSV、编码与数组分隔符、上次导出的位置。
    /// 浏览器里的界面只负责展示和编辑草稿，读写文件与转换都走这里。
    /// </summary>
    internal sealed class AppSession : IDisposable
    {
        public const int MaxPreviewCharacters = 160000;

        private const int MaxRecentDirectories = 6;

        private readonly object _lock = new object();
        private readonly FileSystemService _files = new FileSystemService();
        private readonly List<string> _recentDirectories = new List<string>();
        private readonly List<string> _tempDirectories = new List<string>();
        private readonly string _configPath;

        private FormatDefinition _format = new FormatDefinition();
        private string _formatError;
        private string _notice;
        private string _csvPath;
        private bool _csvTemporary;
        private string _csvName;
        private EncodingMode _encoding = EncodingMode.Auto;
        private string _separator = "|";
        private string _lastOutputPath;
        private bool _disposed;

        public AppSession() : this(FormatDefinitionStore.DefaultConfigPath)
        {
        }

        public AppSession(string configPath)
        {
            _configPath = configPath;
        }

        public void Start(string initialCsv)
        {
            lock (_lock)
            {
                LoadFormatFromDisk();

                if (string.IsNullOrWhiteSpace(initialCsv))
                    return;

                try
                {
                    OpenCsvCore(initialCsv);
                }
                catch (Exception ex)
                {
                    _notice = "无法打开命令行指定的 CSV：" + ex.Message;
                }
            }
        }

        public object Snapshot()
        {
            lock (_lock)
            {
                return new
                {
                    ok = true,
                    version = AppInfo.Version,
                    configPath = _configPath,
                    format = _format,
                    formatError = _formatError,
                    notice = _notice,
                    csv = _csvPath == null
                        ? null
                        : new { path = _csvPath, name = _csvName, temporary = _csvTemporary },
                    encoding = EncodingNames.ToName(_encoding),
                    separator = _separator,
                    outputPath = _lastOutputPath,
                    exportPath = SuggestExportPath(),
                    formatPath = SuggestFormatPath(),
                    previewLimit = MaxPreviewCharacters,
                    places = _files.Places(_csvPath, _recentDirectories)
                };
            }
        }

        public void DismissNotice()
        {
            lock (_lock)
            {
                _notice = null;
            }
        }

        public string LastOutputPath
        {
            get
            {
                lock (_lock)
                {
                    return _lastOutputPath;
                }
            }
        }

        public void OpenCsv(string path)
        {
            lock (_lock)
            {
                OpenCsvCore(path);
            }
        }

        public void UseUploadedCsv(string fileName, Stream content, long maxBytes)
        {
            string safeName = SanitizeFileName(fileName);
            string directory = Path.Combine(
                Path.GetTempPath(),
                "csv-to-json",
                Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(directory);
            string full = Path.Combine(directory, safeName);
            long written = 0;

            try
            {
                using (FileStream output = new FileStream(full, FileMode.CreateNew, FileAccess.Write))
                {
                    byte[] chunk = new byte[64 * 1024];
                    int read;

                    while ((read = content.Read(chunk, 0, chunk.Length)) > 0)
                    {
                        written += read;

                        if (written > maxBytes)
                            throw new InvalidOperationException("文件太大，无法载入。");

                        output.Write(chunk, 0, read);
                    }
                }

                if (written == 0)
                    throw new InvalidOperationException("拖进来的文件是空的。");
            }
            catch
            {
                try
                {
                    Directory.Delete(directory, true);
                }
                catch
                {
                    // 临时目录删不掉不影响后续运行。
                }

                throw;
            }

            lock (_lock)
            {
                _tempDirectories.Add(directory);
                _csvPath = full;
                _csvTemporary = true;
                _csvName = safeName;
                _lastOutputPath = null;
            }
        }

        public void CloseCsv()
        {
            lock (_lock)
            {
                _csvPath = null;
                _csvName = null;
                _csvTemporary = false;
                _lastOutputPath = null;
            }
        }

        public List<string> ReadHeaders(string encodingName)
        {
            lock (_lock)
            {
                if (_csvPath == null)
                    return new List<string>();

                return CsvConverter.ReadHeaderNames(_csvPath, EncodingNames.Parse(encodingName));
            }
        }

        public ConversionResult Convert(FormatDefinition draft, string encodingName, string separator)
        {
            lock (_lock)
            {
                if (_csvPath == null)
                    throw new ConversionException("还没有选择 CSV 文件。");

                _encoding = EncodingNames.Parse(encodingName);
                _separator = separator ?? "";

                return CsvConverter.ConvertFile(_csvPath, _encoding, _separator, draft ?? _format);
            }
        }

        /// <summary>
        /// 把草稿写成程序同目录的 format.json。写不进去（例如目录只读）时仍然应用到当前会话，并返回警告。
        /// </summary>
        public string SaveFormat(FormatDefinition draft)
        {
            if (draft == null)
                throw new InvalidOperationException("格式配置为空。");

            FormatDefinition copy = draft.Clone();
            copy.Normalize();

            string error = copy.Validate();
            if (error != null)
                throw new InvalidOperationException("格式配置无效：" + error);

            string warning = null;

            try
            {
                FormatDefinitionStore.Save(_configPath, copy);
            }
            catch (Exception ex)
            {
                warning = "已应用到当前会话，但保存 format.json 失败：" + ex.Message;
            }

            lock (_lock)
            {
                _format = copy;
                _formatError = null;
            }

            return warning;
        }

        public FormatDefinition ImportFormat(string path)
        {
            string full = _files.Normalize(path);

            if (!File.Exists(full))
                throw new InvalidOperationException("找不到格式文件：" + full);

            return FormatDefinitionStore.Load(full);
        }

        public void ExportFormat(string path, FormatDefinition draft)
        {
            if (draft == null)
                throw new InvalidOperationException("格式配置为空。");

            string full = _files.Normalize(path);
            string directory = Path.GetDirectoryName(full);

            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                throw new InvalidOperationException("找不到文件夹：" + directory);

            FormatDefinitionStore.Save(full, draft);
        }

        public ConversionResult ExportJson(
            string path,
            FormatDefinition draft,
            string encodingName,
            string separator)
        {
            lock (_lock)
            {
                if (_csvPath == null)
                    throw new ConversionException("还没有选择 CSV 文件。");

                string full = _files.Normalize(path);

                if (string.Equals(full, _csvPath, FileSystemService.PathComparison))
                    throw new InvalidOperationException("输出文件不能覆盖原始 CSV，请换一个文件名。");

                string directory = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                    throw new InvalidOperationException("找不到文件夹：" + directory);

                _encoding = EncodingNames.Parse(encodingName);
                _separator = separator ?? "";

                ConversionResult result = CsvConverter.ConvertFile(
                    _csvPath,
                    _encoding,
                    _separator,
                    draft ?? _format);

                File.WriteAllText(full, result.Json, new UTF8Encoding(false));

                _lastOutputPath = full;
                RememberDirectory(directory);

                return result;
            }
        }

        public void OpenOutputLocation()
        {
            string target;

            lock (_lock)
            {
                target = _lastOutputPath;
            }

            if (string.IsNullOrEmpty(target))
                throw new InvalidOperationException("还没有导出过文件。");

            if (!File.Exists(target))
            {
                lock (_lock)
                {
                    _lastOutputPath = null;
                }

                throw new InvalidOperationException("输出文件已经不存在：" + target);
            }

            try
            {
                ProcessStartInfo info = new ProcessStartInfo();
                info.UseShellExecute = true;

                if (OperatingSystem.IsWindows())
                {
                    info.FileName = "explorer.exe";
                    info.Arguments = "/select,\"" + target + "\"";
                }
                else if (OperatingSystem.IsMacOS())
                {
                    info.FileName = "open";
                    info.Arguments = "-R \"" + target + "\"";
                    info.UseShellExecute = false;
                }
                else
                {
                    info.FileName = "xdg-open";
                    info.Arguments = "\"" + Path.GetDirectoryName(target) + "\"";
                    info.UseShellExecute = false;
                }

                Process.Start(info);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("无法打开输出位置：" + ex.Message);
            }
        }

        public DirectoryListing List(string path, bool showAll, string extensions)
        {
            return _files.List(path, showAll, extensions);
        }

        public void Dispose()
        {
            List<string> temporary;

            lock (_lock)
            {
                if (_disposed)
                    return;

                _disposed = true;
                temporary = new List<string>(_tempDirectories);
                _tempDirectories.Clear();
            }

            foreach (string directory in temporary)
            {
                try
                {
                    Directory.Delete(directory, true);
                }
                catch
                {
                    // 临时目录删不掉不影响退出。
                }
            }
        }

        private string SuggestExportPath()
        {
            if (_csvPath == null)
                return null;

            string directory = Path.GetDirectoryName(_csvPath) ?? "";
            return Path.Combine(directory, Path.GetFileNameWithoutExtension(_csvPath) + ".json");
        }

        private string SuggestFormatPath()
        {
            string directory = _csvPath == null ? null : Path.GetDirectoryName(_csvPath);

            if (string.IsNullOrEmpty(directory))
                directory = Path.GetDirectoryName(_configPath);

            if (string.IsNullOrEmpty(directory))
                directory = AppContext.BaseDirectory;

            return Path.Combine(directory, "format.json");
        }

        private void LoadFormatFromDisk()
        {
            try
            {
                _format = FormatDefinitionStore.Load(_configPath) ?? new FormatDefinition();
                _formatError = null;
            }
            catch (Exception ex)
            {
                // 不回退到任何内置格式：以未配置状态启动，并把原因交给界面提示。
                _format = new FormatDefinition();
                _formatError = ex.Message;
            }
        }

        private void OpenCsvCore(string path)
        {
            string full = _files.Normalize(path);

            if (Directory.Exists(full))
                throw new InvalidOperationException("这是一个文件夹，请选择 CSV 文件。");

            if (!File.Exists(full))
                throw new InvalidOperationException("找不到文件：" + full);

            _csvPath = full;
            _csvName = Path.GetFileName(full);
            _csvTemporary = false;
            _lastOutputPath = null;

            RememberDirectory(Path.GetDirectoryName(full));
        }

        private void RememberDirectory(string directory)
        {
            if (string.IsNullOrEmpty(directory))
                return;

            for (int i = _recentDirectories.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_recentDirectories[i], directory, FileSystemService.PathComparison))
                    _recentDirectories.RemoveAt(i);
            }

            _recentDirectories.Insert(0, directory);

            while (_recentDirectories.Count > MaxRecentDirectories)
                _recentDirectories.RemoveAt(_recentDirectories.Count - 1);
        }

        private static string SanitizeFileName(string fileName)
        {
            string name = string.IsNullOrWhiteSpace(fileName) ? "dropped.csv" : fileName;

            try
            {
                name = Path.GetFileName(name.Trim());
            }
            catch
            {
                name = "dropped.csv";
            }

            if (string.IsNullOrWhiteSpace(name))
                name = "dropped.csv";

            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder builder = new StringBuilder(name.Length);

            foreach (char ch in name)
                builder.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);

            return builder.ToString();
        }
    }
}
