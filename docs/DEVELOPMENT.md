# QMScript 开发文档

本文档面向参与 QMScript 开发与维护的人员，说明项目结构、构建发布流程、核心执行机制与扩展方式。用户使用说明见根目录 `README.md` 与程序内置“帮助 → 使用帮助”。

## 1. 项目结构

```text
src/
├── QMScript.App/          WPF 主程序（界面、设置、托盘、录制入口）
├── QMScript.Core/         平台无关的脚本模型、序列化与执行引擎
├── QMScript.Native/       Win32 API 封装：输入注入、录制钩子、热键、前台窗口
└── QMScript.Launcher/     .NET Framework 4.8 启动器，负责运行时检测与主程序拉起
```

`QMScript.slnx` 只包含 `App`、`Core`、`Native` 三个项目，`Launcher` 需要单独构建。这样做是为了让启动器保持 .NET Framework 4.8 目标，不依赖 .NET SDK 10 的 WPF 项目配置。

| 项目 | 目标框架 | 关键依赖 |
| --- | --- | --- |
| QMScript.App | `net10.0-windows` | WPF + WinForms（`PropertyGrid`、`NotifyIcon`） |
| QMScript.Core | `net10.0` | Jint 4.18.2、Roslyn 4.14.0、Basic.Reference.Assemblies.Net100 |
| QMScript.Native | `net10.0-windows` | Win32 P/Invoke、`Interop.UIAutomationClient` 10.19041.0（焦点定位）、GDI 取色，`AllowUnsafeBlocks` |
| QMScript.Launcher | `net48` | Microsoft.NETFramework.ReferenceAssemblies |

## 2. 开发环境准备

- Windows 10 / 11 x64。
- .NET SDK 10.0.x（验证环境为 10.0.404）。
- .NET Framework 4.8 目标包由 NuGet 包 `Microsoft.NETFramework.ReferenceAssemblies` 提供，无需单独安装 SDK。
- 推荐 Visual Studio 2022（17.12+）或 VS Code + C# 扩展。
- 调试输入注入/热键时建议使用非管理员权限的普通窗口；UAC 安全桌面与管理员窗口可能无法接收模拟输入。

## 3. 构建与运行

```bash
# 构建解决方案（App / Core / Native）
dotnet build QMScript.slnx -c Release

# 单独构建启动器
dotnet build src/QMScript.Launcher/QMScript.Launcher.csproj -c Release

# 直接运行主程序（调试界面）
dotnet run --project src/QMScript.App/QMScript.App.csproj
```

调试主程序时，数据与设置默认位于 `%AppData%\QMScript`。若需要从程序目录读取 `Data`，在程序目录或其任意父目录放置名为 `portable` 的空文件。

## 4. 绿色版发布流程

发布目录约定为 `publish/green/`：

```text
publish/green/
├── 键鼠精灵.exe                 启动器（net48）
├── App/
│   └── 键鼠精灵.exe             框架依赖单文件主程序
├── Data/Scripts/                示例脚本
├── RuntimeSetup/                可选：本地测试用的运行时安装包（不进入仓库与 GitHub Release）
├── portable                     便携模式标记（程序实际检测此文件）
├── portable.txt                 随包保留的标记文件
└── 使用说明.txt
```

发布命令：

```bash
# 1. 主程序：框架依赖单文件，不包含运行时
dotnet publish src/QMScript.App/QMScript.App.csproj \
  -c Release -r win-x64 --self-contained false \
  -p:PublishSingleFile=true \
  -o publish/green/App

# 2. 启动器
dotnet publish src/QMScript.Launcher/QMScript.Launcher.csproj \
  -c Release -o publish/green

# 3. 复制 portable 标记、Data/Scripts 示例与使用说明
#    （GitHub Release 资产不复制 RuntimeSetup）
# 4. 删除 App 目录下的 .pdb
# 5. 打包；发布到 GitHub 时可改用不含 RuntimeSetup 的目录
Compress-Archive -Path publish\green\* -DestinationPath dist\键鼠精灵_绿色版_win-x64.zip -Force
```

注意事项：

- 框架依赖发布不支持单文件压缩，不要添加压缩相关参数。
- 发布前需确保没有正在运行的 `键鼠精灵.exe` 占用目标文件。
- `App/键鼠精灵.exe` 同时充当 C# 脚本 worker：以 `--script-worker` 启动时不创建 WPF 窗口，直接从 stdin 读取 JSON 请求并向 stdout 写回 JSON 响应。
- 启动器会先查找 `RuntimeSetup/windowsdesktop-runtime-10.*-win-x64.exe`；若不存在，则显示“打开运行时下载页面”按钮并跳转到微软官网。GitHub Release 发布的压缩包不包含 `RuntimeSetup` 目录。

