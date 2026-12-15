# PdmsAddin

PDMS 插件。主要作用：

1. 在 PDMS 中批量生成轴测图
2. 将生成的 dxf 文件粘贴到指定的 dwg 底图中
3. 材料表解析与 Excel 输出
4. 文件生成统计（哪根管线出了几个文件）与 Excel 导出

## 界面

| 主界面（未选配置） | 已选配置 |
|---|---|
| ![主界面](docs/ui-preview-tab0.png) | ![已选配置](docs/ui-preview-selected.png) |

| 材料表页 | 配置目录为空 |
|---|---|
| ![材料表页](docs/ui-preview-tab1.png) | ![无配置](docs/ui-preview-noconfig.png) |

| 文件生成统计 |
|---|
| ![文件生成统计](docs/ui-preview-report.png) |

## 运行环境

| 项 | 说明 |
|---|---|
| 目标框架 | **.NET Framework 3.5** |
| 宿主 | AVEVA PDMS 12.1 SP4 |
| 界面 | WPF，由 WinForms `UserControl` + `ElementHost` 承载 |

> **不要升级到 .NET 4.x。** PDMS 12.1 SP4 的 `Aveva.*` 程序集是 `clr=v2.0.50727`，
> 插件一旦升到 4.x，PDMS 进程就加载不了。WPF 通过 `ElementHost` 挂在 3.5 上跑没有问题。

## 部署

`PdmsAddin.dll` 所在目录需要放齐：

| 文件 | 用途 |
|---|---|
| `PdmsAddin.dll` | 插件本体 |
| `MaterialHandle.exe` + 同目录依赖 DLL | 材料表解析、统计导出 Excel |
| `MergeDxfAndDwg.exe` | DXF 合并到底图 DWG |

后两者按 `PdmsAddin.dll` 的位置自动定位，**放在同一个目录即可，不需要配置任何路径**。
（`MaterialHandle.exe` 依赖 ClosedXML 等 DLL，必须整个目录一起拷，不能只拷 exe。）

## 构建

1. 克隆后先还原 NuGet 包（`packages/` 不入库）：
   - `MaterialHandle` 用 `packages.config`，需要 `nuget restore` 或让 VS 自动还原
   - `MergeDxfAndDwg` 用 `PackageReference`，会自动还原
