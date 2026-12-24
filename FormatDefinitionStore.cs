using System;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CsvJsonGui
{
    public static class FormatDefinitionStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static string DefaultConfigPath
        {
            get
            {
                return Path.Combine(AppContext.BaseDirectory, "format.json");
            }
        }

        public static FormatDefinition Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return new FormatDefinition();

            string json;
            try
            {
                json = File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                throw new InvalidDataException("无法读取格式配置文件：" + ex.Message, ex);
            }

            FormatDefinition format;
            try
            {
                format = JsonSerializer.Deserialize<FormatDefinition>(json, JsonOptions);
            }
            catch (Exception ex)
            {
                throw new InvalidDataException("format.json 不是有效的格式配置文件：" + ex.Message, ex);
            }

            if (format == null)
                throw new InvalidDataException("format.json 内容为空。");

            format.Normalize();
            string error = format.Validate();
            if (error != null)
                throw new InvalidDataException("format.json 配置无效：" + error);

            return format;
        }

        public static void Save(string path, FormatDefinition format)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("配置保存路径不能为空。", "path");
            if (format == null)
                throw new ArgumentNullException("format");

            FormatDefinition normalized = format.Clone();
            normalized.Normalize();
            string error = normalized.Validate();
            if (error != null)
                throw new InvalidOperationException("格式配置无效：" + error);

            string directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            string json = JsonSerializer.Serialize(normalized, JsonOptions);
            File.WriteAllText(path, json, new UTF8Encoding(false));
        }
    }
}
