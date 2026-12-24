using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CsvJsonGui;

namespace CsvJsonGuiTests
{
    internal static class ConverterTests
    {
        private const string Header =
            "id,key,type,maxStacksize,maxDurability,tags,heal,damage";

        private static string _dir;
        private static int _passed;
        private static int _fileSequence;

        private static int Main(string[] args)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            _dir = Path.GetFullPath(args.Length > 0
                ? args[0]
                : Path.Combine(Path.GetTempPath(), "csvjson-tests"));
            Directory.CreateDirectory(_dir);

            try
            {
                TestExampleFormat();
                TestExampleFiles();
                TestUtf8AndGbkResultsMatch();
                TestExactSchemaAndColumnOrder();
                TestUtf8Bom();
                TestTags();
                TestExtraColumnsIgnored();
                TestErrors();
                TestCustomFormat();
                TestFieldTypes();
                TestCustomValidatorsAndErrors();
                TestFormatConfigValidation();
                TestFormatConfigStore();
                TestReadHeaderNames();
                TestHeaderOnly();
                TestLargeTable();
                _passed += HostTests.Run(_dir);

                Console.WriteLine("ALL TESTS PASSED: " + _passed.ToString());
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("TEST FAILED: " + ex.Message);
                Console.Error.WriteLine(ex.ToString());
                return 1;
            }
        }

        private static FormatDefinition ExampleFormat()
        {
            FormatDefinition format = new FormatDefinition();
            format.Fields.Add(new FieldMapping("id", "id", FieldTypes.Int) { Required = true, Unique = true });
            format.Fields.Add(new FieldMapping("key", "key", FieldTypes.String) { Required = true, Unique = true });
            format.Fields.Add(new FieldMapping("type", "type", FieldTypes.String) { Required = true });
            format.Fields.Add(new FieldMapping("maxStacksize", "maxStacksize", FieldTypes.Int) { HasMinimum = true, Minimum = 1 });
            format.Fields.Add(new FieldMapping("maxDurability", "maxDurability", FieldTypes.Int) { HasMinimum = true, Minimum = 0 });
            format.Fields.Add(new FieldMapping("tags", "tags", FieldTypes.StringArray));
            format.Fields.Add(new FieldMapping("heal", "heal", FieldTypes.Int));
            format.Fields.Add(new FieldMapping("damage", "damage", FieldTypes.Int));
            return format;
        }

        private static string BaseCsv()
        {
            return
                "名字," + Header + "\r\n" +
                "苹果,1,apple,Food,64,0,fruit|food,4,0\r\n" +
                "铁镐,2,iron_pickaxe,Tool,1,250,tool|pickaxe|tool,0,3\r\n" +
                "石头,3,stone,Block,64,0,\"建筑 | 石头\",0,0\r\n" +
                "木棍,4,stick,Material,64,0,,0,1\r\n";
        }

        private static string ExpectedAppleJson()
        {
            return
                "[\n" +
                "  {\n" +
                "    \"id\": 1,\n" +
                "    \"key\": \"apple\",\n" +
                "    \"type\": \"Food\",\n" +
                "    \"maxStacksize\": 64,\n" +
                "    \"maxDurability\": 0,\n" +
                "    \"tags\": [\"fruit\", \"food\"],\n" +
                "    \"heal\": 4,\n" +
                "    \"damage\": 0\n" +
                "  }\n" +
                "]\n";
        }

        private static void TestExampleFormat()
        {
            FormatDefinition format = ExampleFormat();

            Check(format.Fields.Count == 8, "示例格式应有 8 个字段");
            Check(format.Fields[0].Source == "id" && format.Fields[0].Type == FieldTypes.Int, "id 映射错误");
            Check(format.Fields[0].Unique, "示例 id 应唯一");
            Check(format.Fields[3].Target == "maxStacksize", "示例字段名必须是 maxStacksize");
            Check(format.Fields[3].HasMinimum && format.Fields[3].Minimum == 1, "maxStacksize 最小值应为 1");
            Check(format.Fields[4].HasMinimum && format.Fields[4].Minimum == 0, "maxDurability 最小值应为 0");
            Check(format.Fields[5].Type == FieldTypes.StringArray, "tags 应为 string[]");
            Check(format.Validate() == null, "示例格式应通过校验");

            FormatDefinition empty = new FormatDefinition();
            Check(empty.Fields.Count == 0, "新格式不应自带任何默认字段");
            Check(empty.Validate().Contains("至少需要配置一个输出字段"), "空格式应校验失败");
        }

