using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using CsvJsonGui;

namespace CsvJsonGuiTests
{
    /// <summary>
    /// 宿主层测试：会话状态、本地服务接口、关掉界面后自动退出。
    /// 转换规则本身在 ConverterTests 里，这里只验证把它们接到界面上之后的行为。
    /// </summary>
    internal static class HostTests
    {
        private static int _passed;
        private static string _dir;

        public static int Run(string dir)
        {
            _dir = Path.Combine(dir, "host");
            Directory.CreateDirectory(_dir);
            _passed = 0;

            TestSession();
            TestServerApi();
            TestLiveConnectionExit();
            TestLiveConnectionKeepsServerAliveWhenAutoExitDisabled();

            return _passed;
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new Exception(message);

            _passed++;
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

        private static string ExampleCsvPath()
        {
            string path = Path.Combine(_dir, "items.csv");
            File.WriteAllText(path,
                "名字,id,key,type,maxStacksize,maxDurability,tags,heal,damage\r\n" +
                "苹果,1,apple,Food,64,0,fruit|food,4,0\r\n" +
                "铁镐,2,iron_pickaxe,Tool,1,250,tool|pickaxe|tool,0,3\r\n" +
                "石头,3,stone,Block,64,0,\"建筑 | 石头\",0,0\r\n" +
                "木棍,4,stick,Material,64,0,,0,1\r\n",
                new UTF8Encoding(false));
            return path;
        }

        private static string FormatJson()
        {
            return JsonSerializer.Serialize(
                ExampleFormat(),
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        }

        private static string Json(string value)
        {
            return JsonSerializer.Serialize(value);
        }

        private static int FreePort()
        {
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();

            try
            {
                return ((IPEndPoint)probe.LocalEndpoint).Port;
            }
            finally
            {
                probe.Stop();
            }
        }

        private static string Post(HttpClient client, string url, string json)
        {
            using (HttpResponseMessage response = client.PostAsync(
                url,
                new StringContent(json, Encoding.UTF8, "application/json")).Result)
            {
                return response.Content.ReadAsStringAsync().Result;
            }
        }

        private static void TestSession()
        {
            string configPath = Path.Combine(_dir, "session-format.json");
            if (File.Exists(configPath))
                File.Delete(configPath);

            AppSession session = new AppSession(configPath);
            session.Start(null);

            using (JsonDocument snapshot = JsonDocument.Parse(JsonSerializer.Serialize(session.Snapshot())))
            {
                JsonElement root = snapshot.RootElement;
                Check(root.GetProperty("format").GetProperty("Fields").GetArrayLength() == 0,
                    "没有配置文件时不应带任何字段");
                Check(root.GetProperty("csv").ValueKind == JsonValueKind.Null, "启动时不应有 CSV");
                Check(root.GetProperty("formatError").ValueKind == JsonValueKind.Null, "没有配置文件时不应报错");
                Check(root.GetProperty("previewLimit").GetInt32() == AppSession.MaxPreviewCharacters,
                    "预览上限应与常量一致");
            }

            string csvPath = ExampleCsvPath();
            session.OpenCsv(csvPath);

            ConversionResult result = session.Convert(ExampleFormat(), "auto", "|");
            Check(result.RowCount == 4, "会话转换应得到 4 行");
            Check(result.IgnoredColumnCount == 1, "会话转换应忽略 1 列");

            List<string> headers = session.ReadHeaders("auto");
            Check(headers.Count == 9 && headers[0] == "名字", "会话应读到 9 个表头");

            string warning = session.SaveFormat(ExampleFormat());
            Check(warning == null, "保存格式不应返回警告");
            Check(File.Exists(configPath), "保存格式应写入配置文件");

            FormatDefinition bad = new FormatDefinition();
            bad.Fields.Add(new FieldMapping("a", "a", "nope"));

            bool rejected = false;
            try
            {
                session.SaveFormat(bad);
            }
            catch (InvalidOperationException)
            {
                rejected = true;
            }

            Check(rejected, "非法格式应拒绝保存");

            string exportedFormat = Path.Combine(_dir, "exported-format.json");
            session.ExportFormat(exportedFormat, ExampleFormat());
            Check(File.Exists(exportedFormat), "导出格式应写出文件");
            Check(session.ImportFormat(exportedFormat).Fields.Count == 8, "导入格式应读到 8 个字段");

            string jsonPath = Path.Combine(_dir, "items.json");
            ConversionResult exported = session.ExportJson(jsonPath, ExampleFormat(), "auto", "|");
            Check(File.Exists(jsonPath), "导出 JSON 应写出文件");
            Check(exported.RowCount == 4, "导出应转换 4 行");
            Check(session.LastOutputPath == jsonPath, "导出后应记录输出路径");

            rejected = false;
            try
            {
                session.ExportJson(csvPath, ExampleFormat(), "auto", "|");
            }
            catch (InvalidOperationException)
            {
                rejected = true;
            }

            Check(rejected, "导出不应覆盖原始 CSV");

            session.CloseCsv();

            using (JsonDocument snapshot = JsonDocument.Parse(JsonSerializer.Serialize(session.Snapshot())))
            {
                Check(snapshot.RootElement.GetProperty("csv").ValueKind == JsonValueKind.Null,
                    "关闭 CSV 后快照应为空");
            }

            session.Dispose();
        }

        private static void TestServerApi()
        {
            string configPath = Path.Combine(_dir, "server-format.json");
            if (File.Exists(configPath))
                File.Delete(configPath);

            AppSession session = new AppSession(configPath);
            session.Start(null);

            int port = FreePort();
            LocalServer server = new LocalServer(session, port, false);
            server.Start();

            string baseUrl = "http://127.0.0.1:" + port.ToString();

            using (HttpClient anonymous = new HttpClient())
            {
                using (HttpResponseMessage response = anonymous.GetAsync(baseUrl + "/api/state").Result)
                {
                    Check((int)response.StatusCode == 401, "无令牌访问接口应返回 401");
                }

                using (HttpResponseMessage response = anonymous.GetAsync(baseUrl + "/").Result)
                {
                    Check((int)response.StatusCode == 403, "无令牌打开界面应返回 403");
                }

                using (HttpResponseMessage response = anonymous.GetAsync(baseUrl + "/?t=" + server.Token).Result)
                {
                    Check(response.IsSuccessStatusCode, "带令牌应能拿到界面");
                    Check(response.Content.ReadAsStringAsync().Result.Contains("字段映射"),
                        "界面应包含字段映射面板");
                }

                using (HttpResponseMessage response = anonymous.GetAsync(baseUrl + "/app.css").Result)
                {
                    Check(response.IsSuccessStatusCode, "样式应能拿到");
                }
            }

            HttpClient client = new HttpClient();
            client.DefaultRequestHeaders.Add("X-Csv-Token", server.Token);

            string csvPath = ExampleCsvPath();

            Check(Post(client, baseUrl + "/api/csv/open", "{\"path\":" + Json(csvPath) + "}").Contains("\"ok\":true"),
                "打开 CSV 应成功");

            string converted = Post(
                client,
                baseUrl + "/api/convert",
                "{\"format\":" + FormatJson() + ",\"encoding\":\"auto\",\"separator\":\"|\"}");

            Check(converted.Contains("\"rowCount\":4"), "转换应返回 4 行");
            Check(converted.Contains("apple"), "转换结果应包含数据");

            string empty = Post(
                client,
                baseUrl + "/api/convert",
                "{\"format\":{\"version\":1,\"fields\":[]},\"encoding\":\"auto\",\"separator\":\"|\"}");

            Check(empty.Contains("\"ok\":false"), "空格式转换应返回 ok:false");

            string listing = client.GetStringAsync(
                baseUrl + "/api/fs/list?path=" + Uri.EscapeDataString(_dir) + "&all=0&ext=csv").Result;
            Check(listing.Contains("items.csv"), "列目录应包含 items.csv");

            using (HttpResponseMessage upload = client.PostAsync(
                baseUrl + "/api/csv/upload?name=" + Uri.EscapeDataString("dropped.csv"),
                new ByteArrayContent(File.ReadAllBytes(csvPath))).Result)
            {
                string body = upload.Content.ReadAsStringAsync().Result;
                Check(body.Contains("dropped.csv"), "上传应记录原始文件名");
                Check(body.Contains("\"temporary\":true"), "上传应标记为临时副本");
            }

            Post(client, baseUrl + "/api/quit", "{}");

            Thread worker = new Thread(server.WaitForShutdown);
            worker.Start();
            Check(worker.Join(5000), "调用退出后服务应在 5 秒内关闭");

            client.Dispose();
            session.Dispose();
        }

        private static void TestLiveConnectionExit()
        {
            AppSession session = new AppSession(Path.Combine(_dir, "live-format.json"));
            session.Start(null);

            int port = FreePort();
            LocalServer server = new LocalServer(session, port, false);
            server.IdleGraceMilliseconds = 300;
            server.LivePingMilliseconds = 100;
            server.Start();

            string url = "http://127.0.0.1:" + port.ToString() + "/api/live?t=" + server.Token;

            HttpClient client = new HttpClient();
            HttpResponseMessage response = client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).Result;
            Check(response.IsSuccessStatusCode, "长连接应建立成功");

            Stream stream = response.Content.ReadAsStreamAsync().Result;
            byte[] buffer = new byte[64];
            int read = stream.Read(buffer, 0, buffer.Length);
            Check(Encoding.UTF8.GetString(buffer, 0, read).Contains("hello"), "长连接应先收到 hello 事件");

            // 相当于关掉浏览器标签页。
            stream.Dispose();
            response.Dispose();
            client.Dispose();

            Thread worker = new Thread(server.WaitForShutdown);
            worker.Start();
            Check(worker.Join(8000), "长连接断开后服务应自动退出");

            session.Dispose();
        }

        /// <summary>窗口模式下关掉了“断开即退出”：界面刷新/断开不能把服务带走。</summary>
        private static void TestLiveConnectionKeepsServerAliveWhenAutoExitDisabled()
        {
            AppSession session = new AppSession(Path.Combine(_dir, "live-stay-format.json"));
            session.Start(null);

            int port = FreePort();
            LocalServer server = new LocalServer(session, port, false);
            server.IdleGraceMilliseconds = 200;
            server.LivePingMilliseconds = 100;
            server.ExitWhenClientsDisconnect = false;
            server.Start();

            string baseUrl = "http://127.0.0.1:" + port.ToString();

            HttpClient client = new HttpClient();
            client.DefaultRequestHeaders.Add("X-Csv-Token", server.Token);

            HttpResponseMessage response = client.GetAsync(
                baseUrl + "/api/live?t=" + server.Token,
                HttpCompletionOption.ResponseHeadersRead).Result;

            Stream stream = response.Content.ReadAsStreamAsync().Result;
            byte[] buffer = new byte[64];
            int read = stream.Read(buffer, 0, buffer.Length);
            Check(read > 0, "长连接应收到数据");

            stream.Dispose();
            response.Dispose();

            Thread.Sleep(900);

            using (HttpResponseMessage state = client.GetAsync(baseUrl + "/api/state").Result)
            {
                Check(state.IsSuccessStatusCode, "界面断开后服务不应退出（窗口模式）");
            }

            Post(client, baseUrl + "/api/quit", "{}");

            Thread worker = new Thread(server.WaitForShutdown);
            worker.Start();
            Check(worker.Join(5000), "退出请求后服务应关闭");

            client.Dispose();
            session.Dispose();
        }
    }
}
