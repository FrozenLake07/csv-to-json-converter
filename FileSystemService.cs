using System;
using System.Collections.Generic;
using System.IO;

namespace CsvJsonGui
{
    internal sealed class FileEntry
    {
        public string Name { get; set; }
        public string Kind { get; set; }
        public long Size { get; set; }
        public long Modified { get; set; }
    }

    internal sealed class DirectoryListing
    {
        public string Path { get; set; }
        public string Parent { get; set; }
        public List<FileEntry> Entries { get; set; }
        public bool Truncated { get; set; }
    }

    internal sealed class Place
    {
        public string Name { get; set; }
        public string Path { get; set; }
    }

    /// <summary>
    /// 界面内置文件选择器用到的目录读取：只做列目录和路径规整，不读写文件内容。
    /// </summary>
    internal sealed class FileSystemService
    {
        private const int MaxEntries = 2000;

        private static readonly string[] DefaultExtensions = { ".csv", ".txt" };

        public static StringComparison PathComparison
        {
            get
            {
                return OperatingSystem.IsWindows()
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;
            }
        }

        public string Normalize(string path)
        {
            if (path == null)
                throw new InvalidOperationException("路径不能为空。");

            string text = path.Trim().Trim('"');
            if (text.Length == 0)
                throw new InvalidOperationException("路径不能为空。");

            text = Environment.ExpandEnvironmentVariables(text);

            try
            {
                return Path.GetFullPath(text);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("无效的路径：" + ex.Message);
            }
        }

        public DirectoryListing List(string path, bool showAll, string extensions)
        {
            string full = Normalize(path);

            if (!Directory.Exists(full))
                throw new InvalidOperationException("找不到文件夹：" + full);

            string[] allowed = ParseExtensions(extensions);
            List<FileEntry> entries = new List<FileEntry>();

            try
            {
                foreach (string directory in Directory.EnumerateDirectories(full))
                {
                    if (entries.Count >= MaxEntries)
                        break;

                    string name = Path.GetFileName(directory);
                    if (!showAll && IsHidden(directory, name))
                        continue;

                    entries.Add(new FileEntry
                    {
                        Name = name,
                        Kind = "dir",
                        Size = 0,
                        Modified = ToUnixMilliseconds(Directory.GetLastWriteTimeUtc(directory))
                    });
                }

                foreach (string file in Directory.EnumerateFiles(full))
                {
                    if (entries.Count >= MaxEntries)
                        break;

                    string name = Path.GetFileName(file);
                    if (!showAll && (IsHidden(file, name) || !IsInteresting(name, allowed)))
                        continue;

                    FileInfo info = new FileInfo(file);
                    entries.Add(new FileEntry
                    {
                        Name = name,
                        Kind = "file",
                        Size = info.Length,
                        Modified = ToUnixMilliseconds(info.LastWriteTimeUtc)
                    });
                }
            }
            catch (UnauthorizedAccessException)
            {
                throw new InvalidOperationException("没有权限读取这个文件夹：" + full);
            }
            catch (IOException ex)
            {
                throw new InvalidOperationException("无法读取文件夹：" + ex.Message);
            }

            entries.Sort(CompareEntries);

            DirectoryInfo parent = Directory.GetParent(full);

            return new DirectoryListing
            {
                Path = full,
                Parent = parent == null ? null : parent.FullName,
                Entries = entries,
                Truncated = entries.Count >= MaxEntries
            };
        }

        public List<Place> Places(string csvPath, IEnumerable<string> recentDirectories)
        {
            List<Place> places = new List<Place>();

            if (!string.IsNullOrEmpty(csvPath))
            {
                string directory = Path.GetDirectoryName(csvPath);
                if (!string.IsNullOrEmpty(directory))
                    Add(places, "当前 CSV 所在文件夹", directory);
            }

            AddIfExists(places, "桌面", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddIfExists(places, "文档", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));

            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(profile))
            {
                AddIfExists(places, "下载", Path.Combine(profile, "Downloads"));
                AddIfExists(places, "主目录", profile);
            }

            AddIfExists(places, "程序所在文件夹", AppContext.BaseDirectory);

            foreach (Place drive in Drives())
                Add(places, drive.Name, drive.Path);

            if (recentDirectories != null)
            {
                foreach (string directory in recentDirectories)
                    AddIfExists(places, "最近：" + Path.GetFileName(directory), directory);
            }

            return places;
        }

        private static List<Place> Drives()
        {
            List<Place> drives = new List<Place>();

            if (OperatingSystem.IsWindows())
            {
                foreach (DriveInfo drive in DriveInfo.GetDrives())
                {
                    if (!drive.IsReady)
                        continue;

                    drives.Add(new Place
                    {
                        Name = "磁盘 " + drive.Name.TrimEnd('\\', '/'),
                        Path = drive.RootDirectory.FullName
                    });
                }
            }
            else
            {
                drives.Add(new Place { Name = "根目录", Path = "/" });
            }

            return drives;
        }

        private static void AddIfExists(List<Place> places, string name, string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
                return;

            Add(places, name, path);
        }

        private static void Add(List<Place> places, string name, string path)
        {
            string full;
            try
            {
                full = Path.GetFullPath(path);
            }
            catch
            {
                return;
            }

            foreach (Place existing in places)
            {
                if (string.Equals(existing.Path, full, PathComparison))
                    return;
            }

            places.Add(new Place { Name = name, Path = full });
        }

        private static string[] ParseExtensions(string extensions)
        {
            if (string.IsNullOrWhiteSpace(extensions))
                return DefaultExtensions;

            List<string> parsed = new List<string>();

            foreach (string raw in extensions.Split(','))
            {
                string item = raw.Trim();
                if (item.Length == 0)
                    continue;

                parsed.Add(item.StartsWith(".", StringComparison.Ordinal) ? item : "." + item);
            }

            return parsed.Count == 0 ? DefaultExtensions : parsed.ToArray();
        }

        private static bool IsInteresting(string name, string[] allowed)
        {
            string extension = Path.GetExtension(name);

            foreach (string item in allowed)
            {
                if (string.Equals(extension, item, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static bool IsHidden(string path, string name)
        {
            if (name.StartsWith(".", StringComparison.Ordinal))
                return true;

            try
            {
                return (File.GetAttributes(path) & FileAttributes.Hidden) == FileAttributes.Hidden;
            }
            catch
            {
                return false;
            }
        }

        private static int CompareEntries(FileEntry left, FileEntry right)
        {
            bool leftDir = left.Kind == "dir";
            bool rightDir = right.Kind == "dir";

            if (leftDir != rightDir)
                return leftDir ? -1 : 1;

            return string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);
        }

        private static long ToUnixMilliseconds(DateTime value)
        {
            return (long)(value - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }
    }
}
