# HANDOVER — CSV → JSON 转换器

最后更新：2026-12-25
当前版本：3.0.0.0（本轮没有升版本号；正式发布前可以考虑升 4.0）
分支：`main`

## 先看这里（60 秒）

- **这是什么**：Windows 桌面小工具（.NET 10 / WPF + WebView2），把 CSV 转成 JSON。字段映射、类型、必填/唯一/最小值都在界面里配置，全部本机处理。
- **现在的样子**：程序自己的窗口（黑色铭牌标题栏 + 内嵌网页界面），关窗口即退出。界面本体在 `ui/`，本地服务在 `LocalServer.cs`。
- **没有内置默认格式**：没有 `format.json` 时界面显示“尚未配置输出格式”，不会自动套用任何字段。`examples/format.itemdefinition.json` 只是示例，通过“导入格式…”显式使用。**不要替用户创建 `format.json`。**
- **三条红线**：
  1. 没有 `format.json` 时要保持未配置状态，不回退到内置格式；
  2. 改 `ui/` 下的文件名要同步 `CsvJsonConverter.csproj` 与 `tests/ConverterTests.csproj` 的 `EmbeddedResource`（`LogicalName` 必须保持 `ui.index.html` / `ui.app.css` / `ui.app.js` / `assets.app.png`）；
  3. 单文件发布必须带 `IncludeNativeLibrariesForSelfExtract=true`，否则 WebView2 的 `WebView2Loader.dll` 会丢在 exe 外面。
- **已在本机 Windows 上验证过**：`dotnet build` 成功，162 项测试通过；窗口能打开、WebView2 页面能加载、`/api/state` 有响应、`/api/quit` 能关闭窗口。详见“验证记录”。
- **还需要一个普通桌面会话复核**：本机自动化环境无法让 WebView2 在 `C:` 盘的用户目录里创建 profile（最小探针也复现）；用 `CSVTOJSON_WEBVIEW2_DATA` 指向可写目录后窗口正常。默认的 `%LOCALAPPDATA%\CsvToJson\WebView2` 路径请在普通桌面双击场景再确认一次。

## 这次发生了什么

### 2026-12-25：窗口化 + 界面打磨

1. **WPF + WebView2 壳**：`net10.0-windows` + `UseWPF` + `Microsoft.Web.WebView2` 1.0.4443.33。
   - `MainWindow.xaml(.cs)`：自绘标题栏（WindowChrome，40px，黑色铭牌 + 最小化/最大化/关闭，关闭按钮悬停变红）+ 铺满的 `WebView2`。
   - WebView2 用户数据默认放在 `%LOCALAPPDATA%\CsvToJson\WebView2`，不往程序目录（桌面）写东西。可用环境变量 `CSVTOJSON_WEBVIEW2_DATA` 覆盖（自动化测试 / 隔离运行时用）。
   - 页面通过 `?shell=window` 得知自己在窗口里，`body.shell-window` 隐藏页内的黑色铭牌，避免标题重复。
   - 关窗口 → `server.Shutdown()`；界面里点“退出” → 服务停止 → 窗口关闭。
   - 窗口模式把 `LocalServer.ExitWhenClientsDisconnect` 设为 `false`，退出以窗口关闭为准；否则刷新页面可能把程序带走。
   - WebView2 初始化失败会弹系统消息框并自动关闭窗口（stdout/stderr 会输出异常栈）；WebView2 运行时缺失时自动改用系统默认浏览器。
   - 保留 `--browser`（系统浏览器）和 `--no-browser`（只起服务，给自动化用）模式。
2. **界面打磨**（`ui/app.css`、`ui/app.js`）：
   - 映射表静止时不再摆满白色输入框，悬停 / 选中 / 聚焦时才出现边框；校验失败仍是红色边框。
   - 行尾删除按钮只在该行悬停 / 选中时出现；左栏底部只列“还没用到的列”。
   - 工具栏“编码 / 数组分隔符”组左侧加细竖线；滚动条改成细的方形样式，选区用警示黄。
   - 新增“表格”视图、内置文件选择器、分组、拖动排序等交互。