        private static void TestExampleFiles()
        {
            string baseDir = AppContext.BaseDirectory;
            string formatPath = Path.Combine(baseDir, "format.itemdefinition.json");
            string csvPath = Path.Combine(baseDir, "items.csv");
            string jsonPath = Path.Combine(baseDir, "items.json");

            Check(File.Exists(formatPath), "示例格式文件应随测试复制到输出目录");
            Check(File.Exists(csvPath), "示例 CSV 应随测试复制到输出目录");
            Check(File.Exists(jsonPath), "示例 JSON 应随测试复制到输出目录");

            FormatDefinition format = FormatDefinitionStore.Load(formatPath);
            Check(format.Fields.Count == 8, "示例格式文件应包含 8 个字段");
            Check(format.Fields[4].Target == "maxDurability" && format.Fields[4].HasMinimum, "示例格式文件的最小值规则丢失");

            ConversionResult result = CsvConverter.ConvertFile(csvPath, EncodingMode.Auto, "|", format);
            string expected = File.ReadAllText(jsonPath, Encoding.UTF8).Replace("\r\n", "\n").TrimEnd('\n');
            string actual = result.Json.Replace("\r\n", "\n").TrimEnd('\n');
            Check(actual == expected, "示例 CSV 加示例格式应生成示例 JSON");
            Check(result.RowCount == 4, "示例 CSV 应有 4 条记录");
        }

        private static void TestUtf8AndGbkResultsMatch()
        {
            string utf8Path = WriteText("items-utf8.csv", BaseCsv(), new UTF8Encoding(false), false);
            string gbkPath = WriteText("items-gbk.csv", BaseCsv(), Encoding.GetEncoding(936), false);

            ConversionResult utf8 = CsvConverter.ConvertFile(
                utf8Path, EncodingMode.Auto, "|", ExampleFormat());
            ConversionResult gbk = CsvConverter.ConvertFile(
                gbkPath, EncodingMode.Auto, "|", ExampleFormat());

            Check(utf8.RowCount == 4, "UTF-8 行数应为 4");
            Check(utf8.ColumnCount == 8, "输出字段数应为 8");
            Check(utf8.EncodingName == "UTF-8", "UTF-8 编码名称");
            Check(gbk.EncodingName == "GB18030 / GBK", "GBK 应被自动识别");
            Check(utf8.Json == gbk.Json, "UTF-8 与 GBK 的转换结果必须一致");
            Check(utf8.IgnoredColumnCount == 1, "名字列应被计入忽略列");
            Check(utf8.CsvHeaders != null && utf8.CsvHeaders.Count == 9 && utf8.CsvHeaders[0] == "名字",
                "CsvHeaders 应包含原始表头");
            Check(!utf8.Json.Contains("名字"), "名字列不应输出到 JSON");
            Check(!utf8.Json.Contains("苹果"), "名字列的内容不应输出到 JSON");

            Check(utf8.Json.Contains("\"id\": 1,"), "id 输出错误");
            Check(utf8.Json.Contains("\"key\": \"apple\","), "key 输出错误");
            Check(utf8.Json.Contains("\"type\": \"Food\","), "type 输出错误");
            Check(utf8.Json.Contains("\"maxStacksize\": 64,"), "maxStacksize 输出错误");
            Check(utf8.Json.Contains("\"maxDurability\": 250,"), "maxDurability 输出错误");
            Check(utf8.Json.Contains("\"tags\": [\"fruit\", \"food\"],"), "tags 应为 JSON 数组");
            Check(utf8.Json.Contains("\"tags\": [\"tool\", \"pickaxe\"],"), "重复 tag 应被去掉");
            Check(utf8.Json.Contains("\"tags\": [\"建筑\", \"石头\"],"), "中文 tag 与两端空格处理错误");
            Check(utf8.Json.Contains("\"tags\": [],"), "空 tags 应输出 []");
            Check(utf8.Json.Contains("\"heal\": 4,"), "heal 输出错误");
            Check(utf8.Json.Contains("\"damage\": 3"), "damage 输出错误");

            File.WriteAllText(Path.Combine(_dir, "out-itemdefinition.json"), gbk.Json, new UTF8Encoding(false));
        }