## 5. 运行生命周期

`App.xaml` 使用 `ShutdownMode="OnExplicitShutdown"`，以支持窗口隐藏后继续驻留。

- `MainWindow_Loaded`：注册全局热键、启动前台窗口跟踪定时器、创建托盘图标。
- 点击主窗口 ×：`MainWindow_Closing` 取消关闭并 `Hide()`，不释放热键与托盘图标；热键继续执行脚本。
- 托盘“显示 / 隐藏窗口”：调用 `ToggleWindow()`，在隐藏与显示之间切换。
- 托盘“退出”：调用 `ExitFromTray()`，设置 `_exiting`，取消运行中的脚本，关闭窗口，执行 `CleanupOnExit()`（停止计时器、注销热键、停止录制、释放托盘、保存数据），最后调用 `System.Windows.Application.Current.Shutdown()`。
- 脚本运行时窗口会自动隐藏；运行结束后仅在运行前窗口可见时才恢复显示，避免把已收起到托盘的窗口弹出来。

全局热键由 `RegisterHotKey` 注册在隐藏的 WPF 窗口 HWND 上；`WM_HOTKEY` 的 `wParam` 本身就是注册 ID，不要再右移 16 位。

## 6. 数据持久化

`AppPaths` 从 `AppContext.BaseDirectory` 逐级向上查找名为 `portable` 的文件：

- 找到：数据位于 `<portable 根目录>/Data/`：
  - `Data/Scripts/*.json`：脚本文档。
  - `Data/settings.json`：热键等设置。
  - `Data/TextSnippets.json`：常用文本片段库（独立文件）。
  - `Data/CodeTemplates.json`：自定义代码模板库（独立文件）。