3. **发布**：`build.ps1` 生成 `bin\publish\CsvToJson.exe`。
4. **验证**：编译成功；162 项测试通过；win-x64 单文件发布成功；上一轮还用无头 Chromium 跑了 38 项真实界面验收（覆盖未配置启动、导入格式、转换、表格、排序、导出、拖放上传、快捷键、窄屏等）。本次补上了 Windows 窗口实测，详见“验证记录”。

### 2026-12-24：前端从 WPF 重写为“本地 HTTP 服务 + 内嵌网页”

1. 前端从纯 WPF 控件改为“本机 HTTP 服务 + 内嵌网页”，视觉是“机台面板”（浅灰机身、黑色铭牌、单一警示黄、DIN 系窄体标签、等宽数据、细线分栏、零圆角零阴影、映射用“端子 + 导线”）。
2. 删掉纯 WPF 的界面文件，更新 csproj / README / build.ps1 / docs 截图 / 测试工程。
3. 核心转换三个文件（`CsvConverter.cs`、`FormatDefinition.cs`、`FormatDefinitionStore.cs`）保持原有转换规则，只改了一句错误提示文案。

### 上传前的 Windows 适配修复（本轮）

- **`LocalServer.cs` 从 `HttpListener` 换成 `TcpListener`**。在 Windows 11 的普通（非管理员）用户下，`HttpListener.Start()` 会因 URL ACL 直接失败（重试 `Prefixes.Clear()` 还会触发 ObjectDisposedException）。`TcpListener` 绑定 127.0.0.1 不需要任何系统配置。
  - 现在自己实现了一个最小的 HTTP/1.1 服务端：每条连接一个请求，回 `Connection: close` + `Content-Length`；支持 `Content-Length` 与 `Transfer-Encoding: chunked` 请求体、`Expect: 100-continue`；SSE `/api/live` 保持长连接。
  - 接口、令牌、Host 校验、大小限制、退出逻辑不变。
- **`run-tests.ps1`** 在运行测试前把 `TEMP`/`TMP` 指到 `.test-output\<guid>`，避免受限环境不能写系统 Temp 时，拖放上传测试（`AppSession.UseUploadedCsv`）失败；测试后清理。
- **`MainWindow.xaml.cs`** 新增 `CSVTOJSON_WEBVIEW2_DATA` 覆盖 WebView2 userDataFolder（仅测试/隔离用；默认路径不变），并在 WebView2 初始化异常时写 stderr。
- **`docs/` 四张截图**已换成真实 Windows 窗口截图（`C:\Temp\csv-json-demo` 这个中性路径作为示例；不再使用 `/tmp` 的模拟截图）。

## 现在的架构

```text
程序进程（WPF 窗口）
 ├─ MainWindow            自绘铭牌标题栏 + WebView2
 ├─ LocalServer           TcpListener 只监听 127.0.0.1:<端口>，带一次性令牌
 │    └─ 路由 /api/* → AppSession → CsvConverter / FormatDefinitionStore
 └─ WebView2 ──http──▶ http://127.0.0.1:<端口>/?t=<令牌>&shell=window
                       （页面 = ui/index.html + app.css + app.js，嵌入在 exe 里）
```

- 界面不直接碰文件系统：选文件、转换、保存格式、导出、列目录全走 `/api/*`。
- 浏览器模式、`--no-browser`（自动化）共用同一套服务和页面。

## 现在的状态

- `bin\publish\CsvToJson.exe` 是构建产物（不纳入版本控制）；`build.ps1` 可以重新生成。
- 仓库不附带 `format.json`；首次启动是“尚未配置输出格式”状态。
- 文档截图是真实 Windows 窗口（本机缩放 150%，1920×1290）。
- 远端 `origin` = https://github.com/FrozenLake07/csv-to-json-converter ，`main` 已推送（该仓库使用 SHA-256 对象格式）；`v3.0.0` tag / GitHub Release 已发布，Release 附件含 `CsvToJson.exe`（框架依赖）和 `CsvToJson-self-contained.exe`（自包含）。
- 版本仍是 3.0.0.0；界面上的版本号来自 `AppInfo.Version`（取程序集 Major.Minor），所以改 csproj 会一起变。