        private static void TestExactSchemaAndColumnOrder()
        {
            string csv =
                "key,ID,Type,MAXSTACKSIZE,maxDurability,TAGS,Heal,DAMAGE\r\n" +
                "apple,1,Food,64,0,fruit|food,4,0\r\n";
            string path = WriteText("reordered.csv", csv, new UTF8Encoding(false), false);

            ConversionResult result = CsvConverter.ConvertFile(
                path, EncodingMode.Auto, "|", ExampleFormat());

            Check(result.Json == ExpectedAppleJson(), "字段顺序或大小写匹配结果不符合预期");
            Check(result.IgnoredColumnCount == 0, "没有多余列时应为 0");
        }

        private static void TestUtf8Bom()
        {
            string csv = Header + "\r\n1,apple,Food,64,0,fruit|food,4,0\r\n";
            string path = WriteText("items-bom.csv", csv, new UTF8Encoding(false), true);
            ConversionResult result = CsvConverter.ConvertFile(
                path, EncodingMode.Auto, "|", ExampleFormat());

            Check(result.EncodingName == "UTF-8（带 BOM）", "应识别 UTF-8 BOM");
            Check(result.Json == ExpectedAppleJson(), "BOM 不应破坏首个字段名");
            Check(result.IgnoredColumnCount == 0, "BOM 文件没有多余列");
        }

        private static void TestTags()
        {
            string csv =
                Header + "\r\n" +
                "1,apple,Food,64,0,\" fruit ; food ; fruit ; \",4,0\r\n" +
                "2,stick,Material,64,0,,0,1\r\n" +
                "3,test,Food,64,0,\"a \"\"quote\"\" tag|b, c\",0,0\r\n";
            string path = WriteText("tags-semicolon.csv", csv, new UTF8Encoding(false), false);

            ConversionResult result = CsvConverter.ConvertFile(
                path, EncodingMode.Auto, ";", ExampleFormat());
            Check(result.RowCount == 3, "tags 测试行数错误");
            Check(result.Json.Contains("\"tags\": [\"fruit\", \"food\"],"), "分号分隔及去重错误");
            Check(result.Json.Contains("\"tags\": [],"), "空 tags 错误");
            Check(result.Json.Contains("\"tags\": [\"a \\\"quote\\\" tag|b, c\"],"), "tag 中引号/逗号处理错误");

            ConversionResult pipeResult = CsvConverter.ConvertFile(
                path, EncodingMode.Auto, "|", ExampleFormat());
            Check(pipeResult.Json.Contains("\"tags\": [\"a \\\"quote\\\" tag\", \"b, c\"],"), "竖线分隔错误");
        }

        private static void TestExtraColumnsIgnored()
        {
            string csv =
                Header + ",name,\r\n" +
                "1,apple,Food,64,0,fruit|food,4,0,苹果,\r\n";
            string path = WriteText("extra-columns.csv", csv, new UTF8Encoding(false), false);

            ConversionResult result = CsvConverter.ConvertFile(
                path, EncodingMode.Auto, "|", ExampleFormat());

            Check(result.RowCount == 1, "多余列不应影响转换");
            Check(result.IgnoredColumnCount == 2, "应统计两个未映射列（name 和空表头）");
            Check(result.Json == ExpectedAppleJson(), "未映射列不应进入 JSON");
        }

