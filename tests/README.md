# QA 自测工程（SelfTest）

针对 `WingetManagerWpf` 的**逻辑层自测**：把被测工程的 `Core/`、`Models/`、`Services/`、
`ViewModels/`（外加 `Views/ListPresenter.cs`，它刻意不引用 WPF 类型）以 `<Compile Link>`
方式编进一个控制台程序，用手写断言验证与原版 Python 参考实现（`_ref/`）行为一致。

## 为什么这样设计

- **零 NuGet、传统 csproj、net48**：不引入任何测试框架，只引用 `System` / `System.Core`，
  在任何装了 VS2022（或 Build Tools，含 .NET 桌面开发工作负载）的机器上都能直接 msbuild。
- **不含 UI**：被测源码的 `Views/*.xaml`、`Controls/*.xaml`、`App.xaml.cs` 不参与编译，
  因此断言全部跑在无界面环境（CI / 沙箱）里。
- **golden 对照**：所有解析类用例（winget list 表格样本）都先用原版
  `_ref/services/winget_table.py` 的 `parse_list_output` 生成并验证过期望值，
  再硬编码进 `Program.cs`——断言的「期望值」就是原版行为，不是 QA 凭想象写的。
- **假仓储层**：T34/T35/T36 需要跑真实的 `PackageCatalog.BuildSnapshotAsync`（计数口径、
  日志文案、TTL 联动都在私有方法里），因此用 `Program.cs` 内的 `FakeWingetRepository`
  回放一段固定的 `winget list` 输出——**不启动任何子进程**，但走的是产品真实代码路径。

## 如何编译运行

**最省事的方式**（不需要装 VS）：

```bat
build-and-run.bat
```

这个脚本按顺序找两套工具链：VS 的 MSBuild → 系统自带 MSBuild 4.0 + `..\tools\build-deps`
里的 Roslyn 4.8 与 net48 参考程序集。编译成功后自动运行，退出码 0 = 全部通过。