## 关键行为（改代码时注意）

### 窗口（`MainWindow.xaml.cs`）

- `WindowStyle="None"` + `WindowChrome`：`CaptionHeight=40`、`ResizeBorderThickness=6`；三个按钮靠 `WindowChrome.IsHitTestVisibleInChrome="True"` 才能点到。
- 最大化时把最大化图标的 `Data` 换成“还原”几何图形（`Window_StateChanged`）。
- WebView2 在窗口 `Loaded` 后初始化：`CoreWebView2Environment.CreateAsync(null, dataFolder)` → `EnsureCoreWebView2Async(environment)` → `Navigate(_url)`。
- `dataFolder` 默认为 `%LOCALAPPDATA%\CsvToJson\WebView2`；`CSVTOJSON_WEBVIEW2_DATA` 非空时覆盖。
- `_server.WaitForShutdown()` 在后台线程等，服务一停就 `Dispatcher.BeginInvoke(Close)` —— 界面里的“退出”因此能关窗口。
- `Closed` 里调 `server.Shutdown()`。
- 初始尺寸取工作区减去 48，再和 1280×860 取小；`MinWidth/MinHeight` 也会被工作区裁剪。
- `Web.DefaultBackgroundColor` 设成机身色 `#E3E3DE`，加载前不闪白。

### 程序入口（`Program.cs`）

- 模式判定：默认窗口；`--browser` → 系统浏览器；`--no-browser` → 只起服务。
- 开窗口前用 `CoreWebView2Environment.GetAvailableBrowserVersionString()` 检查 WebView2 运行时，没有就弹提示并退回浏览器模式。
- 窗口模式的 URL 多带一个 `shell=window`。
- 启动时打印界面地址（含临时令牌）和运行模式到标准输出；用 `--no-browser` 自动化时可直接读取。

### 服务层（`LocalServer.cs`）

- `TcpListener` 绑定 `IPAddress.Loopback`：默认端口 8731，被占用时顺延 20 个，再不行用随机空闲端口。
- 每条 TCP 连接只处理一个 HTTP 请求：普通响应带 `Content-Length` + `Connection: close`；SSE 的 `text/event-stream` 是不带 Content-Length 的长连接响应，由服务端持续写入。
- 每次启动生成 24 字节随机令牌（hex）。所有 `/api/*` 都要带令牌：请求头 `X-Csv-Token` 或查询串 `t=`（`EventSource` 只能走后者）；比较用 `CryptographicOperations.FixedTimeEquals`。
- `/` 和 `/index.html` 也要令牌，否则 403；`/app.css`、`/app.js`、`/favicon.png` 不要令牌（不含数据）。
- 校验 `Host` 头必须是 `127.0.0.1:<port>` 或 `localhost:<port>`（防 DNS rebinding）；不发 CORS 头。
- `ExitWhenClientsDisconnect`（默认 `true`）：界面用 `EventSource` 连 `/api/live`，服务端每 2 秒 ping，断开后等 `IdleGraceMilliseconds`（默认 8000）没有重连就退出。**窗口模式把它设成 `false`。**
- 看门狗（`expectClient=true` 时，90 秒没有界面连上就退出）只在浏览器模式启用。
- 上传：`POST /api/csv/upload?name=<encodeURIComponent(文件名)>`，请求体是原始字节，上限 256 MB；JSON 请求体上限 8 MB。
- 预期内的失败 → HTTP 200 + `{"ok":false,"error":"..."}`；协议错误才用 401/403/404/405/400/500。
- 协议细节：请求行和头最多 100 个 / 每行 8 KB；`Content-Length` 与 `chunked` 都支持；不支持的 `Transfer-Encoding` 不会自动当普通请求体处理。