        private static void TestErrors()
        {
            ExpectError(
                "missing-tags.csv",
                "id,key,type,maxStacksize,maxDurability,heal,damage\r\n" +
                "1,apple,Food,64,0,4,0\r\n",
                "|",
                ExampleFormat(),
                "没有找到格式配置所需的列：tags",
                "缺少配置中的源列应报错");

            ExpectError(
                "duplicate-header.csv",
                Header + ",id\r\n" +
                "1,apple,Food,64,0,,4,0,2\r\n",
                "|",
                ExampleFormat(),
                "多个名为“id”的列",
                "同名 CSV 列应报错");

            ExpectError(
                "duplicate-id.csv",
                Header + "\r\n1,apple,Food,64,0,,4,0\r\n1,other,Food,64,0,,4,0\r\n",
                "|",
                ExampleFormat(),
                "字段 id 的值重复：1",
                "重复 id 应报错");

            ExpectError(
                "duplicate-key.csv",
                Header + "\r\n1,apple,Food,64,0,,4,0\r\n2,apple,Food,64,0,,4,0\r\n",
                "|",
                ExampleFormat(),
                "字段 key 的值重复：apple",
                "重复 key 应报错");

            ExpectError(
                "empty-key.csv",
                Header + "\r\n1,,Food,64,0,,4,0\r\n",
                "|",
                ExampleFormat(),
                "字段 key 不能为空",
                "空 key 应报错");

            ExpectError(
                "empty-type.csv",
                Header + "\r\n1,apple,,64,0,,4,0\r\n",
                "|",
                ExampleFormat(),
                "字段 type 不能为空",
                "空 type 应报错");

            ExpectError(
                "bad-int.csv",
                Header + "\r\n1,apple,Food,abc,0,,4,0\r\n",
                "|",
                ExampleFormat(),
                "字段 maxStacksize 必须是整数",
                "非整数 maxStacksize 应报错");

            ExpectError(
                "zero-stack.csv",
                Header + "\r\n1,apple,Food,0,0,,4,0\r\n",
                "|",
                ExampleFormat(),
                "字段 maxStacksize 的值 0 小于最小值 1",
                "maxStacksize 小于最小值应报错");

            ExpectError(
                "negative-durability.csv",
                Header + "\r\n1,apple,Food,64,-1,,4,0\r\n",
                "|",
                ExampleFormat(),
                "字段 maxDurability 的值 -1 小于最小值 0",
                "负耐久应报错");

            ExpectError(
                "bad-damage.csv",
                Header + "\r\n1,apple,Food,64,0,,4,abc\r\n",
                "|",
                ExampleFormat(),
                "字段 damage 必须是整数",
                "非整数 damage 应报错");

            ExpectError(
                "bad-columns.csv",
                Header + "\r\n1,apple\r\n",
                "|",
                ExampleFormat(),
                "第 2 行有 2 列，但表头有 8 列",
                "列数不一致应报错");

            ExpectError(
                "bad-quote.csv",
                Header + "\r\n1,apple,Food,64,0,\"未闭合,4,0\r\n",
                "|",
                ExampleFormat(),
                "引号没有闭合",
                "未闭合引号应报错");

            string empty = Path.Combine(_dir, "empty.csv");
            File.WriteAllBytes(empty, new byte[0]);
            Throws(empty, EncodingMode.Auto, "|", ExampleFormat(), "文件是空的", "空文件应报错");

            string gbkPath = WriteText("force.txt",
                Header + "\r\n1,apple,Food,64,0,中文标签,4,0\r\n",
                Encoding.GetEncoding(936), false);
            Throws(gbkPath, EncodingMode.Utf8, "|", ExampleFormat(),
                "不是有效的 UTF-8", "强制 UTF-8 读取 GBK 应报错");

            string goodPath = WriteText("valid.csv",
                Header + "\r\n1,apple,Food,64,0,,4,0\r\n",
                new UTF8Encoding(false), false);
            Throws(goodPath, EncodingMode.Auto, "", ExampleFormat(),
                "数组分隔符不能为空", "空数组分隔符应报错");
        }

