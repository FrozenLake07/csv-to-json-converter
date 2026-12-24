using System;
using System.Collections.Generic;

namespace CsvJsonGui
{
    public static class FieldTypes
    {
        public const string String = "string";
        public const string Int = "int";
        public const string Float = "float";
        public const string Bool = "bool";
        public const string StringArray = "string[]";

        public static readonly string[] All =
        {
            String,
            Int,
            Float,
            Bool,
            StringArray
        };

        public static bool IsKnown(string type)
        {
            foreach (string item in All)
            {
                if (string.Equals(item, type, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }
    }

    public sealed class FieldMapping
    {
        public string Source { get; set; }
        public string Target { get; set; }
        public string Type { get; set; }
        public bool Required { get; set; }
        public bool Unique { get; set; }
        public bool HasMinimum { get; set; }
        public double Minimum { get; set; }

        public FieldMapping()
        {
            Source = "";
            Target = "";
            Type = FieldTypes.String;
        }

        public FieldMapping(string source, string target, string type)
        {
            Source = source;
            Target = target;
            Type = type;
        }

        public FieldMapping Clone()
        {
            return new FieldMapping
            {
                Source = Source,
                Target = Target,
                Type = Type,
                Required = Required,
                Unique = Unique,
                HasMinimum = HasMinimum,
                Minimum = Minimum
            };
        }
    }

    public sealed class FormatDefinition
    {
        public int Version { get; set; }
        public List<FieldMapping> Fields { get; set; }

        public FormatDefinition()
        {
            Version = 1;
            Fields = new List<FieldMapping>();
        }

        public FormatDefinition Clone()
        {
            FormatDefinition copy = new FormatDefinition();
            copy.Version = Version;

            if (Fields != null)
            {
                foreach (FieldMapping field in Fields)
                    copy.Fields.Add(field == null ? null : field.Clone());
            }

            return copy;
        }

        public void Normalize()
        {
            if (Fields == null)
                Fields = new List<FieldMapping>();

            foreach (FieldMapping field in Fields)
            {
                if (field == null)
                    continue;

                field.Source = (field.Source ?? "").Trim();
                field.Target = (field.Target ?? "").Trim();
                field.Type = (field.Type ?? FieldTypes.String).Trim().ToLowerInvariant();
            }
        }

        public string Validate()
        {
            if (Fields == null || Fields.Count == 0)
                return "至少需要配置一个输出字段。";

            HashSet<string> targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < Fields.Count; i++)
            {
                FieldMapping field = Fields[i];
                int number = i + 1;

                if (field == null)
                    return "第 " + number + " 个字段配置为空。";

                if (string.IsNullOrWhiteSpace(field.Source))
                    return "第 " + number + " 个字段：CSV 列名不能为空。";

                if (string.IsNullOrWhiteSpace(field.Target))
                    return "第 " + number + " 个字段：JSON 字段名不能为空。";

                if (field.Target.IndexOf('\r') >= 0 ||
                    field.Target.IndexOf('\n') >= 0 ||
                    field.Target.IndexOf('\t') >= 0)
                {
                    return "第 " + number + " 个字段：JSON 字段名不能包含换行或制表符。";
                }

                if (!FieldTypes.IsKnown(field.Type))
                {
                    return "第 " + number + " 个字段：未知类型 “" + field.Type +
                           "”。可用类型：" + string.Join("、", FieldTypes.All);
                }

                if (!targets.Add(field.Target))
                    return "JSON 字段名重复：" + field.Target;

                if (field.HasMinimum)
                {
                    if (field.Type != FieldTypes.Int && field.Type != FieldTypes.Float)
                    {
                        return "第 " + number + " 个字段：只有 int 或 float 类型可以设置最小值。";
                    }

                    if (double.IsNaN(field.Minimum) || double.IsInfinity(field.Minimum))
                        return "第 " + number + " 个字段：最小值不是有效数字。";
                }
            }

            return null;
        }

    }
}
