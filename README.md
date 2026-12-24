<a id="english"></a>

# CSV → JSON Converter

[English](#english) | [简体中文](#zh-cn)

**Download:** [Latest release](https://github.com/FrozenLake07/csv-to-json-converter/releases/latest) — use `CsvToJson.exe` with the .NET 10 Runtime, or the standalone `CsvToJson-self-contained.exe` (no .NET installation needed).

A Windows desktop tool (.NET 10 / WPF + WebView2) that converts CSV to JSON, with **field mappings, types, and validation rules configured right in the UI**. Everything runs locally — no network access, no data uploads.

Double-click `CsvToJson.exe` to open the app's own window; close the window to exit. The interface is a web page embedded in the executable and displayed by the system WebView2 component, so no separate front-end runtime is required.

![Main window with the example format and example CSV loaded](docs/screenshot.png)

> The ItemDefinition fields in the screenshot come from an example file; they are **not a built-in default format**. On first launch with no `format.json`, the app is in the “output format not configured” state.

## No built-in default format

- On a fresh launch, or if `format.json` is missing or deleted, the UI says “尚未配置输出格式” (output format not configured). It does not apply any fields automatically and cannot export.
- In “字段映射” (Field Mapping) you can add fields manually, or click “导入格式…” (Import Format…) to choose an example or a backup format file.
- Clicking “保存格式” (Save Format) is the only way the mapping gets written to `format.json` in the **same directory as the program**. “放弃修改” (Discard Changes) or simply closing the window writes nothing.
- If `format.json` is corrupt, the top of the UI shows the reason and the app starts in the unconfigured state; it does not fall back to a built-in format.
- To return to the unconfigured state, exit the app and delete `format.json`.
- `format.json` files saved by the earlier WPF UI can still be read.

![First launch: unconfigured state without format.json](docs/screenshot-empty.png)

## Using the example format

The repository's `examples` directory provides an ItemDefinition example, used only for demonstration and tests; **the app does not load it automatically**.

1. Run the app, type the full path of `examples/items.csv` into the path bar and press Enter (you can also click “浏览…” or drag the file into the window);
2. Click “导入格式…” and select `examples/format.itemdefinition.json`;
3. The right pane immediately previews the result, matching `examples/items.json`. Click “保存格式” to save this mapping to `format.json` for future runs.

- Example input: [examples/items.csv](examples/items.csv)
- Example output: [examples/items.json](examples/items.json)
- Example format: [examples/format.itemdefinition.json](examples/format.itemdefinition.json)

The example format defines eight fields (these rules are not built-in defaults):

| Field | Type | Required | Unique | Minimum |
|---|---|---:|---:|---:|
| id | int | Yes | Yes | - |
| key | string | Yes | Yes | - |
| type | string | Yes | No | - |
| maxStacksize | int | No | No | 1 |
| maxDurability | int | No | No | 0 |
| tags | string[] | No | No | - |
| heal | int | No | No | - |
| damage | int | No | No | - |

The first “名字” (name) column of the example CSV, and any other column not present in the field mapping, is ignored and not written to JSON.

## Using the interface

The top toolbar, from left to right:

| Control | Purpose |
|---|---|
| Path bar | Full path of the current CSV; type a path and press Enter to open it |
| 打开 / 浏览… | “浏览…” opens the built-in file picker |
| Encoding | Auto-detect (default), UTF-8, GB18030 / GBK |
| Array separator | `\|`, `;`, `,` — used for all `string[]` fields |
| 导出 JSON | Save the current result to a file (`Ctrl+S`) |

Each row in the left-hand “字段映射” (Field Mapping) list is one JSON output field:

| Column | Meaning |
|---|---|
| CSV column | Which CSV column supplies the value; leading/trailing spaces are ignored and matching is case-insensitive |
| JSON field | The output JSON property name; use the same name as the receiving side if possible |
| Type | `string`, `int`, `float`, `bool`, or `string[]` |
| Required | If checked, an empty value for the field is an error |
| Unique | If checked, the field must not contain duplicates in the table |
| Minimum | Applies only to `int` / `float`; leave blank to disable the check |

- The “wire” between the two columns represents the mapping. If the CSV lacks that column, the wire turns into a red dashed line.
- Drag a row number to reorder fields, or select a row and press `Alt+↑` / `Alt+↓`.
- “CSV 里的列” at the bottom lists the current CSV headers: solid entries are unused columns — click one to add it as a field; dashed entries are already mapped.
- Changes appear immediately in the right-hand preview but are **not** written to disk automatically; click “保存格式” when you are satisfied.
- “导出格式…” saves the current mapping to a separate `.json` file for backup or sharing; it does not change `format.json`.

The right pane shows the conversion result:

- The “JSON” tab shows a line-numbered preview. Previews longer than 160,000 characters are truncated for display; export and copy still use the complete content.
- The “表格” (Table) tab spreads the result out by field with right-aligned numbers and array values as small chips — useful for checking data.
- “复制 JSON” puts the complete result on the clipboard. After a successful export, “打开位置” (Open location) appears in the status bar to open the file's folder in Explorer.

![Built-in file picker](docs/screenshot-picker.png)

![Table view](docs/screenshot-table.png)

The format is validated when saved:

- At least one field is required;
- CSV column names and JSON field names cannot be empty;
- JSON field names cannot be duplicated and cannot contain line breaks or tabs;
- The type must be one of the five listed above;
- Minimum is only allowed for numeric types and must be a valid number.

If a data row has an error (for example, an `int` field contains `abc`, or an `int` value is below the minimum), the right pane reports the reason and row number.

## Type rules

- `string`: emitted as a JSON string, unchanged;
- `int`: must parse as a 32-bit integer;
- `float`: must parse as a number (decimals, negatives, and scientific notation supported);
- `bool`: accepts `true` / `false` / `1` / `0` (case-insensitive) and outputs a JSON boolean;
- `string[]`: split by the toolbar's “Array separator”, with empty elements and duplicates dropped; output as a JSON string array.

## Conversion, preview and export

- Detects UTF-8, UTF-8 BOM, and GB18030 / GBK automatically; you can also select an encoding manually.
- CSV columns not present in the mapping are ignored. A mapped column missing from the CSV, duplicate headers, and type errors are reported with a reason.
- “导出 JSON…” writes a UTF-8 (no BOM) file, defaulting to a same-name `.json` beside the CSV.
- Changing the CSV, encoding, array separator, or field mapping recalculates the preview immediately; the export path is reset to the unexported state.

## Keyboard shortcuts

| Key | Action |
|---|---|
| `Ctrl+O` | Open the file picker |
| `Ctrl+S` | Export JSON |
| `Ctrl+Shift+S` | Save format |
| `Alt+↑` / `Alt+↓` | Move the current field |
| `Esc` | Close the file picker |

## Running and security

- The UI is displayed in the application's own window (a WPF shell + WebView2), with a custom black nameplate title bar containing minimize / maximize / close.
- The app listens only on the loopback address (`127.0.0.1`), port 8731 by default and incrementing if that port is busy; it is not exposed to the local network. The local server uses `TcpListener`, so it needs neither administrator rights nor a URL ACL registration.
- Each launch creates a one-time random token, embedded in the UI URL; all API calls must present it. The token is removed from the address bar.
- UI files and API handlers are inside the exe; there are no extra static files and no third-party front-end dependencies.
- If the WebView2 runtime is missing, the app shows a notice and opens the same UI in the system default browser.
- WebView2 user data defaults to `%LOCALAPPDATA%\CsvToJson\WebView2`. For automation or isolated environments, set the `CSVTOJSON_WEBVIEW2_DATA` environment variable to a different writable directory.

Command-line arguments:

| Argument | Purpose |
|---|---|
| `CsvToJson.exe <CSV path>` | Start and load this CSV immediately |
| `--port <port>` | Port for the local server (default: 8731) |
| `--browser` | Do not open the app window; open the UI in the system default browser |
| `--no-browser` | Start the local server only (no window, no browser) for automation |

## Notes

- Example values in `type` are strings (for example `"Food"`). To deserialize into a Unity `ItemType` enum, make sure the CSV value matches an enum member name; use `StringEnumConverter` if needed.
- The same CSV column can be mapped to multiple JSON fields, but a JSON field name can appear only once.
- If the CSV has duplicate headers and one is used by the current mapping, the app reports a “multiple same-name columns” error; unused duplicate columns are ignored.
- In the example, the field name is `maxStacksize` (lowercase `s`). That is just a choice in the example mapping; change it in the UI if you prefer — no code change is needed.
- Only one `format.json` exists per program directory. A `.json` saved via “导出格式…” does not switch the active format automatically; choose it via “导入格式…”.
- Files dropped into the window are copied to a temporary location first (web pages cannot access the original path). When exporting, choose the save location in the dialog.

## Scope and limitations

- Flat field mappings only: one CSV row becomes one object in a JSON array; nested objects, multi-CSV joins, and custom expressions are not supported.
- Windows 10/11 x64 only. The framework-dependent build requires the [.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0); a self-contained build is also available.
- Requires the WebView2 Runtime (included with Windows 11 and with machines that have Edge installed; otherwise the app falls back to the system browser).
- The executable is not code-signed; Windows SmartScreen may warn on first launch.
- Configuration lives next to the executable. In a read-only directory it cannot be saved (the UI shows a warning, but the mapping still applies to the current session).

## Source layout

```text
csv-to-json-converter/
  CsvJsonConverter.csproj      .NET 10 / WPF project (WinExe, embedded ui/ resources, WebView2 package)
  global.json                  Pins the .NET 10 SDK
  Program.cs                   Entry point: parse args, start the server, open the window (or browser)
  MainWindow.xaml(.cs)         Desktop window: nameplate title bar + WebView2
  HostOptions.cs               Command-line arguments and version number
  LocalServer.cs               Local HTTP server: token checks, routing, keep-alive
  AppSession.cs                State behind the UI: mappings, CSV, encoding, export path
  FileSystemService.cs         Directory listing for the built-in file picker
  BrowserLauncher.cs           Opens the default browser (fallback)
  NativeMessageBox.cs          System message boxes for startup failures
  ui/index.html, app.css, app.js  UI embedded into the exe as resources
  CsvConverter.cs              CSV parsing, encoding detection, field mapping, type conversion, JSON output
  FormatDefinition.cs          Mapping model, field types, validation
  FormatDefinitionStore.cs     Reads/writes format.json (System.Text.Json)
  assets/app.ico, app.png      Application and page icons
  docs/                        UI screenshots
  examples/items.csv           Example CSV
  examples/items.json          Example JSON
  examples/format.itemdefinition.json  Example format (not a built-in default)
  tests/ConverterTests.cs      Core conversion and configuration tests
  tests/HostTests.cs           Session, local API, auto-exit tests
  tests/ConverterTests.csproj  Test console project
  build.ps1                    Publish a single-file app
  run-tests.ps1                Run the automated tests
  HANDOVER.md                  Maintainer handover (architecture, verification, notes)
  LICENSE                      MIT license
  .github/workflows/windows.yml  GitHub Actions build and test workflow
```

## Build

Requirements: Windows x64 and the .NET 10 SDK (download from <https://dotnet.microsoft.com/download/dotnet/10.0>; `global.json` selects a 10.x SDK).

Run in PowerShell from the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

The script runs `dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true` and produces:

```text
bin\publish\CsvToJson.exe
```

That is a framework-dependent single-file app (about 1.6 MB, including managed WPF/WebView2 assemblies and the WebView2 loader); the target machine needs the .NET 10 Runtime. For a **self-contained** single-file build that doesn't require .NET to be installed (about 59 MB):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -SelfContained
```

The repository also includes a GitHub Actions workflow (`.github/workflows/windows.yml`) that installs the .NET 10 SDK on `windows-latest`, builds and tests the app, and uploads the `CsvToJson.exe` artifact.

## Tests

From the repository root in PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\run-tests.ps1
```

There are **162 automated tests**, all passing:

- 126 core conversion and configuration tests: end-to-end regression from the example format + CSV to the example JSON, empty new format, UTF-8 / UTF-8 BOM / GBK detection, ignored unmapped columns, field rename/sort, all five type conversions, required/unique/minimum validation, missing mapped columns, duplicate headers, duplicate values, bad types and invalid configs, `format.json` I/O, and a 5,000-row table;
- 36 host tests: session state, API token validation, conversion, directory listing, drag-in upload, export, "app auto-exits after the live connection closes", and "window mode: UI disconnect does not exit; closing the window does".

The UI itself was exercised with headless Chromium in a real interaction pass (open file, import format, edit mappings, add/remove fields, drag-sort, drop CSV, export, shortcuts, narrow layouts).

The WPF window shell (`MainWindow` + WebView2) has also been started on Windows: the page loads, `/api/state` responds, and `/api/quit` closes the window.

## License

[MIT](LICENSE)

---

<a id="zh-cn"></a>

# CSV → JSON 转换器

[English](#english) | [简体中文](#zh-cn)

**下载：**[最新 Release](https://github.com/FrozenLake07/csv-to-json-converter/releases/latest) —— `CsvToJson.exe` 需要 .NET 10 Runtime；`CsvToJson-self-contained.exe` 是无需安装 .NET 的自包含版本。

一个 Windows 桌面工具（.NET 10 / WPF）：把 CSV 转成 JSON，**字段映射、类型和校验规则都在界面里自行配置**。全部处理都在本机完成，不联网、不上传数据。

双击 `CsvToJson.exe` 打开程序自己的窗口；关掉窗口程序就退出。界面是内嵌在 exe 里的网页，由系统自带的 WebView2 组件显示，不需要安装任何前端运行环境。

![主界面：使用示例格式并载入示例 CSV](docs/screenshot.png)

> 截图中的 ItemDefinition 字段来自示例文件，**不是程序内置的默认格式**。首次启动且没有 `format.json` 时，程序处于“尚未配置输出格式”的状态。

## 没有内置默认格式

- 全新启动，或者 `format.json` 不存在/被删除时，界面显示“尚未配置输出格式”，不会自动套用任何字段，也不能导出。
- 在“字段映射”里可以手动添加字段，或点“导入格式…”选择示例/备份的格式文件。
- 只有点“保存格式”才会把映射写成**程序同目录**下的 `format.json`；点“放弃修改”或直接关掉界面都不会写入。
- 如果 `format.json` 损坏，界面顶部会提示原因，并以“未配置”状态启动，不会回退到内置格式。
- 想回到未配置状态：退出程序后删除 `format.json` 即可。
- 旧版界面保存的 `format.json` 仍可读取。

![首次启动：没有 format.json 时的未配置状态](docs/screenshot-empty.png)

## 使用示例格式

仓库的 `examples` 目录提供了一套 ItemDefinition 示例，仅用于演示和测试；**程序不会自动加载它**。

1. 运行程序，在顶部路径栏输入 `examples/items.csv` 的完整路径后回车（也可以点“浏览…”或把文件拖进窗口）；
2. 点“导入格式…”，选中 `examples/format.itemdefinition.json`；
3. 右侧立刻预览到与 `examples/items.json` 一致的结果，点“保存格式”后这份映射会写进 `format.json`，以后打开就能直接用。

- 示例输入：[examples/items.csv](examples/items.csv)
- 示例输出：[examples/items.json](examples/items.json)
- 示例格式：[examples/format.itemdefinition.json](examples/format.itemdefinition.json)

示例格式定义了 8 个字段（这套规则不是内置默认值）：

| 字段 | 类型 | 必填 | 唯一 | 最小值 |
|---|---|---:|---:|---:|
| id | int | 是 | 是 | - |
| key | string | 是 | 是 | - |
| type | string | 是 | 否 | - |
| maxStacksize | int | 否 | 否 | 1 |
| maxDurability | int | 否 | 否 | 0 |
| tags | string[] | 否 | 否 | - |
| heal | int | 否 | 否 | - |
| damage | int | 否 | 否 | - |

示例 CSV 的第一列“名字”以及任何没有在字段映射里出现的列都会被忽略，不输出到 JSON。

## 界面怎么用

顶部工具栏从左到右：

| 控件 | 作用 |
|---|---|
| 路径栏 | 当前 CSV 的完整路径；可以直接输入路径后回车打开 |
| 打开 / 浏览… | “浏览…”打开内置的文件选择器 |
| 编码 | 自动识别（默认）、UTF-8、GB18030 / GBK |
| 数组分隔符 | `\|`、`;`、`,`，用于所有 `string[]` 字段 |
| 导出 JSON | 把当前结果存成文件（`Ctrl+S`） |

左栏“字段映射”每一行是一个 JSON 输出字段：

| 列 | 含义 |
|---|---|
| CSV 列 | 从 CSV 的哪一列取值；匹配时忽略首尾空格、不区分大小写 |
| JSON 字段 | 输出到 JSON 的字段名；建议和接收端的字段名保持一致 |
| 类型 | `string`、`int`、`float`、`bool`、`string[]` |
| 必填 | 勾选后，字段值为空会报错 |
| 唯一 | 勾选后，同一字段在整张表里不能有重复值 |
| 最小值 | 仅 `int` / `float` 可用；留空表示不检查 |

- 两列之间的那根“导线”就是映射关系；CSV 里没有这一列时，导线会变成红色虚线。
- 拖动行号可以调整字段顺序，也可以选中一行后按 `Alt+↑` / `Alt+↓`。
- 下方“CSV 里的列”列出当前 CSV 的表头：实线的是还没用到的列，点一下就加成一个字段；虚线的是已经映射过的。
- 改动会立刻反映到右侧预览，但**不会**自动写盘；确认无误后点“保存格式”。
- “导出格式…”把当前映射另存成一个独立的 `.json`，方便备份或分享，不会改变 `format.json`。

右栏是转换结果：

- “JSON”页显示带行号的预览；超过 16 万字符时只截断显示，导出和复制仍是完整内容。
- “表格”页把结果按字段铺开，数字右对齐、数组显示成小标签，适合检查数据。
- “复制 JSON”把完整结果放进剪贴板；导出成功后状态栏会出现“打开位置”，在资源管理器里定位文件。

![文件选择器：导入格式](docs/screenshot-picker.png)

![表格视图](docs/screenshot-table.png)

保存格式时会检查：

- 至少有一个字段；
- CSV 列名、JSON 字段名不能为空；
- JSON 字段名不能重复，不能含换行或制表符；
- 类型必须是上述 5 种之一；
- 最小值只用于数值类型，且必须是有效数字。

具体行数据出错时（例如某个 `int` 字段写成了 `abc`，或 `int` 值小于最小值），右侧会显示出错原因和行号。

## 类型规则

- `string`：原样输出为 JSON 字符串；
- `int`：必须能解析为 32 位整数；
- `float`：必须能解析为数字（支持小数、负数和科学计数法）；
- `bool`：接受 `true` / `false` / `1` / `0`，不区分大小写，输出 JSON 布尔值；
- `string[]`：用工具栏的“数组分隔符”拆分，丢弃空元素和重复元素，输出 JSON 字符串数组。

## 转换、预览与导出

- 自动识别 UTF-8、UTF-8 BOM、GB18030 / GBK，也可以手动指定编码；
- 未在映射中出现的 CSV 列自动忽略；映射中出现但 CSV 缺少的列、重复表头和类型错误会给出原因；
- “导出 JSON…”输出 UTF-8（无 BOM）文件，默认放在 CSV 旁边、同名的 `.json`；
- 更改 CSV、编码、数组分隔符或字段映射后，会立即重新计算预览；导出路径会重置为未导出状态。

## 快捷键

| 按键 | 作用 |
|---|---|
| `Ctrl+O` | 打开文件选择器 |
| `Ctrl+S` | 导出 JSON |
| `Ctrl+Shift+S` | 保存格式 |
| `Alt+↑` / `Alt+↓` | 移动当前字段 |
| `Esc` | 关闭文件选择器 |

## 运行方式与安全

- 界面显示在程序自己的窗口中（WPF 壳 + WebView2），窗口顶部是自绘的黑色铭牌标题栏，最小化 / 最大化 / 关闭都在上面。
- 程序只监听回环地址（`127.0.0.1`），默认端口 8731，被占用时自动顺延；不会暴露给局域网。本地服务使用 `TcpListener` 实现，不需要管理员权限，也不需要预先注册 URL ACL。
- 每次启动生成一个一次性令牌，界面地址里带着它，所有接口都要校验；令牌不会留在地址栏里。
- 界面文件和接口都在 exe 内部，没有额外的静态文件，也没有第三方前端依赖。
- 如果机器上没有 WebView2 运行时，程序会提示并自动改用系统的默认浏览器打开同一个界面。
- WebView2 的用户数据默认放在 `%LOCALAPPDATA%\CsvToJson\WebView2`；自动化或隔离环境可以用环境变量 `CSVTOJSON_WEBVIEW2_DATA` 指定其他可写目录。

命令行参数：

| 参数 | 作用 |
|---|---|
| `CsvToJson.exe <CSV 路径>` | 启动后直接载入这个 CSV |
| `--port 端口` | 指定本机服务端口（默认 8731） |
| `--browser` | 不开窗口，用系统默认浏览器打开界面 |
| `--no-browser` | 只启动本机服务，不开窗口也不打开浏览器（给自动化用） |

## 注意

- 示例中的 `type` 输出为字符串（例如 `"Food"`）。如果要反序列化为 Unity 的 `ItemType` 枚举，请保证 CSV 中的值等于枚举成员名；必要时使用 `StringEnumConverter`。
- 同一个 CSV 列可以映射到多个 JSON 字段，但同一个 JSON 字段名只能出现一次。
- 如果 CSV 中有重复的表头，且该表头正被当前映射使用，会报“多个同名列”错误；未使用的重复列会被忽略。
- 示例里的字段名是 `maxStacksize`（`s` 小写）；这是示例配置的选择，可以通过界面随意修改，无需改代码。
- 同一个配置目录下只保留一份 `format.json`；通过“导出格式…”另存的 `.json` 不会自动切换当前格式，需要在“导入格式…”里选。
- 拖进窗口的文件会被复制成临时副本再处理（网页拿不到原始路径），导出时记得在保存对话框里选好位置。

## 范围与限制

- 只处理平面字段映射：一行 CSV 输出 JSON 数组里的一个对象，不支持嵌套对象、多 CSV 关联或自定义表达式；
- 仅支持 Windows 10/11 x64；框架依赖版本需要 [.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)，也可以构建自包含版本；
- 需要 WebView2 运行时（Windows 11 和装了 Edge 的机器自带；没有时自动改用系统浏览器）；
- 可执行文件没有数字签名，首次运行可能被 Windows SmartScreen 提示；
- 配置写在程序同目录，放在只读目录时配置无法保存（界面会提示，映射仍然应用到当前会话）。

## 源码结构

```text
csv-to-json-converter/
  CsvJsonConverter.csproj      .NET 10 / WPF 项目（WinExe，嵌入 ui/ 资源，引用 WebView2）
  global.json                  固定使用 .NET 10 SDK
  Program.cs                   入口：解析参数、起服务、开窗口（或浏览器）
  MainWindow.xaml(.cs)         桌面窗口：铭牌标题栏 + WebView2
  HostOptions.cs               命令行参数与版本号
  LocalServer.cs               本机 HTTP 服务：令牌校验、路由、长连接保活
  AppSession.cs                界面背后的状态：当前映射、CSV、编码、导出位置
  FileSystemService.cs         内置文件选择器用到的目录读取
  BrowserLauncher.cs           打开默认浏览器（备用方式）
  NativeMessageBox.cs          启动失败时的系统消息框
  ui/index.html, app.css, app.js  界面（作为嵌入资源编译进 exe）
  CsvConverter.cs              CSV 解析、编码识别、字段映射、类型转换和 JSON 输出
  FormatDefinition.cs          映射模型、类型定义和校验
  FormatDefinitionStore.cs     读写 format.json（System.Text.Json）
  assets/app.ico, app.png      程序图标与页面图标
  docs/                        界面截图
  examples/items.csv           示例 CSV
  examples/items.json          示例 JSON
  examples/format.itemdefinition.json  示例格式（不是内置默认格式）
  tests/ConverterTests.cs      核心转换与配置测试
  tests/HostTests.cs           会话、本地服务接口、自动退出测试
  tests/ConverterTests.csproj  测试控制台项目
  build.ps1                    发布单文件程序
  run-tests.ps1                运行自动测试
  HANDOVER.md                  维护交接文档（架构、验证记录、注意事项）
  LICENSE                      MIT 许可证
  .github/workflows/windows.yml  GitHub Actions 构建与测试流程
```

## 构建

前置要求：Windows x64、.NET 10 SDK（从 <https://dotnet.microsoft.com/download/dotnet/10.0> 下载；`global.json` 会选择 10.x SDK）。

在仓库根目录的 PowerShell 中运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

脚本会执行 `dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true`，结果是：

```text
bin\publish\CsvToJson.exe
```

这是框架依赖的单文件程序（约 1.6 MB，含 WPF 与 WebView2 的托管程序集及 WebView2 加载器），目标机器需要 .NET 10 Runtime。如果希望生成**无需预装 .NET** 的自包含单文件版本（约 59 MB），运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -SelfContained
```

仓库还带有 GitHub Actions 流程（`.github/workflows/windows.yml`），会在 `windows-latest` 上安装 .NET 10 SDK、执行构建和测试，并上传 `CsvToJson.exe` 构建产物。

## 测试

在仓库根目录的 PowerShell 中运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\run-tests.ps1
```

自动测试共 **162 项**，全部通过：

- 核心转换与配置 126 项：示例格式及示例 CSV → 示例 JSON 的端到端回归、新格式为空、UTF-8 / UTF-8 BOM / GBK 识别、未映射列被忽略、字段重命名与排序、五种类型转换、必填/唯一/最小值校验、缺少映射列/重复表头/重复值/错误类型等错误、`format.json` 读写、5000 行大表格；
- 宿主层 36 项：会话状态、接口的令牌校验、转换、列目录、拖入上传、导出，“长连接断开后程序自动退出”，以及窗口模式下“界面断开不退出、关窗口才退出”。

界面本身用无头 Chromium 做过一遍真实操作验收（选文件、导入格式、编辑映射、添加/删除字段、拖动排序、拖放 CSV、导出、快捷键、窄屏布局）。

WPF 窗口壳（`MainWindow` + WebView2）也已在 Windows 上实际启动验证：页面能加载，`/api/state` 返回正常，`/api/quit` 能关闭窗口。

## License

[MIT](LICENSE)