### 会话层（`AppSession.cs`）

- 配置路径可注入（构造函数参数），默认 exe 同目录 `format.json`；测试用注入路径，不往程序目录写。
- `LoadFormatFromDisk()`：文件不存在 → 空格式；无效 → 记下原因并以未配置状态启动，**不回退**到内置格式。
- `SaveFormat()`：克隆 + `Normalize()` + `Validate()` 后再写；写盘失败（目录只读）时仍然应用到当前会话并返回警告字符串。
- `ExportJson()`：拒绝覆盖原始 CSV；UTF-8 无 BOM；目标文件夹不存在直接报错。
- `UseUploadedCsv()` 写 `%TEMP%\csv-to-json\<guid>\`，`Dispose()` 时清理。
- 快照里带 `exportPath` / `formatPath` 两个建议路径。

### 界面层（`ui/`）

- 草稿（`state.draft`）和已保存（`state.saved`）分开；`isDirty()` 比较两者签名。
- 令牌从地址栏读出后存进 `sessionStorage` 并从地址栏删掉（`shell=window` 这类参数保留）。
- 客户端镜像了一份校验规则（`validateFields()`）用于即时标红；服务端仍会再校验一次。
- 转换有 140ms 去抖和请求序号（`convertSeq`），过期响应丢弃。
- 预览超过 `previewLimit`（160000）个字符只在界面截断；复制和导出用完整 JSON。
- 无第三方前端依赖；字体用系统字体：`Bahnschrift` / `Cascadia Mono`·`Consolas` / `Microsoft YaHei UI`。

### 需要一起改的地方

- 界面版本号来自 `AppInfo.Version`；csproj 里 `Version` / `AssemblyVersion` / `FileVersion` 仍是 3.0.0.0。
- 新增或改名 `ui/` 文件，要同时改 `CsvJsonConverter.csproj` 和 `tests/ConverterTests.csproj` 里的 `EmbeddedResource`（`LogicalName` 固定）。
- 单文件发布必须带 `-p:IncludeNativeLibrariesForSelfExtract=true`（`build.ps1` 已加）。WebView2 的 `WebView2Loader.dll` 是原生库；不加的话发布目录会多出 `WebView2Loader.dll` 和 `runtimes\`，桌面单独复制 exe 就跑不起来。
- `CsvJsonConverter.csproj` 的 `EnableWindowsTargeting=true` 允许非 Windows 机器做编译检查，在 Windows 上无影响。
- `CsvConverter.cs` 里那句“请检查 CSV 表头，或修改字段映射。”测试只断言前半句。

## 文件导览

| 文件 | 作用 |
|---|---|
| `Program.cs` | 入口：解析参数、决定窗口/浏览器/仅服务、起服务、开窗口 |
| `MainWindow.xaml`、`MainWindow.xaml.cs` | 桌面窗口：自绘铭牌标题栏 + WebView2 |
| `HostOptions.cs` | 命令行参数（`[CSV] [--port N] [--browser] [--no-browser] [-h]`）与 `AppInfo.Version` |
| `LocalServer.cs` | 本机 HTTP 服务（TcpListener）：令牌校验、路由、静态资源、长连接保活与自动退出 |
| `AppSession.cs` | 界面背后的状态与全部操作（打开/上传/转换/保存格式/导入导出/打开输出位置） |
| `FileSystemService.cs` | 内置文件选择器用到的目录读取、路径规整、常用位置 |
| `BrowserLauncher.cs` | 用系统默认浏览器打开界面地址（备用方式） |
| `NativeMessageBox.cs` | 启动失败/WebView2 缺失时的系统消息框（`user32!MessageBoxW`，仅 Windows） |
| `ui/index.html`、`ui/app.css`、`ui/app.js` | 界面本体，作为嵌入资源编译进 exe |
| `CsvConverter.cs` | CSV 解析、编码检测、表头匹配、类型转换与校验、JSON 输出 |
| `FormatDefinition.cs` | `FieldTypes`、`FieldMapping`、`FormatDefinition`（归一化 + 校验，无默认字段） |
| `FormatDefinitionStore.cs` | 读写 `format.json`（`System.Text.Json`） |
| `CsvJsonConverter.csproj` | `net10.0-windows`、WPF、WebView2 包、嵌入 `ui/`、图标、版本 |
| `global.json` | 固定 .NET 10 SDK（`10.0.100`，`rollForward: latestFeature`） |
| `assets/app.ico`、`assets/app.png` | 程序图标（exe + 窗口）与页面图标 |
| `tests/ConverterTests.cs` | 核心测试（126 个 Check） |
| `tests/HostTests.cs` | 宿主层测试（36 个 Check）：会话、接口、令牌、自动退出、窗口模式不退出 |
| `tests/ConverterTests.csproj` | 链接核心与宿主源码，并嵌入 `ui/` 资源（验证资源名没写错） |
| `examples/items.csv`、`items.json` | 示例输入 / 输出 |
| `examples/format.itemdefinition.json` | **示例**格式；不是内置默认格式 |
| `docs/screenshot.png` | 主界面（示例格式 + 示例 CSV，真实 Windows 窗口） |
| `docs/screenshot-empty.png` | 无 `format.json` 时的未配置状态（真实 Windows 窗口） |
| `docs/screenshot-picker.png` | 内置文件选择器（真实 Windows 窗口） |
| `docs/screenshot-table.png` | 表格视图（真实 Windows 窗口） |
| `build.ps1` | `dotnet publish` 单文件发布（默认框架依赖，可加 `-SelfContained`） |
| `run-tests.ps1` | 运行测试；数据与 TEMP/TMP 写到仓库内 `.test-output`（已忽略），结束后清理 |
| `.github/workflows/windows.yml` | setup-dotnet 10.0.x → build.ps1 → run-tests.ps1 → 上传 exe 产物 |
| `README.md` | 面向用户的使用说明、构建/测试说明 |

## 构建与测试

前置要求：Windows x64、.NET 10 SDK；仓库根目录 `dotnet --version` 应显示 10.x（由 `global.json` 选择）。首次构建会从 nuget.org 还原 `Microsoft.Web.WebView2` 1.0.4443.33。

在仓库根目录：

```powershell
# 默认：框架依赖单文件 -> bin\publish\CsvToJson.exe（约 1.6 MB，需要 .NET 10 Runtime）
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# 自包含单文件（约 59 MB，不需要预装 .NET）
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -SelfContained