        private static void TestCustomFormat()
        {
            string csv =
                "名字," + Header + "\r\n" +
                "苹果,1,apple,Food,64,0,fruit|food,4,0\r\n" +
                "铁镐,2,iron_pickaxe,Tool,1,250,tool,0,3\r\n";
            string path = WriteText("custom-format.csv", csv, new UTF8Encoding(false), false);

            FormatDefinition format = new FormatDefinition();
            format.Fields.Add(new FieldMapping("key", "itemKey", FieldTypes.String)
            {
                Required = true,
                Unique = true
            });
            format.Fields.Add(new FieldMapping("id", "id", FieldTypes.Int)
            {
                Required = true,
                Unique = true
            });
            format.Fields.Add(new FieldMapping("heal", "healAmount", FieldTypes.Int));
            format.Fields.Add(new FieldMapping("key", "物品标识", FieldTypes.String));

            ConversionResult result = CsvConverter.ConvertFile(path, EncodingMode.Auto, "|", format);

            Check(result.ColumnCount == 4, "自定义格式应输出 4 个字段");
            Check(result.RowCount == 2, "自定义格式行数错误");
            Check(result.IgnoredColumnCount == 6, "自定义格式的未映射列统计错误");
            Check(result.Json.Contains("\"itemKey\": \"apple\","), "自定义字段名未生效");
            Check(result.Json.Contains("\"healAmount\": 4"), "自定义字段映射未生效");
            Check(result.Json.Contains("\"物品标识\": \"apple\""), "中文 JSON 字段名未生效");
            Check(!result.Json.Contains("\"damage\""), "未配置的字段不应输出");
            Check(result.Json.IndexOf("\"itemKey\"", StringComparison.Ordinal) <
                  result.Json.IndexOf("\"id\"", StringComparison.Ordinal), "字段顺序应按配置排列");

            // 没有 Required 的 string 字段允许空值；同一源列可以映射成两个输出字段。
            string emptyCsv = "key,id\n,1\n";
            string emptyPath = WriteText("custom-empty.csv", emptyCsv, new UTF8Encoding(false), false);

            FormatDefinition optional = new FormatDefinition();
            optional.Fields.Add(new FieldMapping("key", "name", FieldTypes.String));
            optional.Fields.Add(new FieldMapping("id", "id", FieldTypes.Int));

            ConversionResult optionalResult = CsvConverter.ConvertFile(
                emptyPath, EncodingMode.Auto, "|", optional);
            Check(optionalResult.Json.Contains("\"name\": \"\","), "非必填的 string 字段应允许空串");
            Check(optionalResult.IgnoredColumnCount == 0, "自定义空值测试不应有忽略列");

            // Unique=false 时，同一个值可以出现多次。
            string dupCsv = "id\n1\n1\n";
            string dupPath = WriteText("custom-not-unique.csv", dupCsv, new UTF8Encoding(false), false);
            FormatDefinition notUnique = new FormatDefinition();
            notUnique.Fields.Add(new FieldMapping("id", "id", FieldTypes.Int));
            ConversionResult dupResult = CsvConverter.ConvertFile(
                dupPath, EncodingMode.Auto, "|", notUnique);
            Check(dupResult.RowCount == 2, "未设置 Unique 时应允许重复值");
        }

