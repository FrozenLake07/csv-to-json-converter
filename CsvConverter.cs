using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CsvJsonGui
{
    public enum EncodingMode
    {
        Auto,
        Utf8,
        Gb18030
    }

    public sealed class ConversionException : Exception
    {
        public ConversionException(string message) : base(message)
        {
        }
    }

    public sealed class ConversionResult
    {
        public string Json { get; set; }
        public int RowCount { get; set; }
        public int ColumnCount { get; set; }
        public string EncodingName { get; set; }
        public int IgnoredColumnCount { get; set; }
        public List<string> CsvHeaders { get; set; }
    }

    public static class CsvConverter
    {
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        static CsvConverter()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }

        private sealed class DecodedText
        {
            public string Text;
            public string EncodingName;
        }

        private sealed class CsvRecord
        {
            public int Line;
            public string[] Values;
        }

        public static ConversionResult ConvertFile(
            string path,
            EncodingMode mode,
            string arraySeparator,
            FormatDefinition format)
        {
            if (string.IsNullOrEmpty(arraySeparator))
                throw new ConversionException("数组分隔符不能为空。");

            if (format == null)
                throw new ConversionException("格式配置为空。");

            FormatDefinition current = format.Clone();
            current.Normalize();
            string formatError = current.Validate();
            if (formatError != null)
                throw new ConversionException("格式配置无效：" + formatError);

            byte[] bytes;

            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception ex)
            {
                throw new ConversionException("无法读取文件：" + ex.Message);
            }

            if (bytes.Length == 0)
                throw new ConversionException("文件是空的，没有可以转换的内容。");

            DecodedText decoded = Decode(bytes, mode);

            if (decoded.Text.IndexOf('\0') >= 0)
            {
                throw new ConversionException(
                    "文件包含空字符，可能不是普通文本 CSV。请把它另存为“CSV UTF-8”后重试。");
            }

            List<CsvRecord> records = ParseCsv(decoded.Text);

            if (records.Count == 0)
                throw new ConversionException("CSV 文件里没有内容（全是空行）。");

            CsvRecord headerRecord = records[0];
            int columnCount = headerRecord.Values.Length;
            string[] headers = new string[columnCount];

            for (int i = 0; i < columnCount; i++)
                headers[i] = headerRecord.Values[i].Trim();

            // 按格式配置，找到每个输出字段对应的 CSV 列下标。
            int[] sourceIndexes = new int[current.Fields.Count];
            List<string> missingSources = new List<string>();

            for (int f = 0; f < current.Fields.Count; f++)
            {
                string source = current.Fields[f].Source;
                int matchCount = 0;
                int matchIndex = -1;

                for (int c = 0; c < columnCount; c++)
                {
                    if (string.Equals(headers[c], source, StringComparison.OrdinalIgnoreCase))
                    {
                        matchCount++;
                        matchIndex = c;
                    }
                }

                if (matchCount == 0)
                {
                    if (!missingSources.Contains(source))
                        missingSources.Add(source);
                }
                else if (matchCount > 1)
                {
                    throw new ConversionException(
                        "CSV 表头中有多个名为“" + source + "”的列，无法确定映射。");
                }
                else
                {
                    sourceIndexes[f] = matchIndex;
                }
            }

            if (missingSources.Count > 0)
            {
                List<string> shownHeaders = new List<string>();
                foreach (string header in headers)
                    shownHeaders.Add(header.Length == 0 ? "(空列名)" : header);

                throw new ConversionException(
                    "CSV 中没有找到格式配置所需的列：" +
                    string.Join("、", missingSources.ToArray()) +
                    "\n当前 CSV 列：" + string.Join("、", shownHeaders.ToArray()) +
                    "\n请检查 CSV 表头，或修改字段映射。");
            }

            HashSet<string> mappedSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (FieldMapping field in current.Fields)
                mappedSources.Add(field.Source);

            int ignoredColumnCount = 0;
            for (int c = 0; c < columnCount; c++)
            {
                if (!mappedSources.Contains(headers[c]))
                    ignoredColumnCount++;
            }

            for (int r = 1; r < records.Count; r++)
            {
                CsvRecord record = records[r];
                if (record.Values.Length != columnCount)
                {
                    throw new ConversionException(
                        "CSV 第 " + record.Line.ToString(CultureInfo.InvariantCulture) +
                        " 行有 " + record.Values.Length.ToString(CultureInfo.InvariantCulture) +
                        " 列，但表头有 " + columnCount.ToString(CultureInfo.InvariantCulture) + " 列。");
                }
            }

            int rowCount = records.Count - 1;
            StringBuilder json = new StringBuilder(Math.Max(64, decoded.Text.Length + 64));

            if (rowCount == 0)
            {
                json.Append("[]\n");
            }
            else
            {
                json.Append("[\n");

                List<HashSet<string>> uniqueValues = new List<HashSet<string>>();
                foreach (FieldMapping field in current.Fields)
                {
                    uniqueValues.Add(field.Unique
                        ? new HashSet<string>(StringComparer.Ordinal)
                        : null);
                }

                for (int r = 1; r < records.Count; r++)
                {
                    CsvRecord record = records[r];
                    json.Append("  {\n");

                    for (int f = 0; f < current.Fields.Count; f++)
                    {
                        FieldMapping field = current.Fields[f];
                        string raw = record.Values[sourceIndexes[f]];

                        json.Append("    ");
                        AppendJsonString(json, field.Target);
                        json.Append(": ");

                        string uniqueKey = AppendFieldValue(
                            json,
                            raw,
                            field,
                            record,
                            arraySeparator);

                        if (field.Unique && !uniqueValues[f].Add(uniqueKey))
                        {
                            throw new ConversionException(
                                "CSV 第 " + record.Line.ToString(CultureInfo.InvariantCulture) +
                                " 行：字段 " + field.Target + " 的值重复：" +
                                ShortenForMessage(raw) + "。");
                        }

                        if (f < current.Fields.Count - 1)
                            json.Append(',');
                        json.Append('\n');
                    }

                    json.Append("  }");
                    if (r < records.Count - 1)
                        json.Append(',');
                    json.Append('\n');
                }

                json.Append("]\n");
            }

            List<string> csvHeaders = new List<string>();
            csvHeaders.AddRange(headers);

            return new ConversionResult
            {
                Json = json.ToString(),
                RowCount = rowCount,
                ColumnCount = current.Fields.Count,
                EncodingName = decoded.EncodingName,
                IgnoredColumnCount = ignoredColumnCount,
                CsvHeaders = csvHeaders
            };
        }

        public static List<string> ReadHeaderNames(string path, EncodingMode mode)
        {
            byte[] bytes;

            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception ex)
            {
                throw new ConversionException("无法读取文件：" + ex.Message);
            }

            if (bytes.Length == 0)
                return new List<string>();

            DecodedText decoded = Decode(bytes, mode);
            List<CsvRecord> records = ParseCsv(decoded.Text);
            List<string> result = new List<string>();

            if (records.Count == 0)
                return result;

            foreach (string raw in records[0].Values)
                result.Add(raw.Trim());

            return result;
        }

        private static string AppendFieldValue(
            StringBuilder json,
            string raw,
            FieldMapping field,
            CsvRecord record,
            string arraySeparator)
        {
            string trimmed = raw.Trim();

            if (field.Required && trimmed.Length == 0)
                throw RowFieldError(record, "字段 " + field.Target + " 不能为空。");

            if (field.Type == FieldTypes.String)
            {
                AppendJsonString(json, raw);
                return raw;
            }

            if (field.Type == FieldTypes.Int)
            {
                int value;

                if (!int.TryParse(
                    trimmed,
                    NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture,
                    out value))
                {
                    throw RowFieldError(
                        record,
                        "字段 " + field.Target + " 必须是整数，当前值是“" +
                        ShortenForMessage(trimmed) + "”。");
                }

                CheckMinimum(value, field, record);
                string text = value.ToString(CultureInfo.InvariantCulture);
                json.Append(text);
                return text;
            }

            if (field.Type == FieldTypes.Float)
            {
                double value;

                if (!double.TryParse(
                    trimmed,
                    NumberStyles.AllowLeadingSign |
                    NumberStyles.AllowDecimalPoint |
                    NumberStyles.AllowExponent,
                    CultureInfo.InvariantCulture,
                    out value) ||
                    double.IsNaN(value) ||
                    double.IsInfinity(value))
                {
                    throw RowFieldError(
                        record,
                        "字段 " + field.Target + " 必须是数字，当前值是“" +
                        ShortenForMessage(trimmed) + "”。");
                }

                CheckMinimum(value, field, record);
                string text = value.ToString("R", CultureInfo.InvariantCulture);
                json.Append(text);
                return text;
            }

            if (field.Type == FieldTypes.Bool)
            {
                bool value;

                if (!TryParseBool(trimmed, out value))
                {
                    throw RowFieldError(
                        record,
                        "字段 " + field.Target + " 必须是 true/false（或 1/0），当前值是“" +
                        ShortenForMessage(trimmed) + "”。");
                }

                string text = value ? "true" : "false";
                json.Append(text);
                return text;
            }

            if (field.Type == FieldTypes.StringArray)
            {
                string[] tags = ParseTags(raw, arraySeparator);
                AppendTags(json, tags);
                return string.Join("\u001F", tags);
            }

            throw new ConversionException("内部错误：未知字段类型 " + field.Type);
        }

        private static void CheckMinimum(double value, FieldMapping field, CsvRecord record)
        {
            if (!field.HasMinimum || value >= field.Minimum)
                return;

            throw RowFieldError(
                record,
                "字段 " + field.Target + " 的值 " +
                value.ToString("R", CultureInfo.InvariantCulture) +
                " 小于最小值 " +
                field.Minimum.ToString("R", CultureInfo.InvariantCulture) + "。");
        }

        private static bool TryParseBool(string text, out bool value)
        {
            if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase) || text == "1")
            {
                value = true;
                return true;
            }

            if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase) || text == "0")
            {
                value = false;
                return true;
            }

            value = false;
            return false;
        }

        private static ConversionException RowFieldError(CsvRecord record, string message)
        {
            return new ConversionException(
                "CSV 第 " + record.Line.ToString(CultureInfo.InvariantCulture) +
                " 行：" + message);
        }

        private static string ShortenForMessage(string value)
        {
            if (value == null)
                return "";

            string text = value.Replace("\r", " ").Replace("\n", " ");
            if (text.Length <= 48)
                return text;

            return text.Substring(0, 48) + "…";
        }

        private static string[] ParseTags(string raw, string arraySeparator)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return new string[0];

            string[] parts = raw.Split(
                new string[] { arraySeparator },
                StringSplitOptions.None);

            List<string> tags = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (string part in parts)
            {
                string tag = part.Trim();
                if (tag.Length == 0)
                    continue;

                if (seen.Add(tag))
                    tags.Add(tag);
            }

            return tags.ToArray();
        }

        private static void AppendTags(StringBuilder json, string[] tags)
        {
            json.Append('[');

            for (int i = 0; i < tags.Length; i++)
            {
                if (i > 0)
                    json.Append(", ");

                AppendJsonString(json, tags[i]);
            }

            json.Append(']');
        }

        private static DecodedText Decode(byte[] bytes, EncodingMode mode)
        {
            if (mode == EncodingMode.Utf8)
            {
                try
                {
                    return DecodeUtf8(bytes);
                }
                catch (DecoderFallbackException)
                {
                    throw new ConversionException(
                        "文件不是有效的 UTF-8。可以把编码改成“自动识别”或“GB18030 / GBK”后重试。");
                }
            }

            if (mode == EncodingMode.Gb18030)
            {
                try
                {
                    return DecodeGb18030(bytes);
                }
                catch (DecoderFallbackException)
                {
                    throw new ConversionException(
                        "文件不是有效的 GB18030 / GBK。可以把编码改成“自动识别”或“UTF-8”后重试。");
                }
            }

            try
            {
                return DecodeUtf8(bytes);
            }
            catch (DecoderFallbackException)
            {
                // UTF-8 解码失败后尝试中文 Windows Excel 常见的 GBK 编码。
            }

            try
            {
                return DecodeGb18030(bytes);
            }
            catch (DecoderFallbackException)
            {
                throw new ConversionException(
                    "无法识别文件编码。请确认 CSV 是 UTF-8 或 GB18030/GBK 编码。");
            }
        }

        private static DecodedText DecodeUtf8(byte[] bytes)
        {
            bool hasBom = bytes.Length >= 3 &&
                          bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            string text = StrictUtf8.GetString(bytes);
            if (text.Length > 0 && text[0] == '\uFEFF')
                text = text.Substring(1);

            return new DecodedText
            {
                Text = text,
                EncodingName = hasBom ? "UTF-8（带 BOM）" : "UTF-8"
            };
        }

        private static DecodedText DecodeGb18030(byte[] bytes)
        {
            Encoding encoding = Encoding.GetEncoding(
                54936,
                EncoderFallback.ExceptionFallback,
                DecoderFallback.ExceptionFallback);
            string text = encoding.GetString(bytes);
            if (text.Length > 0 && text[0] == '\uFEFF')
                text = text.Substring(1);

            return new DecodedText
            {
                Text = text,
                EncodingName = "GB18030 / GBK"
            };
        }

        private static List<CsvRecord> ParseCsv(string text)
        {
            List<CsvRecord> records = new List<CsvRecord>();
            List<string> row = new List<string>();
            StringBuilder field = new StringBuilder();
            bool inQuotes = false;
            int line = 1;
            int quoteStartLine = 0;
            int recordStartLine = 1;

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];

                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            field.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        if (ch == '\n')
                            line++;
                        field.Append(ch);
                    }

                    continue;
                }

                if (ch == '"' && field.Length == 0)
                {
                    inQuotes = true;
                    quoteStartLine = line;
                }
                else if (ch == ',')
                {
                    row.Add(field.ToString());
                    field.Length = 0;
                }
                else if (ch == '\r' || ch == '\n')
                {
                    if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                        i++;

                    row.Add(field.ToString());
                    field.Length = 0;
                    records.Add(new CsvRecord { Line = recordStartLine, Values = row.ToArray() });
                    row.Clear();
                    line++;
                    recordStartLine = line;
                }
                else
                {
                    field.Append(ch);
                }
            }

            if (inQuotes)
            {
                throw new ConversionException(
                    "CSV 第 " + quoteStartLine.ToString(CultureInfo.InvariantCulture) +
                    " 行开始的引号没有闭合。");
            }

            if (field.Length > 0 || row.Count > 0)
            {
                row.Add(field.ToString());
                records.Add(new CsvRecord { Line = recordStartLine, Values = row.ToArray() });
            }

            List<CsvRecord> result = new List<CsvRecord>();
            foreach (CsvRecord record in records)
            {
                if (record.Values.Length == 1 && record.Values[0].Trim().Length == 0)
                    continue;
                result.Add(record);
            }

            return result;
        }

        private static void AppendJsonString(StringBuilder json, string value)
        {
            json.Append('"');

            foreach (char ch in value)
            {
                switch (ch)
                {
                    case '"':
                        json.Append("\\\"");
                        break;
                    case '\\':
                        json.Append("\\\\");
                        break;
                    case '\b':
                        json.Append("\\b");
                        break;
                    case '\f':
                        json.Append("\\f");
                        break;
                    case '\n':
                        json.Append("\\n");
                        break;
                    case '\r':
                        json.Append("\\r");
                        break;
                    case '\t':
                        json.Append("\\t");
                        break;
                    default:
                        if (ch < 0x20)
                        {
                            json.Append("\\u");
                            json.Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            json.Append(ch);
                        }
                        break;
                }
            }

            json.Append('"');
        }
    }
}