# 自动测试（162 项）
powershell -NoProfile -ExecutionPolicy Bypass -File .\run-tests.ps1
```

`bin\`、`obj\`、`tests\bin`、`tests\obj`、`.test-output\` 都被 `.gitignore` 忽略。

## 验证记录（2026-12-25）

**在本机 Windows 上实际跑过**

- `run-tests.ps1` → `ALL TESTS PASSED: 162`（核心 126 + 宿主层 36）。
- `dotnet build` 成功；`build.ps1` 单文件发布成功（框架依赖 exe 约 1.6 MB）。
- 启动默认 WPF 窗口（单文件 exe，设置可写 `TEMP` / `DOTNET_BUNDLE_EXTRACT_BASE_DIR`，并用 `CSVTOJSON_WEBVIEW2_DATA` 指向可写 WebView2 profile）后：
  - 窗口进程存活、标题为“CSV → JSON 转换器”；
  - UI Automation 能读到页面内容（`字段映射`、`浏览…`、`导出 JSON`、`复制 JSON` 等）；
  - `/api/state` 返回 `ok=true`、版本 3.0、初始字段数 0；
  - 载入示例 CSV 与示例格式后 `/api/state` 显示 `name=items.csv`、`fields=8`，真实窗口截图显示 4 行 / 8 字段 / 忽略 1 列 / UTF-8；
  - `POST /api/quit` 后窗口关闭，进程退出。
  - 对主窗口发送 `WM_CLOSE`（`CloseMainWindow()`）后 5 秒内进程退出，确认“关窗口 → 服务停止”的路径也通。
- 已在真实窗口里切换到“表格”视图并打开过内置文件选择器，重新拍摄了 4 张 `docs/` 截图。

**本机环境限制与仍需确认的事项**

- 本机自动化环境里，WebView2 在 `C:` 盘用户目录创建 profile 失败（`CreateCoreWebView2ControllerAsync` 返回 `0x800700AA` / `0x8000FFFF`）；最小 WebView2 探针也复现。用 `CSVTOJSON_WEBVIEW2_DATA` 指向可写目录后成功。普通 Windows 桌面下双击、使用默认 `%LOCALAPPDATA%\CsvToJson\WebView2` 的路径**还需再确认一次**。
- Windows 窗口的标题栏拖动、双击最大化、右键系统菜单、最小化/还原图标切换、真实鼠标拖放文件到窗口、系统浏览器回退、`NativeMessageBox` 在普通桌面上的实际显示，建议再手动点一遍。
- 上一轮的 38 项无头 Chromium 验收脚本不在仓库内，本次没有重跑；它覆盖的是网页层交互，不覆盖 WPF/WebView2 宿主。

**已知外观事项**

- 窗口没有做 Windows 11 圆角（`WindowStyle=None` + WindowChrome 的方形边角，和整体方块风格一致）。
- 只有浅色一套配色（机台面板的浅灰机身是刻意选择）。
- 表格视图超过 1000 行只显示前 1000 行（未做虚拟滚动）。

## 常见坑

- 桌面若已有 `format.json`，不要动它；程序首次启动也不应写入它，直到用户点“保存格式”。
- `run-tests.ps1` 会把 `TEMP`/`TMP` 临时指到 `.test-output\<guid>`，跑完清理；宿主层测试会监听 127.0.0.1 回环端口，受限环境禁止监听套接字时这 36 项会失败（环境限制，不是代码问题）。
- 如果环境无法在 `%LOCALAPPDATA%` 下写 WebView2，可设置 `CSVTOJSON_WEBVIEW2_DATA` 到可写目录（此项为自动化/隔离环境预留）。
- `CsvJsonConverter.csproj` 设置了 `IncludeSourceRevisionInInformationalVersion=false`，否则 FileVersionInfo 的 ProductVersion 会带提交哈希；升版本时保留。
- `examples/format.itemdefinition.json` 必须是有效配置（至少 1 个字段），因为测试会对它调用 `FormatDefinitionStore.Load`。
- 单文件 exe 的自解包需要可写的 `TEMP`；受限环境可把 `DOTNET_BUNDLE_EXTRACT_BASE_DIR` 指到可写目录。
- 协议层改过之后要同时跑 `run-tests.ps1` 的宿主测试（带令牌、上传、长连接、自动退出）和真实窗口冒烟。
- 仓库使用 **SHA-256** 对象格式：GitHub Actions 必须用 `actions/checkout@v7` 或更新版本（v4 会先把工作区初始化为 SHA-1，再按 64 位提交号 fetch，报 `couldn't find remote ref <sha>`）。本地也要用支持 SHA-256 的 Git（这里是 2.55+）。
- SHA-256 仓库还会触发 .NET SDK 隐式 SourceLink 的 40 位 SHA-1 校验（`SourceRoot.RevisionId ... is not a valid commit hash`）；两个 csproj 因此都设置了 `<EnableSourceLink>false</EnableSourceLink>`，不要删。

## 建议的下一步

1. 在普通 Windows 桌面双击 `bin\publish\CsvToJson.exe`，确认默认 WebView2 profile 路径和窗口标题栏交互（拖动/最大化/关闭）。
2. 决定是否把版本升到 4.0（界面版本号会自动跟着程序集走）。
3. 可选打磨：Windows 11 圆角、深色配色、代码签名（减少 SmartScreen 提示）、表格视图虚拟滚动。
4. 后续版本发布：可创建新的 tag / Release。GitHub Actions 上传的是框架依赖产物；发版时同步更新 Release 附件与版本说明。