        private static void TestFieldTypes()
        {
            string csv =
                "id,title,price,ratio,enabled,tags\r\n" +
                "1,\" Hello \",2.5,0.25,true,\" a | b | a \"\r\n" +
                "2,World,10,1,0,\r\n" +
                "3,Third,0.75,2,TRUE,c\r\n";
            string path = WriteText("field-types.csv", csv, new UTF8Encoding(false), false);

            FormatDefinition format = new FormatDefinition();
            format.Fields.Add(new FieldMapping("id", "id", FieldTypes.Int) { Required = true, Unique = true });
            format.Fields.Add(new FieldMapping("title", "title", FieldTypes.String) { Required = true });
            format.Fields.Add(new FieldMapping("price", "price", FieldTypes.Float) { HasMinimum = true, Minimum = 0.6 });
            format.Fields.Add(new FieldMapping("ratio", "ratio", FieldTypes.Float));
            format.Fields.Add(new FieldMapping("enabled", "enabled", FieldTypes.Bool));
            format.Fields.Add(new FieldMapping("tags", "tags", FieldTypes.StringArray));

            ConversionResult result = CsvConverter.ConvertFile(path, EncodingMode.Auto, "|", format);

            Check(result.RowCount == 3, "类型测试行数错误");
            Check(result.Json.Contains("\"id\": 1,"), "int 转换错误");
            Check(result.Json.Contains("\"title\": \" Hello \","), "string 应保留原始文本");
            Check(result.Json.Contains("\"price\": 2.5,"), "float 转换错误");
            Check(result.Json.Contains("\"ratio\": 0.25,"), "float 第二列转换错误");
            Check(result.Json.Contains("\"enabled\": true,"), "bool true 转换错误");
            Check(result.Json.Contains("\"enabled\": false,"), "bool false 转换错误");
            Check(result.Json.Contains("\"enabled\": true"), "bool 大小写不敏感转换错误");
            Check(result.Json.Contains("\"tags\": [\"a\", \"b\"]"), "string[] 去重/清理错误");
            Check(result.Json.Contains("\"tags\": []"), "空 string[] 转换错误");

            // float 小于最小值应报错。
            FormatDefinition strict = new FormatDefinition();
            strict.Fields.Add(new FieldMapping("price", "price", FieldTypes.Float)
            {
                HasMinimum = true,
                Minimum = 0.6
            });
            string smallCsv = "price\n0.5\n";
            string smallPath = WriteText("small-float.csv", smallCsv, new UTF8Encoding(false), false);
            Throws(smallPath, EncodingMode.Auto, "|", strict,
                "字段 price 的值 0.5 小于最小值 0.6", "float 最小值校验应报错");

            // bool/float 类型错误。
            string badBoolPath = WriteText("bad-bool.csv", "enabled\nyes\n", new UTF8Encoding(false), false);
            FormatDefinition boolFormat = new FormatDefinition();
            boolFormat.Fields.Add(new FieldMapping("enabled", "enabled", FieldTypes.Bool));
            Throws(badBoolPath, EncodingMode.Auto, "|", boolFormat,
                "字段 enabled 必须是 true/false", "非法 bool 应报错");

            string badFloatPath = WriteText("bad-float.csv", "price\nabc\n", new UTF8Encoding(false), false);
            FormatDefinition floatFormat = new FormatDefinition();
            floatFormat.Fields.Add(new FieldMapping("price", "price", FieldTypes.Float));
            Throws(badFloatPath, EncodingMode.Auto, "|", floatFormat,
                "字段 price 必须是数字", "非法 float 应报错");

            // Required 的 string 字段不能为空。
            FormatDefinition required = new FormatDefinition();
            required.Fields.Add(new FieldMapping("title", "title", FieldTypes.String) { Required = true });
            string requiredCsv = "title,id\n,1\n";
            string requiredCsvPath = WriteText("required-string2.csv", requiredCsv, new UTF8Encoding(false), false);
            Throws(requiredCsvPath, EncodingMode.Auto, "|", required,
                "字段 title 不能为空", "必填 string 为空应报错");
        }

        private static void TestCustomValidatorsAndErrors()
        {
            ExpectError(
                "custom-required.csv",
                "name,id\r\n,1\r\n",
                "|",
                new FormatDefinition
                {
                    Fields = new List<FieldMapping>
                    {
                        new FieldMapping("name", "name", FieldTypes.String) { Required = true },
                        new FieldMapping("id", "id", FieldTypes.Int)
                    }
                },
                "字段 name 不能为空",
                "自定义必填字段应报错");

            ExpectError(
                "custom-min.csv",
                "minValue\r\n-1\r\n",
                "|",
                new FormatDefinition
                {
                    Fields = new List<FieldMapping>
                    {
                        new FieldMapping("minValue", "minValue", FieldTypes.Int)
                        {
                            HasMinimum = true,
                            Minimum = 0
                        }
                    }
                },
                "字段 minValue 的值 -1 小于最小值 0",
                "自定义最小值应报错");

            FormatDefinition badType = new FormatDefinition();
            badType.Fields.Add(new FieldMapping("x", "x", "datetime"));
            string path = WriteText("bad-type.csv", "x\n1\n", new UTF8Encoding(false), false);
            Throws(path, EncodingMode.Auto, "|", badType, "未知类型", "未知字段类型应报错");

            FormatDefinition minOnString = new FormatDefinition();
            minOnString.Fields.Add(new FieldMapping("x", "x", FieldTypes.String)
            {
                HasMinimum = true,
                Minimum = 1
            });
            Throws(path, EncodingMode.Auto, "|", minOnString,
                "只有 int 或 float 类型可以设置最小值", "string 上设置最小值应报错");
        }