> **实跑记录（2026-12-12 21:08，导出 HTML 审计 #1–#8 后）**：走 VS2022 BuildTools 分支真编译，
> `总计: 695 项断言, 通过 695, 失败 0`，退出码 0，编译 0 error / 0 warning（66 个用例，
> 无一空跑）。T18 由 17 → 34 条（色值 / 打印不依赖背景 / 架构标记 / 零命中兜底 / 空模板样式）。
> 原始输出见 `selftest-last.log`（由 `verify-once.bat` 落盘，UTF-8）。
>
> **待复跑（2026-12-12 晚，导出清单自动排除后）**：T18 +1（无排除项时不出折叠块）、
> T18b 13 → 16（重心从「运行库单独成节」改成「运行库被排除且进折叠块」——正文在前、折叠块在后——
> + 全被排除时的空页说明）、
> 新增 **T65**（10 条：四类各命中一次、厂商段不得误判、无清单时不猜重复），
> 总数 695 → 709（67 个用例）。
>
> **待复跑（本轮三处漏判修复）**：新增 **T66**（7 条：HRContextMenu→运行库、
> WebP 映像扩展→系统自带、Weixin→清单已含三条结构化原因断言，2 条计数、
> 1 条空模板 `HIDDEN_NOTE` 整句锚定（三条全隐藏 → 无折叠块），
> 1 条 PixPin 包键含 `pixpincontextmenu` 仍判 Keep/None 的误杀边界锁），
> 总数 709 → 716（68 个用例）。
>
> **待复跑（夸克网盘别名）**：新增 T67（4 条断言：不留在正文 / 进排除区 / `Reason=Duplicate`
> 按真实 arp 包键取结构化原因 / 清单无该包时仍 Keep+None 的反向边界锁）。别名表按**显式条目**
> 把中文显示名 `夸克网盘` 与末段 `quarkclouddrive` 归一到整标识符的规范 key
> `alibabaquarkclouddrive`（= `norm("Alibaba.QuarkCloudDrive")`，点号去掉后两段拼接）。
> 总数 716 → **预期 720**（69 个用例）。需再跑一次 `verify-once.bat` 确认。
>
> **待复跑（附加产物归主）**：新增 **T68**（22 条结构化断言：4 项按包键判 `Reason=Satellite`、
> 5 个主程序逐项验 `Keep`、新增原因计数与折叠块整元素锚定，以及六条误杀边界——主程序本身、
> 独立工具 `Office Toolbox Pro`、宿主缺失时 actionsserver 保留、孤立 Office 两项互相当宿主、
> aimgr 借名字里的 microsoft 365 冒充宿主、仅含裸 office/vs 的无关包当宿主）。
> 总数 720 → **预期 742**（70 个用例）。需先跑 `build-exe.bat` 重编 `dist\WingetManager.exe`，
> 再跑 `tests\SelfTest\verify-once.bat`。
>
> **待复跑（恢复脚本环境准备收敛为两步）**：删掉原 `[2/3] 安装 Windows App Runtime 1.8` 与
> `[3/3] 更新 winget 预览版`，新增 `[1/2]` 单独把 winget 自身升到最新稳定版
> （`winget upgrade --id Microsoft.AppInstaller`）。**自升级刻意排在 `winget upgrade --all` 之前**：
> 批量升级跑到 winget 自身那一步会整体中止（winget-cli #4283），后面的软件就都升不了；
> 该步失败多是 `0x80073d02`「包正在使用」而其实已装上（winget-cli #3377），故只提示不中断。
> 断言数 742 → **743**：T45 升级段 3 条换成 6 条（+3），T64 环境探测卫生原 #8 四条 + #10 四条
> 共 8 条换成 6 条反向断言（-2），净 +1。
>
> **待复跑（标题栏去掉 ⓘ 与竖分隔）**：关于入口只保留左侧导航栏，「关于」按钮与 18px 竖分隔
> 从标题栏移除，`Glyph.Window.Info` 字形资源随之删除；T41 的字形清单由 5 项减为 4 项。
> 断言数 743 → **742**（-1），用例数不变（70）。
>
> **实跑（2026-12-13 14:15，终审三条修复后）**：新增 **T55b**（7 条：`ExportCoordinator` 在
> 「已存在且被 `FileShare.Read` 独占」的目标上 commit 失败时，**失败的那一个也进回滚**；
> 回不动时如实报 `RollbackFailed` 而不是谎报「已全部恢复」，`.bak` 里是覆盖前的旧内容）、
> **T69**（35 条：反射读 `ExportProfiles` 的 6 张私有规则表 + `NameAliases`，按文法解析
> `tools/rebuild_uninstallable_html.py` 的对应常量，逐条比对条数与内容；
> `SATELLITE_HOST_RULES` 仍由脚本自己的 `cs_satellite_rules()` 比对，未在 C# 侧重实现）
> 与 **T70**（8 条静态哨兵：导出初始路径必须真的读回 `settings.ExportPath`，且只有清单确实落盘
> 才写回、导出成功后清缓存 —— 修掉「写了从不读」的断链，PRD P0-F.2）。
> 断言数 742 → **794**（73 个用例），`dotnet build -t:Rebuild` 后实跑 **794/794 PASS**、退出码 0。
>
> **历史**：2026-12-12 傍晚 678 项（set /p 提示补审后）；2026-12-12 早间 673 项（审计 #6–#10 后）；
> 2026-11-15 全面审计后 445 项（离线工具链）。
> 更早首次运行曾出现 3 条失败，逐条对照 `_ref/` 后确认是**用例期望值写错**，不是产品缺陷，已修正：
> ① `name:` 前缀只作用于紧跟的那一个词；② 保存用例期望串漏了 `.id`；③ 批量作用域用例缺一步重新全勾。


**手动方式**（装了 VS 的话）：

1. 打开 **Developer Command Prompt for VS2022**；
2. `cd /d WingetManagerWpf\tests\SelfTest`
3. `msbuild SelfTest.csproj /p:Configuration=Debug /nologo /v:m`
4. `bin\Debug\SelfTest.exe`
5. 检查输出末尾 `结果: PASS`；**退出码 0 = 全部通过，1 = 有失败断言**。