- 未找到：数据位于 `%AppData%\QMScript\`。

`AppSettings` 还保存 `ScriptGroups`（脚本分组名列表）与 `CodeTemplates`（自定义代码模板：名称/适用语言/内容）；`ScriptDocument.Group` 随脚本 JSON 一起持久化。脚本列表不再依赖 `ICollectionView` 分组，而是用 `ScriptGroupHeader` + `ScriptDocument` 铺平成 `ObservableCollection<object>`：`RefreshScriptList()` 为每个分组（含空分组）生成标题行，标题行点击折叠/展开，折叠状态保存在 `_collapsedGroups`；列表支持 `SelectionMode="Extended"`，移组操作作用于所有选中脚本。旧版示例 JSON 缺少 `group` 字段时首次加载归入“示例”，新版 10 个示例文件已直接带 `"group": "示例"`。

`AppSettings` 保存三组热键，默认值：

| 用途 | 默认热键 |
| --- | --- |
| 录制 | `Ctrl+Alt+Shift+R` |
| 运行 | `Ctrl+Alt+Shift+S` |
| 停止 | `Ctrl+Alt+Shift+Q` |
| 测距取点 | `Ctrl+Alt+Shift+M` |
| 屏幕取色 | `Ctrl+Alt+Shift+C` |

菜单“帮助 → 恢复默认设置”会把上述热键重置为默认值，并从程序集内置资源重新生成示例脚本与根目录“使用说明.txt”。内置内容由 `App/DefaultContent.cs` 读取，示例脚本通过 `QMScript.App.csproj` 的 `EmbeddedResource`（LogicalName 前缀 `QMScript.Examples.`）嵌入，使用说明为 `QMScript.UsageText`。新增示例时直接把 JSON 放入 `examples/` 即可，编译时自动嵌入；恢复时按文件名写回 `Data/Scripts/`，不删除用户自建脚本。

脚本内部 `name` 应与文件名（不含扩展名）一致。若不一致，程序保存时会按 `name` 再生成一份 JSON，造成“重复示例”。

## 7. 脚本模型

`ScriptDocument` 包含：

- `Name`：脚本名称。
- `RepeatCount`：重复运行次数；`<= 0` 时按 100000 次安全上限处理。
- `IsSelected`：是否由热键执行。
- `Commands`：命令列表。

`ScriptCommand` 是抽象基类，公共字段为 `Id`、`Enabled`、`Label`、`Comment`。通过 `System.Text.Json` 多态反序列化，`type` 字段作为 discriminator：

| type | 类 | 主要属性 |
| --- | --- | --- |
| `key` | `KeyCommand` | `Key`、`Action`（Press/Down/Up） |
| `hotkey` | `HotkeyCommand` | `Keys` |
| `text` | `TextCommand` | `Value`、`Method`、`TrimVariables` |
| `mouse` | `MouseCommand` | `Action`、`X/Y`、`OffsetX/OffsetY`、`WheelAmount` |
| `focusmove` | `FocusMoveCommand` | `Mode`、`OffsetX/OffsetY`、`TimeoutMs`（UI Automation 焦点定位） |
| `delay` | `DelayCommand` | `Ms`、`MsExpression`（变量表达式优先） |
| `loop` | `LoopCommand` | `Count`、`IndexVar`、`WaitMs`、`Body` |
| `if` | `IfCommand` | `Condition`、`Then`、`Else` |
| `setvar` | `SetVarCommand` | `Name`、`Expression` |
| `incvar` | `IncVarCommand` | `Name`、`Step` |
| `decvar` | `DecVarCommand` | `Name`、`Step` |
| `concat` | `ConcatCommand` | `Name`、`Template`、`TrimValues` |
| `scriptblock` | `ScriptBlockCommand` | `Language`、`Code`、`InputVars`、`OutputVar`、`TimeoutMs` |
| `goto` | `GotoCommand` | `TargetLabel` |
| `label` | `LabelCommand` | `Name` |
| `case` | `CaseCommand` | `Mode`、`Source`、`VariableName/Literal`、`PasteBack`、`KeepClipboard`、`OutputVar` |
| `buildlist` | `BuildListCommand` | `Name`、`Source/Lines`、`Separator`、`TrimItems`、`SkipEmpty`、`ElementType` |
| `readtext` | `ReadTextCommand` | `FilePath`、`OutputVar`、`MaxLines`、`SkipEmptyLines`、`TrimLines`、`ContinueOnError` |
| `readcsv` | `ReadCsvCommand` | `FilePath`、`OutputVar`、`Delimiter`、`OutputKind`、`HasHeader`、`MaxRows`、`ContinueOnError` |
| `getitem` | `GetItemCommand` | `SourceVar`、`Path`（可含 `{{变量}}`）、`OutputVar`、`DefaultValue`、`NormalizeNumber` |
| `window` | `WindowCommand` | `Action`、`TargetKind`、`Handle/Keyword`、`X/Y/Width/Height`、`ContinueOnError` |
| `sequence` | `SequenceCommand` | `Base`（Decimal/Octal/Hexadecimal）、`Start`、`Step`、`EndMode`（ByCount/ByEnd）、`Count/EndValue`、`Prefix/Suffix`、`UppercaseHex`、`OutputVar` |
| `getcolor` | `GetColorCommand` | `UseCursor`、`X/Y`、`Format`（Hex/Rgb/DecimalRgb/Bgr）、`OutputVar` |
| `password` | `PasswordCommand` | `CharKinds`（Digits/Upper/Lower/Special/Custom 可多选）、`CustomChars`、`Length`、`Count`、`ExcludeAmbiguous`、`EnsureEachType`、`OutputVar` |
| `textsnippet` | `TextSnippetCommand` | `SnippetId`、`SnippetName`、`Category`、`FallbackText`、`Method`、`TrimVariables` |
| `stop` | `StopCommand` | 无 |

随机密码工具窗口与 `password` 命令共用 `Core/PasswordGenerator.cs` 中的字符池、密码学安全随机与洗牌逻辑；`Length` 收敛到 4-128，`Count` 收敛到 1-1000，结果以 JSON 列表写入 `OutputVar`。

常用文本片段库保存在独立文件 `AppPaths.TextSnippetsPath`（`Data/TextSnippets.json`），由 `App/UserLibrary.cs` 统一读写；首次运行若该文件不存在，会自动从旧 `settings.json` 的 `TextSnippets/TextSnippetCategories` 迁移一次，并清空旧字段回写，避免设置文件膨胀。`App/TextSnippetProvider.cs` 实现 Core 的 `ITextSnippetProvider` 并注入 `ScriptEngine`，通过委托读取独立库，管理窗口修改后立即生效。`textsnippet` 命令优先按 ID、再按名称读取库中内容；未命中时使用命令内 `FallbackText` 快照，保证脚本可独立运行。

自定义代码模板库保存在独立文件 `AppPaths.CodeTemplatesPath`（`Data/CodeTemplates.json`），同样由 `UserLibrary` 读写并在首次运行时从旧 `settings.json.CodeTemplates` 迁移。

所有 JSON 应通过 `ScriptSerializer.ToJson` / `FromJson` 生成或解析。手写 JSON 时请确保 `type` 字段位于对象属性前部，否则 .NET 10 的多态反序列化可能失败。

### 条件类型

`ConditionKind` 支持：`Always`、`WindowTitleContains`、`ForegroundProcessContains`、`VariableEquals`、`VariableGreaterThan`、`ExpressionTrue`、`ClipboardContains`。字符串包含判断忽略大小写；数值相等按 `1` 与 `1.0` 视为相同处理。

## 8. 执行引擎

`ScriptEngine.RunAsync` 负责：

1. 按 `RepeatCount` 逐轮执行；每轮清空变量并初始化 `i = "0"`。变量字典使用 `OrdinalIgnoreCase`，变量名不区分大小写。
2. 遍历命令列表，跳过 `Enabled == false` 的命令。
3. `loop` 每轮写入索引变量并执行 `Body`（`Count <= 0` 同样按 100000 次上限处理）；`if` 根据条件执行 `Then` 或 `Else`。
4. `goto` 在当前命令块内查找同名 `label` 并跳转；未找到则把信号向上传递。
5. `stop` 终止整个脚本。
6. 每个命令执行后通过 `IRunProgress.Report` 更新运行状态窗与托盘提示。
7. 异常写入日志，不中断后续命令；取消通过 `CancellationToken` 传播。

`IInputInjector` 与 `IEnvironmentProbe` 是引擎与平台之间的抽象，便于脱离 Win32 做单元测试。实际实现分别位于 `QMScript.Native.InputInjector` 与 `ForegroundTracker`。

### 表达式与字符串

- `ExpressionEvaluator` 是递归下降求值器，仅做数值运算，不执行任意代码。
- 支持 `+ - * / %`、括号、一元正负号，以及 `abs/min/max/round/floor/ceil/sqrt/pow`。
- 变量可写成 `{{i}}` 或 `i`；结果用不变文化格式化，整数不带小数。
- `StringEvaluator.Concat` 将模板中的 `{{变量}}` 替换为变量值；默认 `TrimEnd()` 清理尾部空白，可通过 `TrimVariables` / `TrimValues` 关闭。

### 文本片段库与迁移格式

- 数据保存在 `AppPaths.TextSnippetsPath`：绿色版为程序目录下 `Data/TextSnippets.json`，否则为 `%AppData%\QMScript\TextSnippets.json`。`App/UserLibrary.cs` 负责读写，首次运行从旧 `settings.json` 迁移；恢复默认设置不会清除片段。
- `TextSnippet` 含 `Id/Category/Name/Content`；`TextSnippetProvider` 按 ID 优先、名称回退解析，向 Core 的 `ITextSnippetProvider` 提供内容。
- `SnippetBundle`（App/TextSnippet.cs）是批量迁移格式：`Version/Categories/Snippets`。`ToJson()` 用 `WriteIndented` + `UnsafeRelaxedJsonEscaping` 输出中文不转义的明文 JSON；`TryParse` 补齐缺失的 Id / 分类 / 名称，并把片段所属分类并入分类列表。
- 管理窗口支持整库批量导出 / 导入与剪贴板明文复制 / 导入。批量导入使用 `OpenFileDialog.Multiselect = true`，一次选择多个 JSON 文件后由 `ApplyImports(IEnumerable<string>)` 统一解析合并；导入可选“替换全部”或“按 Id 合并”。代码模板库同理（`CodeTemplateBundle` / `ApplyImports`，按名称合并）。文件对话框使用 `Microsoft.Win32.OpenFileDialog/SaveFileDialog`，因项目同时引用 WinForms，必须用显式 using 别名消除 CS0104。
- 属性面板的片段选择区用 `DockPanel`：按钮 `DockPanel.Dock="Right"`，`ComboBox` 填充剩余宽度，避免固定 Width 在窄列里把按钮挤出可视区。

### 结构化变量与路径语法

- 变量表仍是 `Dictionary<string,string>`（`OrdinalIgnoreCase`）。列表 / 二维数组 / 字典以 JSON 文本存入普通变量，保持与全部命令及脚本块的兼容。
- `DataValues` 负责构建 JSON、CSV 解析（支持引号包裹与 `""` 转义）与路径提取；`ParsePath` 把 `rows[0].name` 解析为索引 / 键序列。
- 路径语法在 `ScriptEngine.GetVar` 中实现：`{{list[0]}}`、`{{rows[1][2]}}`、`{{dict.name}}`、`{{rows[0].列名}}`。根变量名之后的 `[...]` 或 `.` 触发 JSON 提取；表达式与文本展开共用同一入口。
- `GetItemCommand.Path` 会先做 `StringEvaluator.Concat` 变量展开，因此循环里可用 `[{{i}}]` 动态取元素，结果存入普通变量供后续命令使用。
- 大小写转换由 `CaseCommand` 实现：Clipboard 源配合 `Ctrl+C`/`Ctrl+V` 处理目标程序选中文本；`IEnvironmentProbe.SetClipboardText` 经 UI 线程 Dispatcher 写剪贴板，避免 STA 问题。

## 9. 原生输入层

- `InputInjector` 使用 `SendInput` 发送按键扫描码、Unicode 字符与鼠标事件；换行会转成 Enter。`TextMethod` 枚举保留兼容，当前 `TypeText` 统一走 Unicode 注入。
- `HotkeyManager` 封装 `RegisterHotKey` / `UnregisterHotKey`，`HandleMessage` 根据 `wParam` 触发对应回调。
- `ForegroundTracker` 记录最近一个非自身前台窗口，供运行时“锁定目标窗口”使用；`EnsureTargetForeground()` 在回放前尝试恢复该窗口。
- `InputRecorder` 使用 `WH_KEYBOARD_LL` 与 `WH_MOUSE_LL` 钩子录制事件，最多缓存 20000 条；连续 3 个以上字母/数字会被合并为 `text` 命令，短于 30ms 的间隔不会生成 `delay`。
- `WindowManager` 实现 `IWindowManager`：`EnumWindows` 枚举可见顶层窗口、`EnumChildWindows` + `GetParent` 递归构建子控件树、`WindowFromPoint` 点选拾取最深层句柄、`SetForegroundWindow` 激活、`PostMessage(WM_CLOSE)` 关闭、`ShowWindow` 最小化/最大化/还原/隐藏/显示、`MoveWindow` 移动调整大小。支持按句柄（十进制或 0x 十六进制）、标题包含、进程名包含定位。工具窗口 `WindowPickerWindow` 提供树形展示、展开/折叠、筛选、鼠标拾取、复制句柄/类名与插入窗口操作命令。激活子句柄时通过 `GetAncestor(GA_ROOT)` 提升到根窗口，且不调用 `SW_SHOWNORMAL`，避免破坏最大化状态。
- `ScreenColorProbe` 实现 `IColorProbe`：用 `GetDC`/`GetPixel` 读取物理屏幕像素颜色，`GetCursorPixel` 读取光标处颜色；`GetColorCommand` 支持 Hex/Rgb/DecimalRgb/Bgr 四种格式并写入变量。`ColorPickerWindow` 使用 GDI `CopyFromScreen` 生成 9×9 放大预览，并以 80ms 定时器轮询光标位置实现实时跟随；鼠标悬停在工具窗口上（`IsMouseOver`）时冻结颜色，便于复制。`GroupManagerWindow` 管理脚本分组，`TemplateManagerWindow` 管理自定义代码模板；代码编辑器通过下拉框在光标处插入模板。`PasswordGeneratorWindow` 用 `RandomNumberGenerator.GetInt32` 从数字/大写/小写/特殊/自定义字符池取样并 Fisher-Yates 洗牌，支持长度、排除易混淆字符与每种类型至少一个。

## 10. 嵌入脚本块

### JavaScript

- 执行器：`JavaScriptScriptRunner`，基于 Jint 沙箱，不暴露 CLR 类型。
- 限制：`MaxStatements(200000)` 与 `TimeoutInterval`（至少 100ms）。
- 代码被包成：

```javascript
function __run() {
  // 用户代码
}
__run();
```

- `InputVars` 中的变量按字符串注入；`a + b` 是字符串拼接，需 `parseInt(a) + parseInt(b)` 才做数值加法。
- 代码块中的 `{{变量}}` 不会被替换；如需要变量值，请通过 `InputVars` 注入。
- 列表 / 二维数组 / 字典变量以 JSON 文本存入变量表，注入后需 `JSON.parse` 解析、`JSON.stringify` 写回；Jint 内置 `JSON` 对象可用，但不暴露文件系统与 CLR 类型，读文件请用 C# 代码块或内置 `readtext` / `readcsv` 命令。
- 变量名必须出现在 `InputVars` 中，否则脚本作用域里没有该变量。

### C#

- 执行器：`CSharpScriptRunner` + `--script-worker` 子进程。
- 主进程通过 stdin 发送 `ScriptWorkerRequest` JSON，worker 通过 stdout 返回 `ScriptWorkerResponse` JSON，编码均为 UTF-8 原始流。
- 代码被包成静态方法 `Run()`，预置 `using System; using System.Linq; using System.Text; using System.Collections.Generic;`。
- 用户代码不能写 `using` 或 `class` 声明；建议显式 `return`。
- 使用 Roslyn `CSharpCompilation` 直接编译到内存，引用来自 `Basic.Reference.Assemblies.Net90.References.All`，避免单文件发布下程序集无物理路径的问题。
- 引用集包含 `System.Text.Json` 与 `System.IO`，但用户代码不能写 `using`，需用全限定名：`System.Text.Json.JsonDocument.Parse(x)` 解析结构化变量，`System.IO.File.ReadAllLines(path, System.Text.Encoding.UTF8)` 直接读取文本文件 / CSV。
- `JsonSerializer.Serialize` 默认把中文转义为 `\uXXXX`（JSON 合法，`DataValues.GetByPath` 可正确还原）；需保留中文字面时传 `new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }`。
- 超时后主进程强制 Kill 子进程，防止死循环卡死界面；脚本块异常写日志，不中断主脚本。`CSharpScriptRunner` 用静态 `ActiveWorkers` 跟踪正在运行的 worker，菜单“文件 → 退出”调用 `KillAllWorkers()` 保证无残留子进程。

## 11. 新增一种命令

1. 在 `Models.cs` 中新增 `ScriptCommand` 子类并定义属性。
2. 在 `[JsonDerivedType]` 列表中注册新的 `type` 字符串。
3. 在 `ScriptEngine.ExecuteCommandAsync` 中增加 `case` 分支。
4. 属性面板基于 WinForms `PropertyGrid`，通常无需额外界面代码；若属性需要下拉候选，可仿照 `KeyNameConverter` 实现 `TypeConverter`。
5. 更新 `HelpWindow.xaml`、`使用说明.txt` 与 `examples/` 示例。

## 12. 验证清单

- `dotnet build QMScript.slnx -c Release` 与启动器构建均为 0 错误。
- 示例脚本均能由 `ScriptSerializer.FromJson` 正常解析。
- 运行三个示例：批量录入、变量运算、字符串拼接。
- 分别执行 JavaScript 与 C# 脚本块，确认结果写回 `OutputVar` 并可用 `{{OutputVar}}` 输出。
- 修改属性后，可视化树标题与 JSON 文本同步更新。
- 关闭主窗口后进程仍在、托盘图标可见、热键可运行脚本；托盘“退出”后进程消失。
- 发布 zip 解压后启动、关闭到托盘、重新打开、彻底退出均正常。

## 13. 常见问题

- **热键不生效**：检查是否被其他软件占用，属性面板会提示注册失败；避免使用 `Ctrl+Alt+S` 等常见组合。
- **脚本未运行**：确认脚本有命令且至少勾选一个脚本；未勾选时回退运行当前编辑脚本。
- **C# 脚本编译失败**：代码应写在方法体内，不要包含 `using` 或 `class`；变量名为合法 C# 标识符才会注入。
- **中文乱码**：C# worker 的 stdin/stdout 必须使用原始 UTF-8 流；不要改回 `Console.In` / `Console.Out` 默认编码。
- **XAML 解析异常**：XAML 属性值中的 `{` 需要 `{}` 转义；元素文本内容里的 `{` 可直接写；代码块中的 `<=` 要写成 `&lt;=`。
- **控件事件导致启动闪退**：XAML 里给 `IsChecked` 等属性绑定事件时，事件可能在 `InitializeComponent()` 期间、其他字段尚未赋值前触发，造成空引用；此类事件请在 `InitializeComponent()` 之后再绑定。
- **右侧属性面板被挤没**：`DockPanel` 中 `DockPanel.Dock="Right"` 的控件会先占用宽度，若剩下的 `TextBlock` 开 `TextWrapping="Wrap"`，窄列下会换成几十行，把 `Auto` 行撑高并让 `PropertyGrid` 所在 `*` 行高度归零。模板/按钮应放在独立的 `StackPanel` 行，且给属性宿主行设置 `MinHeight`。
- **发布时文件被占用**：先结束所有 `键鼠精灵.exe` 测试进程，包括托盘驻留实例。