        private static void TestFormatConfigValidation()
        {
            FormatDefinition empty = new FormatDefinition();
            Check(empty.Validate().Contains("至少需要配置一个输出字段"), "空配置应校验失败");

            FormatDefinition duplicate = new FormatDefinition();
            duplicate.Fields.Add(new FieldMapping("a", "x", FieldTypes.String));
            duplicate.Fields.Add(new FieldMapping("b", "X", FieldTypes.Int));
            Check(duplicate.Validate().Contains("JSON 字段名重复"), "重复目标字段应校验失败");

            FormatDefinition emptySource = new FormatDefinition();
            emptySource.Fields.Add(new FieldMapping(" ", "x", FieldTypes.String));
            Check(emptySource.Validate().Contains("CSV 列名不能为空"), "空源列名应校验失败");

            FormatDefinition emptyTarget = new FormatDefinition();
            emptyTarget.Fields.Add(new FieldMapping("a", "", FieldTypes.String));
            Check(emptyTarget.Validate().Contains("JSON 字段名不能为空"), "空目标字段名应校验失败");

            FormatDefinition badMinimum = new FormatDefinition();
            badMinimum.Fields.Add(new FieldMapping("a", "a", FieldTypes.Float)
            {
                HasMinimum = true,
                Minimum = double.NaN
            });
            Check(badMinimum.Validate().Contains("最小值不是有效数字"), "NaN 最小值应校验失败");

            FormatDefinition unknown = new FormatDefinition();
            unknown.Fields.Add(new FieldMapping("a", "a", "date"));
            Check(unknown.Validate().Contains("未知类型"), "未知类型应校验失败");
        }

        private static void TestFormatConfigStore()
        {
            string storeDir = Path.Combine(_dir, "config-store");
            Directory.CreateDirectory(storeDir);

            string path = Path.Combine(storeDir, "format.json");
            FormatDefinitionStore.Save(path, ExampleFormat());
            Check(File.Exists(path), "保存后应存在 format.json");

            FormatDefinition loaded = FormatDefinitionStore.Load(path);
            Check(loaded.Fields.Count == 8, "读取后的字段数错误");
            Check(loaded.Fields[3].HasMinimum && loaded.Fields[3].Minimum == 1, "最小值未持久化");
            Check(loaded.Fields[0].Unique && loaded.Fields[1].Unique, "唯一标记未持久化");
            Check(loaded.Fields[5].Type == FieldTypes.StringArray, "string[] 类型未持久化");

            FormatDefinition custom = new FormatDefinition();
            custom.Fields.Add(new FieldMapping("key", "物品标识", FieldTypes.String) { Required = true, Unique = true });
            custom.Fields.Add(new FieldMapping("price", "price", FieldTypes.Float) { HasMinimum = true, Minimum = 0.25 });

            string customPath = Path.Combine(storeDir, "custom-format.json");
            FormatDefinitionStore.Save(customPath, custom);
            FormatDefinition customLoaded = FormatDefinitionStore.Load(customPath);

            Check(customLoaded.Fields.Count == 2, "自定义配置字段数错误");
            Check(customLoaded.Fields[0].Target == "物品标识", "中文目标字段未持久化");
            Check(customLoaded.Fields[0].Required && customLoaded.Fields[0].Unique, "自定义校验标记未持久化");
            Check(customLoaded.Fields[1].HasMinimum && customLoaded.Fields[1].Minimum == 0.25, "自定义最小值未持久化");

            FormatDefinition missing = FormatDefinitionStore.Load(Path.Combine(storeDir, "missing.json"));
            Check(missing.Fields != null && missing.Fields.Count == 0, "没有配置文件时应返回空格式，而不是自动填字段");

            string invalidPath = Path.Combine(storeDir, "invalid.json");
            File.WriteAllText(invalidPath, "{}", new UTF8Encoding(false));
            try
            {
                FormatDefinitionStore.Load(invalidPath);
                throw new Exception("空配置对象应导致加载失败");
            }
            catch (InvalidDataException ex)
            {
                Check(ex.Message.Contains("配置无效"), "无效配置的提示不正确：" + ex.Message);
            }

            string malformedPath = Path.Combine(storeDir, "malformed.json");
            File.WriteAllText(malformedPath, "not json", new UTF8Encoding(false));
            try
            {
                FormatDefinitionStore.Load(malformedPath);
                throw new Exception("非法 JSON 应导致加载失败");
            }
            catch (InvalidDataException ex)
            {
                Check(ex.Message.Contains("不是有效的格式配置文件"), "非法 JSON 的提示不正确：" + ex.Message);
            }
        }