**编译器调不动时**（例如安全策略把 `dotnet` / `MSBuild.exe` 判成 LOLBin 直接拦掉）：

```bat
python ..\..\tools\cs_syntax_scan.py
```

语法级兜底扫描：括号与字面量闭合、语句终止符可疑行、方法签名重复（CS0111）、
`RunCase` 注册与 `Case*` 定义是否一一对应（CS0103）、`True`/`Equal` 的参数个数、
块作用域感知的变量重声明（CS0128/CS0136）、`#region`/`#if` 配对、非 void 方法有无 `return`。
**它不是编译器**：重载决议、泛型约束、隐式转换、可空性一概不查，只能证明「没有低级硬伤」，
过了也要补一次真编译。

**连 agent 那侧的执行通道都被策略封住时**，双击 `verify-once.bat`：它调 `build-and-run.bat`，
把编译与断言输出（UTF-8）整体写进 `selftest-last.log`，窗口里同步回显，退出码原样透传。
日志可以直接交给 agent 读，省掉手工复制几百行断言输出。

**恢复脚本的 `set /p` 输入判定**（剥引号 → 去空格 → 比首字符）跑一次：

```bat
python ..\..\tools\bat_prompt_matrix.py
```

它先要求模板里那三行清洗/判断都在（改模板时把宽容度改回去会直接 FAIL），再按 batch 语义
把 17 种输入（`Y` / `y` / `Y␣` / `yes` / `"Y"` / 空 / `N` / 中文 …）过一遍，并检查提示行 ≤80 列。

## 用例清单（表中为 T01–T37 早期用例；当前共 70 个用例，T38–T68 见 Program.cs）