2. `PdmsAddin` 引用了 `E:\AVEVA\Plant\PDMS12.1.SP4\` 下的 `Aveva.*`，编译机需要装 PDMS
3. XAML 编译还需要显式引用同目录的 `PMLNet.dll` 和 `ForeignLanguage.dll`，
   否则 WPF 标记编译器用 ReflectionOnly 加载 `Aveva.*` 时解析不了传递依赖，报 `MC1000`
4. `PdmsAddin.UiPreview` 是开发用的界面预览器：不装 PDMS、不进 PDMS 就能看界面：

   ```
   PdmsAddin.UiPreview.exe                      打开界面
   PdmsAddin.UiPreview.exe --config "<目录>"     指定配置目录
   PdmsAddin.UiPreview.exe --smoke              冒烟测试
   PdmsAddin.UiPreview.exe --shot out.png       渲染成 PNG
   ```

## 更新日志

格式参考 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)。

### [2.0.1] - 2026-12-15

#### 修复

- **合并后底图里的中文显示成 `\U+XXXX` 字面量。** AVEVA 导出的 DXF 用 `\U+XXXX`（文件层转义）存非 ASCII 字符，AutoCAD 读 DXF 会还原成汉字；但 ACadSharp 读 DXF 时不解码，把这 7 个字符当普通文本写进 DWG，打开就照字面显示（`\U+516D\U+89D2\U+5934\U+87BA\U+6813` 而不是 `六角头螺栓`）。现在复制文字实体后把转义还原成字符，`TextEntity` 和 `MText` 都处理
- **材料表导出时消息文件仍指向 `%PDMSUSER%\mess`。** 现在和出图一样指向 `<输出目录>\mess`，不再依赖 `%PDMSUSER%` 这个环境变量是否存在

### [2.0.0] - 2026-09-30

界面从 WinForms 全面重写为 WPF，并修掉了一批一直存在但被静默吞掉的问题。

#### 新增

**WPF 界面**

- 界面全部改为 WPF，由 WinForms `UserControl` + `ElementHost` 承载，PDMS 的 `DockedWindow` 集成方式不变
- 新增主题 `Wpf/Theme.xaml`：扁平化配色，按钮 / 输入框 / 下拉框 / 列表 / 选项卡 / 进度条 / 滚动条全部自绘
- 主界面重排：顶部标题栏（含当前项目名）→ 管线列表卡片 → 工具选项卡 → 底部状态栏（状态灯 + 进度条 + 百分比）
- 管线列表支持多选、计数徽标、空列表提示

**配置文件下拉菜单**

- 「OPT 配置」从「文本框 + 浏览」改为下拉菜单，直接枚举项目默认配置目录 `%<项目>iso%\std` 下的所有文件
- 目录不存在或没有文件时显示「无配置」并禁用
- 有文件时不预选，显示灰色水印「请选择配置」——避免像 `xxx - 副本.TXT` 这类文件被自动选中后**静默用错配置**
- 新增「刷新」按钮重新扫描；刷新时若原选中文件还在，会保留选择

**文件生成统计**

- 逐条管线统计本次出图产出了几个文件、各多大
  - 归因方式：出图前后对输出目录拍快照，新增的文件算这条管线的产出（不依赖 PDMS 的命名规则）
- 新增统计预览窗口：汇总表（序号 / 管线号 / 文件数 / 大小 / 状态）+ 选中管线的逐文件明细
- 生成完自动弹出，也可以点 ISO 工具页的「查看统计」再打开
- 可导出为真正的 `.xlsx`，两个工作表：`统计汇总`（按管线）、`文件明细`（按文件）

**开发用预览器**

- 新增项目 `PdmsAddin.UiPreview`：不装 PDMS、不进 PDMS 就能看界面
- 支持 `--smoke`、`--shot`、`--tab`、`--pick`、`--config`、`--paths`、`--checkopt`、`--checkplot`、`--checkconfig`、`--report-view`、`--report-window`、`--diag` 等模式

#### 变更

- **外部工具路径不再写死。** 原来硬编码 `C:\AVEVA\PdmsAddin\...`（目录名还是错的），插件装到别处就找不到工具。现在按 `PdmsAddin.dll` 自己的位置推同目录下的 `MaterialHandle.exe` / `MergeDxfAndDwg.exe`——DLL 在哪，工具就在哪
- **消息文件由插件接管。** 选项文件里常写死 `MessageFile "D:/PDMSISO/mess"`，目标机器没这个目录就会失败。现在插件在 `File` 命令**之后**重新指定到 `<输出目录>\mess`（首条 `OVERWRITE` 建文件，后续 `APPEND` 累积），配置文件不用改
- **单条管线失败不再中断整批。** 失败原因进统计表对应那一行，后续管线继续跑，状态栏汇总失败条数
- 配置目录、输出目录、底图路径不存在时弹「无该路径」提示，不再抛 `DirectoryNotFoundException` 堆栈
- 选中的选项文件里如果写死了本机不存在的目录（如 `D:\PDMSISO`），启动前提示「无该路径」并询问是否创建——不创建就干净中止，**不会先把输出目录清空再失败**
- 错误可见化：`$m` / `MessageFile` 等命令的结果会被检查，失败时弹出**确切的命令行 + PML 原始错误号文本**（形如 `(44,34) Directory not found for file ...`）
- DockedWindow 默认尺寸从 350×800 调整为 520×880

#### 修复

- **`$m` 路径没有加引号。** 文件名里只要有空格（例如 `0100-DXF - 副本.TXT`），PML 只会取到第一个空格之前的部分，等于选项文件根本没加载，随后报 `(33,193) Message file not set`。AVEVA 自己的宏一律带引号
- **UNC 网络路径被吃掉一个反斜杠。** 原代码 `optProjectPath.Replace(@"\\", @"\")` 是全局替换，把 `\\192.168.1.10\share\...` 变成 `\192.168.1.10\share\...`，直接读不到。改成只 `TrimEnd` 结尾多余的分隔符，开头的 `\\` 原样保留
- **选项文件里写死的目录缺失时 `$m` 中途失败。** `MessageFile` 往往在文件中段（`inch.TXT` 是第 76 / 共 242 行），一失败后面大半 ISODRAFT 选项都不生效，出图结果会静默地不对
- **`TextBox.Padding` 双重内边距。** WPF 的 `TextBoxBase` 会按 `Padding` 给文本偏移一次，模板里再算一次内边距，固定 `Height` 下文字只画得出上半截
- **统计把 `mess` 算成第一条管线的产出。** 消息文件恰好在第一条管线出图过程中产生，现在按前缀排除 `mess` / `transfer` / `cllength` / `cutpipelist` 等非出图文件
- `Command.Run()` 的返回值原来被完全丢弃，命令失败时界面上没有任何提示
- `GetProjectMessage()` 在环境变量未设置时会抛 `NullReferenceException`
- 选项文件里 UNC 写法（`\\server\share\mess`）的路径被 `TrimStart('\\')` 删掉两个反斜杠

#### 构建

- 新增 `.gitignore` 排除 `bin/` `obj/` `.vs/` `packages/`，并把已跟踪的构建产物、IDE 缓存、NuGet 包目录从仓库移除
- `PdmsAddin.sln` 加入 `PdmsAddin.UiPreview` 项目
- XAML 编译需要显式引用 `PMLNet` / `ForeignLanguage`，否则报 `MC1000`