        private static void TestReadHeaderNames()
        {
            string path = WriteText("headers.csv", " 名字 ," + Header + "\r\n", new UTF8Encoding(false), false);
            List<string> headers = CsvConverter.ReadHeaderNames(path, EncodingMode.Auto);

            Check(headers.Count == 9, "ReadHeaderNames 数量错误");
            Check(headers[0] == "名字", "ReadHeaderNames 应去掉表头空格");
            Check(headers[1] == "id" && headers[8] == "damage", "ReadHeaderNames 列顺序错误");
        }

        private static void TestHeaderOnly()
        {
            string path = WriteText("header-only.csv", Header + "\r\n", new UTF8Encoding(false), false);
            ConversionResult result = CsvConverter.ConvertFile(
                path, EncodingMode.Auto, "|", ExampleFormat());

            Check(result.RowCount == 0, "只有表头时行数应为 0");
            Check(result.ColumnCount == 8, "只有表头时字段数应为 8");
            Check(result.Json == "[]\n", "只有表头时应输出空数组");

            string namedPath = WriteText("header-name-only.csv",
                "名字," + Header + "\r\n", new UTF8Encoding(false), false);
            ConversionResult namedResult = CsvConverter.ConvertFile(
                namedPath, EncodingMode.Auto, "|", ExampleFormat());
            Check(namedResult.IgnoredColumnCount == 1, "带名字列的空表应忽略 1 列");
            Check(namedResult.RowCount == 0, "带名字列的空表行数应为 0");
            Check(namedResult.Json == "[]\n", "带名字列的空表应输出空数组");
        }

        private static void TestLargeTable()
        {
            StringBuilder csv = new StringBuilder();
            csv.Append("名字,").Append(Header).Append('\n');

            for (int i = 1; i <= 5000; i++)
            {
                csv.Append("物品").Append(i)
                    .Append(',').Append(i)
                    .Append(",item").Append(i)
                    .Append(",Material,64,0,stackable|item,0,").Append(i)
                    .Append('\n');
            }

            string path = WriteText("large.csv", csv.ToString(), new UTF8Encoding(false), false);
            ConversionResult result = CsvConverter.ConvertFile(
                path, EncodingMode.Auto, "|", ExampleFormat());

            Check(result.RowCount == 5000, "大型表应有 5000 行");
            Check(result.IgnoredColumnCount == 1, "大型表应忽略名字列");
            Check(result.Json.Contains("\"key\": \"item5000\","), "大型表末行 key 错误");
            Check(result.Json.Contains("\"tags\": [\"stackable\", \"item\"],"), "大型表 tags 错误");
            Check(result.Json.Contains("\"damage\": 5000"), "大型表末行 damage 错误");
        }

        private static string WriteText(string name, string content, Encoding encoding, bool withPreamble)
        {
            string path = Path.Combine(_dir, name);
            byte[] body = encoding.GetBytes(content);

            if (!withPreamble)
            {
                File.WriteAllBytes(path, body);
                return path;
            }

            byte[] preamble = encoding.GetPreamble();
            if (preamble == null || preamble.Length == 0)
                preamble = new byte[] { 0xEF, 0xBB, 0xBF };

            byte[] all = new byte[preamble.Length + body.Length];
            Buffer.BlockCopy(preamble, 0, all, 0, preamble.Length);
            Buffer.BlockCopy(body, 0, all, preamble.Length, body.Length);
            File.WriteAllBytes(path, all);
            return path;
        }

        private static void ExpectError(
            string name,
            string csv,
            string separator,
            FormatDefinition format,
            string expected,
            string message)
        {
            _fileSequence++;
            string path = WriteText("err-" + _fileSequence.ToString() + "-" + name, csv,
                new UTF8Encoding(false), false);
            Throws(path, EncodingMode.Auto, separator, format, expected, message);
        }

        private static void Throws(
            string path,
            EncodingMode mode,
            string separator,
            FormatDefinition format,
            string expected,
            string message)
        {
            try
            {
                CsvConverter.ConvertFile(path, mode, separator, format);
            }
            catch (ConversionException ex)
            {
                Check(ex.Message.Contains(expected),
                    message + "（实际消息：" + ex.Message.Replace("\n", " | ") + "）");
                return;
            }

            throw new Exception(message + "：没有抛出 ConversionException");
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new Exception(message);
            _passed++;
        }
    }
}