| # | 用例 | 对应原版行为 |
| --- | --- | --- |
| T01 | DisplayWidth 中文/ASCII/空串/emoji/组合字符 | `_ref/services/winget_table.py:53 display_width` |
| T02 | 中文表头 winget list 解析（噪音行、`-` 分隔线、可用列） | `winget_table.py:100 parse_list_output` |
| T03 | 英文表头（Name/Id/Version/Available/Source）解析 | `winget_table.py:18 _HEADER_LABELS` |
| T04 | 表头缺失 → 按 2+ 空格兜底解析 | `winget_table.py:140 _parse_by_gaps` |
| T05 | 空输出 / null → 0 条且不抛 | `winget_table.py:100` |
| T06 | 带 BOM 的 UTF-8 解码后无 `\uFEFF` | `winget_cli.py` 输出解码（utf-8-sig 优先） |
| T07 | GBK(936) 字节解码 | `winget_cli.py`（cmd 代码页 936） |
| T08 | emoji 名称宽度=2 且代理对不被切半 | `winget_table.py` display_width + _split_row |
| T09 | IsReinstallable 只看源列 winget/msstore | `_ref/services/catalog.py:74 _is_reinstallable` |
| T10 | IsDependencyKeyword（19 词逐个命中 + 原版 15 词顺序不变 + 不误判） | `catalog.py:36` 关键词表 + `catalog.py:82` |
| T11 | IdKindOf：msix\ / arp\ / 其他反斜杠 / 普通 ID | `catalog.py:88 _id_kind` |
| T12 | Groups 三分组名称/顺序/归属 | `qt_app.py:1586-1590` 分组常量 |
| T13 | NormalizeWingetVersion（v 前缀 / unknown / 空） | `_ref/services/profiles.py:20` |
| T14 | BuildManifest：$schema、msstore 在前、Packages 只有 ID、WinGetVersion 数字开头 | `profiles.py:26 build_winget_manifest` |
| T15 | BuildManifest 空选择 → Sources 空数组不抛 | `profiles.py:26` |
| T16 | BuildRestoreBat：chcp 936 / --ignore-unavailable / %~dp0 / CRLF / 无孤立 \n | `profiles.py:95 _render_restore_bat` |
| T17 | BuildRestoreBat % 双写、basename 防目录穿越 | `profiles.py:83` |
| T18 | BuildUninstallableHtml：结构（DOCTYPE/meta charset/统计卡/筛选/搜索）、分节与计数、勾选 key、搜官网链接、排序、空集合 | 有意替换原版 `profiles.py:147`（清单改单文件 HTML） |
| T18b | HTML 清单：三类类型标签（商店应用 / 无独立安装包 / 源不可用）、说明文案、`& < >` 转义、内部路径不作为可见文本 | 同上 |
| T19 | WriteTextAtomic 覆盖写、无 .tmp 残留 | `_ref/core/fsio.py:17 atomic_write_text` |
| T20 | WriteJsonAtomic：无 BOM / 2 空格缩进 / 尾换行 / 中文不转义 | `fsio.py:40 atomic_write_json` |
| T21 | JSON 序列化↔解析回环（嵌套/中文/引号/反斜杠/换行/bool/null） | `json.dumps(ensure_ascii=False)` 等价 |
| T22 | JSON 解析容忍 BOM | `metadata.py:150`（read_text utf-8 留 BOM 的老文件） |
| T23 | 非法 JSON 抛 BadRequestException（含尾逗号不容忍） | `_ref/core/errors.py BadRequest` |
| T24 | SettingsStore 存取回环 + 损坏文件回退默认 | 原版 QSettings→JSON 等价语义 |
| T25 | SelectionStore 严格布尔（"false"/0/1 不是 true；"yes"/"1" 是） | `qt_app.py` isinstance(x,bool) + 老文件兼容 |
| T26 | SelectionStore 保存后为 `{"id": true}` 严格布尔 | `qt_app.py _save_selection` |
| T27 | RuntimeCache：严格 bool、schema 校验、损坏回退空 | `_ref/services/metadata.py:131 RuntimeCache` |
| T27b | RuntimeCache TTL：默认 90 天过期 / `0`=永不过期 / 坏时间戳当过期 / 未来时间算新鲜 / 过期不删条目不落盘 / `Put` 刷新解除过期 | 本轮改造 1（`WPM_META_TTL_DAYS`） |
| T28 | MetadataProbe.Analyze 四种判定（true/false/null/null） | `metadata.py:91 analyze_runtime_signal` |
| T29 | SearchQuery：id:/name: 限定、多词 AND、大小写不敏感 | `qt_app.py:742 _search_tokens` + `:758 _pkg_matches` |
| T30 | ListPresenter.Rebuild：三组顺序/空组不产出/折叠不丢行 | `qt_app.py` 分组渲染等价 |
| T31 | MainViewModel 批量勾选作用域（有筛选只动可见项；无筛选动全部可重装包） | `qt_app.py:1521 _scoped_packages` + `:1542` 注释语义 |
| T32 | NormalizeNewlines / JsonWriter 控制字符转义 | `fsio.py` newline="" 保 CRLF + json.dumps 转义 |
| T33 | CatalogCounts 双口径：`dependencies` / `dependencies_all` 两键都在、`all >= dep`、Counts=null 兜底 | 本轮改造 2（`docs/ARCHITECTURE.md` §CatalogCounts） |
| T34 | 计数口径端到端（假仓储回放 `winget list`）：1 可重装运行库 + 1 不可重装运行库 + 1 软件 → `Dependencies=1` / `DependenciesAll=2` / `Unsupported=1`，且等于分组行数 | 本轮改造 2（`PackageCatalog.BuildSnapshotAsync`） |
| T35 | 关键词命中诊断日志：次数降序 + 同次数词名字母序；无命中词文案原样；命中行数按 raw 行累加（同 ID 两行计 2 行） | 本轮改造 3（`FormatTopKeywordHits`） |
| T36 | TTL 与 PendingMetadataIds 联动：过期条目会重新核查，`ttl=0` 时老结论仍被采信 | 本轮改造 1 + `PendingMetadataIds` |
| T37 | AppConfig 元数据 TTL：四参构造兼容（默认 90）、五参、`CreateDefault`、`WPM_META_TTL_DAYS` 0~3650 与非法值抛 `ConfigInvalidException` | 本轮改造 1（`AppConfig.Load`） |

样本生成与验证脚本：开发机上的 `.workbuddy/checks/gen_cs_literals.py`（未随仓库发布；用原版解析器
验证期望值后输出 C# 字面量，`Program.cs` 中前四个解析样例常量即来源于此）。T33~T36 另外三份
`WingetListCounts` / `WingetListPlain` / `WingetListDuplicate` 是为计数口径新造的小样本，
不带 `-` 分隔线、走 `ParseByGaps` 兜底路径，期望解析结果同样按兜底规则逐行推演过。

## 不测什么

- `Core/ProcessRunner.cs`、`Core/SingleInstance.cs`：被编译进工程（无 UI 依赖，能通过编译
  本身就是一种检查），但**不运行**——需要真实子进程 / 命名管道 / Mutex / 桌面会话。
- WPF 层的**交互行为**（拖拽、动画、真实 DPI 缩放、多显示器）：工程可以离线编译（见
  `tests/SelfTest/build-and-run.bat`），但没有桌面会话可驱动 UI 自动化，因此这一层由
  `tools/qa_verify.py` 静态检查 + `docs/QA-REPORT.md` §6 的人工冒烟清单覆盖。

## 已知局限

1. 自测工程与主工程都能在本机离线编译（`build-and-run.bat` / `build-release.bat`），
   但本套件只覆盖**纯逻辑层**；WPF 层仍靠静态检查与人眼冒烟。
2. T31 用反射注入 `_packages`（私有字段）；若后续重构改字段名，该用例会失败——
   这是「防止行为悄悄变化」的哨兵，属预期。
3. GBK 解码用例（T07/T16/T17）依赖机器装有代码页 936（中文 Windows 必有）。

---

# UI 布局自测（tests/UiTest）

SelfTest 刻意不引用 `System.Windows`，所以「对话框切页后量到旧高度、底部按钮被裁」
这类纯布局 bug 只能靠人眼看——2026-12 连续两次出现。`tests/UiTest` 补上这一层：
STA 线程里凭空搭出与导出对话框**同构**的窗口树（560 宽、根 `Border` 带 18px 阴影留边、
矮表单页与高成功页交替显示、含折行文本），直接调被测的 `Controls/DialogSizer.cs`，
断言尺寸收敛，**不加载任何 XAML / 主题资源 / BAML**，也不显示窗口（离屏 `Measure`）。
U7 起这里还挂了一个纯逻辑用例：`Core/ExportPathPolicy.cs` 不碰 WPF，按源码链接进来
做**行为**断言——源码字符串里能 grep 到 `File.Exists` 并不代表判据用对了，这类语义缺口只能靠行为断言。

```bat
tests\UiTest\run.bat
```

18 项断言（7 个用例）：

| 用例 | 锁住什么 |
|---|---|
| U1 | 切页后按新页量高：窗口高度必须覆盖成功页内容（**去掉 `InvalidateMeasure` 时这条会量到旧的 188**，就是页面被裁的那个 bug） |
| U2 | 内容变矮时窗口跟着收缩，不留下一条空白 |
| U3 | 连续收敛 5 次高度完全一致（没有越量越高的累积误差） |
| U4 | 空内容走 `DialogSizer.MinHeight` 兜底，不缩成一条线 |
| U5 | 无 Owner 时居中直接跳过，不抛异常 |
| U6 | `DispatcherPriority.Loaded` 那一拍再量不改高度、回调仍在 UI 线程（锁导出对话框的防抖兜底） |
| U7 | 导出路径判据要求**文件真实存在**（只判目录会让旧版本遗留的 `D:\apps.json` 复活，2.19.0 因此把三产物写进了 D 盘根目录；改回只判目录时这条会红） |

**不覆盖**：实际长相、真实 DPI 缩放、完整点击流（扫描 → 勾选 → 导出 → 恢复脚本）。
那些仍走 `tools/qa_verify.py` 静态检查 + `docs/QA-REPORT.md` §6 的人工冒烟。
