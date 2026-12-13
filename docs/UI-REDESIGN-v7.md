# UI 重构设计说明 — v7「任务目的地工作台」

> 状态：**定稿**（本次「推倒重新设计」需求的最终交付方案）。历史 v2/v5 说明见 `docs/UI-DESIGN.md` / `docs/UI-DESIGN-v5.md`；本文覆盖其导航与布局取舍。
> 目标：**保留全部核心功能与业务流程，零业务回归**，只重构信息架构、导航、布局、视觉、组件与交互。
> 兼容性：零新增 NuGet 依赖（`WingetManagerWpf.csproj` 零包引用不变）；`SelfTest` / `qa_verify` 守门不变；数据契约与三产物字节规则不动。
> 本方案所有结论均以实读代码核验；三处关键事实纠正见 §0。

---

## 0. 定稿前的事实纠正（与中途推测不同，直接决定实现成本）

| # | 推测 | 实读结论 | 影响 |
|---|---|---|---|
| 1 | 换字典 + `DynamicResource` 可运行时热切 | 全仓 **304 处 `StaticResource`、0 处运行时 `DynamicResource`**（唯一命中是 `Theme/Tokens.xaml:194` 的一句注释）。静态资源加载即固化 | 主题改为**设置项 + 重启生效**，不做运行时热切 |
| 2 | `StatCard` 可「搬运」到概览页 | `StatCard` **零引用**（仅定义 + `Metrics` 常量） | 概览统计卡需**新接**，不是搬运 |
| 3 | 设置页可做「重置配置」、清理缓存现成 | `AppConfig` 全是只读环境变量、无写入路径；`RuntimeCache` 只有 `Get/Put/Count` | 设置页只能「查看 + 引导」；「清理缓存」需**新增 `RuntimeCache.Clear()` API** |

---

## 1. 问题诊断（均有代码证据）

| # | 问题 | 证据 |
|---|---|---|
| 1 | 零应用级导航，5 类任务挤在 `⋯` 菜单 + 快捷键，新用户不可发现 | `MainWindow.xaml` 命令条 `ViewHost` 右侧溢出菜单 |
| 2 | 命令条过载：搜索 + 分类四态 + 视图三态 + 扫描 + `⋯` 同排，两个正交维度混排 | `MainWindow.xaml:173-250` |
| 3 | 巨型 code-behind ≈2960 行，展示与业务纠缠 | `MainWindow.xaml.cs:1486`、`MainWindow.V3.cs:743`、`ExportDialog.xaml.cs:730` |
| 4 | 核心产出（导出）被降级为模态两页切换，无独立空间与历史 | `ExportDialog` FormPage / SuccessPage |
| 5 | 错误态单薄：ScanFailed / NoWinget / Cancelled 仅状态条文案，恢复动作与现场脱节 | `Core/Strings.cs:63-65`、三对话框 |
| 6 | 层级靠颜色不靠结构：单一 `ListCard` + 非虚拟化 `SectionsHost` | `MainWindow.xaml:263-289` |
| 7 | 主题名实不符：仅两套浅色字典却处处注释「换主题」 | `App.xaml:11-14`、`Tokens.xaml` 多处注释 |

---

## 2. 信息架构与导航

三条核心任务流：
1. **首次使用**：确认 winget → 理解价值 → 扫描
2. **日常重装**：扫描 → 筛选 → 勾选 → 导出 → 恢复
3. **排查失败**：失败 / 无 winget → 诊断 → 重试

落地为 **5 个一级目的地**：

| 目的地 | 角色 |
|---|---|
| **概览** | 新用户入口，价值说明 + 主扫描 CTA + 统计 |
| **软件清单（默认主页）** | 高频主作业：搜索 / 分类 / 视图 / 勾选原地完成 |
| **导出中心** | 核心产出：目录 / 前缀 / 三产物 / 成功记录 |
| **设置与诊断** | winget 状态 / 数据目录 / 缓存 / 日志 |
| **帮助与关于** | 引导 / 快捷键表 / 关于 |

导航切换**不打断主作业**（清单状态跨页保留）。关键取舍：导航只承载**任务目的地**，**不把「软件 / 运行库 / winget 不支持」做成导航项**——它们仍是清单页内的分段器，因此没有犯 `docs/ui-v3/UI-DESIGN-v3.md §2` 所否决的错误。历史 v3 §2 曾否决左侧导航（单一对象、白吃 200px），但本次需求明确要求「重新规划信息架构与导航方式」，属更高优先级的新决策，**覆盖历史取舍**；≤1040px 时 NavRail 收窄折叠以回应宽度担忧。

---

## 3. 关键页面设计

| 页面 | 目标与布局 | 迁移来源 |
|---|---|---|
| **概览** | 新用户 30 秒懂价值。上次扫描时间 + 主扫描 CTA、4 张统计卡（总数 / 可重装 / 已选 / 不支持）、最近导出入口、快捷任务 | 统计卡**新接**（`StatCard` 原零引用）；扫描按钮从命令条升级为主 CTA，清单页保留入口 |
| **软件清单** | 高频主作业：搜索（130ms 防抖，`id:` / `name:`）+ 分类四态 + 视图三态同区，分组列表 + 浮动选择条 + 状态面板 | 继承原命令条 + 内容区；两分段器归位，维度不变 |
| **导出中心** | 让核心产出可追溯：输出目录 / 前缀、三产物勾选（json / bat-GBK / HTML）、内联成功卡、最近产物 | `ExportDialog` 两页切换 → 常驻表单 + 内联成功，取消页切换；保留 busy 遮罩 |
| **设置与诊断** | 排查集中：winget 状态 + 引导、数据目录入口、缓存条目数、**清理缓存（需新增 API）**、日志查看 + 复制 | `WingetGuideDialog` → 页内引导；`DataDirText` / `LogBadgeButton` → 可点卡 |
| **帮助与关于** | 引导 / 快捷键表 / 关于三 Tab，隐藏快捷键变可见表 | `AboutDialog` → 页内 |

**模态处置**：
- **页面化** = 三个对话框（About / WingetGuide / Export）。
- **保留模态** = 清缓存 / 覆盖产物等瞬决确认（仍用 `DialogChrome`）。
- **导出互斥不可丢**：`ExportDialog.xaml.cs:24-27` 明确模态是为防两条链同写一个 bat。页面化后由 `IBusyGate.IsBusy=true` 统一实现「锁定导航 + 禁重复导出 + busy 遮罩 + 禁相关快捷键」。

---

## 4. 视觉风格系统

两层解耦：**Palette（浅 / 深各一份原值）→ Semantic（控件只引语义层）**。

| 原令牌 | 语义令牌 |
|---|---|
| `Brush.Bg / Card / Band / Bar` | `Surface.Canvas / Card / Band / Raised` |
| `Text / Muted / Muted2 / Muted3` | `Text.Primary / Secondary / Tertiary / Disabled` |
| `BrandSolid` | `Accent.Base` |
| （新增） | `State.Success / Warning / Error / Info` |

- 弃用 `Brush.AccentGradient`（已退役实色）、`Brush.CheckLine` 并入 `Border.Strong`。
- 字号收 5 档、圆角收 4 档、间距统一 4px 栅格。
- **状态色不单独承载语义**：必须配图标 + 文字。
- 禁用态用文字色 + 40% 透明，不改结构；焦点环所有可聚焦控件统一且**禁止移除**。

---

## 5. 组件层级与交互反馈

- **Shell 层**：AppShell / NavRail / TitleBar(48) / StatusBar(34)
- **Page 层**：5 个 Page，只做布局编排与状态分发，不写业务
- **领域层**：ScanLauncher（六态）/ InventoryList / SelectionBar / ExportForm / DiagnosticsPanel / LogViewer / 状态三件套（补 `ErrorStatePanel`）
- **基础层**：现有 8 个自绘控件 + `DialogChrome` / `DialogSizer` + `Styles.xaml` 基础样式

**反馈规范**（全部沿用现网已验证节奏，零回归）：
- 扫描即时切 Scanning + `MiniProgress`；首扫 `SkeletonPanel`；**不全局遮罩**（只读操作不阻塞）
- 搜索沿用 130ms 防抖；勾选计数沿用 400ms 合并
- Toast 沿用 2200ms 且排队不叠加
- **保留单快照撤销**（5.2s / Ctrl+Z / 覆盖 4 类减少勾选），页面化后仍全局跨页可用
- 大批量警告用 `CountPill` 就地显示，不弹窗

---

## 6. 空 / 异常状态矩阵

| 触发 | 表现 | 动作 | 现状位置 |
|---|---|---|---|
| 首启无缓存 | 骨架 +「正在准备」 | 等待 / 扫描 | Boot / `SkeletonPanel` |
| 无 winget | 诊断页顶部红卡 + 引导，清单扫描按钮禁用 | 按引导安装 / 重测 | NoWinget（原独立模态） |
| 扫描中 | 进度 + 骨架，可浏览旧数据 | 等待 / 取消 | Scanning |
| 扫描失败 | **就地** ErrorPanel「已保留上次数据」+ 原因 | 重试 / 诊断 | ScanFailed（原仅状态条） |
| 扫描取消 | 状态条提示 + 旧数据保留，无错误面板 | 重扫 | Cancelled |
| 搜索无命中 | EmptyState「没有匹配」+ 清除筛选 | 清空 | `VisibilityQuery` 空结果 |
| 空勾选 | 导出按钮禁用 +「请先勾选」 | 去清单 | SelectionBar / ExportForm |
| 全不可重装 | 释义空态 + 看其他分类 | 切分类 | 分类四态 |
| 导出中 | busy 遮罩 + 导航锁 + 进度 | 等待 | 新增（原模态天然阻塞） |
| 写入失败 | **整体回滚** + 原因 + 重试 + 输出目录链接 | 重试 / 日志（Ctrl+L） | `AtomicFile` 已具原子写基础 |
| 回滚自身失败 | **最高严重级**错误卡「部分文件可能已改变，请检查」+ 输出目录链接 + Ctrl+L 日志入口 | 检查 / 日志 | 新增 |
| 配置损坏 | 启动进诊断页醒目告警「已用默认设置」，不阻断 | 查看 | 原走异常无处理 |

> 须区分「失败保留旧数据」与「无数据」两套文案，避免误导。

---

## 7. 响应式适配

对齐现有契约：默认 **1240×880 / 最小 960×600**（撤销 <720 档——与 `Metrics.MinWidth=960` 冲突）。

三档 `LayoutState`：**Wide ≥1240 / Medium 1040–1240 / Compact 960–1040**。
- 边距固定 16，**只压缩不隐藏**：搜索 340→220→180、重扫收图标保留 tooltip、分段内边距 10→7
- 复用现有 `PackageRowControl.SetCompact`（`:157`）
- 用 `SizeChanged` 写 VM 的 `LayoutState`，XAML 用 `DataTrigger` 改列宽与次要列 Visibility，Converter 仅 `IValueConverter`
- <960 的底部导航归三期；DPI 沿用 PerMonitorV2；字号 0.5 倍数；125% / 150% 复核 1.5px 焦点环与 1px 描边

**快捷键作用域**：
- **清单页专属**（仅清单页活跃才生效）：`Ctrl+F` / `Ctrl+A` / `Ctrl+Shift+A` / `Ctrl+I` / `Ctrl+Z` / `Ctrl+E` + 上下键
- **全局**：`F5` 重扫、`Esc` 逐层返回、`Ctrl+1~5` 切页、`Ctrl+L` 打开日志文件外部查看器
- `Esc` 四级优先级：① 关当前浮层 / 菜单 → ② 有搜索词则清空搜索 → ③ 退出批量态 → ④ 返回软件清单主页；**busy 期间 Esc 不可关**
- 保留 `OnPreviewKeyDown`（`:1086-1090`）的 `focusedTextBox` 预览判断，防 TextBox 吃掉 `Ctrl+A`
- `Ctrl+L` 保持原语义「打开日志文件外部查看器」，**不与导航合并**（保护快捷键肌肉记忆）

---

## 8. 代码文件与实现范围

### 8.1 架构底座（同时修三个结构债）
- 组合根从 `MainWindow.xaml.cs:96-105` 迁到 `App.xaml.cs:115` 的 `AppServices`
- `IMainShell.cs:42` 拆为 `IAppShell` / `INavigationService` / `IDialogService`
- 行从 `PackageRowControl.Bind(Package,bool)` 改为可绑定 `PackageRowModel`

### 8.2 逐文件动作表

| 动作 | 文件 |
|---|---|
| **修改** | `App.xaml:17`（主题字典锚点）、`App.xaml.cs:115`（组合根）、`.csproj`（Page/Compile 项）、`MainWindow.xaml(.cs)`（抽壳，迁列表 / 导出逻辑）、`MainWindow.V3.cs`（迁分段器 / 选择条 / Undo / Toast）、`ListPresenter.cs:148`（加 `BuildRows` 兼容 SelfTest）、`ThemeLookup.cs:124`（画刷现取）、`MainViewModel.cs:1686`（瘦身 + `BuildRowModels`，保持无 `System.Windows*`）、`Theme/Tokens.xaml` / `Theme/Styles.xaml`（令牌映射；`Styles.xaml:762` **保留**）、`Models/ExportResult.cs`（新增四态枚举与五字段）、`Services/ExportProfiles.cs`（拆 `BuildPayload()` 纯函数 + `WriteAll()` 薄 wrapper） |
| **新增** | `Views/Shell/`：`AppServices.cs`、`NavigationService.cs`、`ThemeService.cs`；`Views/Pages/`：`PackagesPage` / `ExportPage` / `AboutPage` / `WingetGuidePage`（含 `.xaml.cs`）；`ViewModels/`：`PackageRowModel`、`GroupHeaderModel`、`ExportViewModel`、`INavigationService`、`IThemeService`、`IBusyGate`、`IUndoService`；`Models/NavigationRequest.cs`；`Services/ExportCoordinator.cs`（迁 `ExportDialog.cs:259-409` 落盘编排，WPF-free）；`Theme/Tokens.Dark.xaml`；**`RuntimeCache.Clear()`（补缓存清理 API）** |
| **重写** | `PackageRowControl`、`GroupHeaderControl`、`StickyGroupHeader`（绑 Model；吸顶头独立常驻不回收） |
| **降为薄壳 / 删** | 三 Dialog 降薄壳稳定后删；`GroupSectionControl`（扁平化后无嵌套容器） |

> 注：上表 `ThemeService.cs` / `IThemeService.cs` / `Theme/Tokens.Dark.xaml` 为 S0–S5 阶段规划的新增件；**后续按产品决策移除主题切换，界面固定浅色，详见 §16**。
| **零改动** | `Models/*`（`ExportResult` 除外）、`Core/*`、其余 `Services/*`——数据契约与三产物字节规则不动 |

### 8.3 关键陷阱（必须遵守）
> `SelfTest.csproj` 用 `ViewModels\**` / `Services\**` / `Models\**` / `Core\**` 通配链接源码。**任何含 `System.Windows` 的新类放进这四个目录，都会让控制台自测编译失败。**
> 因此：`ThemeService` / `NavigationService` 的 **WPF 实现必须放 `Views/Shell/`**，接口放 `ViewModels/`；`ExportCoordinator` 保持 WPF-free。

---

## 9. 分阶段路线（每阶段可独立验收 / 回滚）

统一自保：`qa_verify` 维持 `0/0/2`、SelfTest 源码级编译通过、单阶段原子提交、C# 7.3 语法守门。

| 阶段 | 产出 | 回滚点 | 状态 |
|---|---|---|---|
| **S0** 纯逻辑底座 | 只加接口 / RowModel / Coordinator + 扩测试，不动旧行为 | 删新增文件 | ✅ 完成 `e2ef33f` |
| **S1** 组合根迁移 | `AppServices` 上线，MainWindow 留旧 ctor 委派 | 恢复 `App.xaml.cs:115` | ✅ 完成 `8814287` |
| **S2** 行可绑定化（**不虚拟化**） | 行/组头由可绑定模型驱动，截图逐像素等价 | 控件 `RowModel`/`HeaderModel` 绑定退回 `Bind()` | ✅ 完成（见 §15，采用就地绑定，不搬文件） |
| **S3** 虚拟化 + 常驻吸顶头 | 开关默认关，800 行不卡后开启 | 关开关回 S2 | ⏸ 首期不做（§11） |
| **S4** 导航页面化 | 5 目的地上线，Dialog 留薄壳；Esc / 互斥 / Ctrl+E 全回归 | 薄壳切回 `ShowDialog` | ✅ 完成 `b8f80a1` |
| **S5** 主题 + 响应式收尾 | ~~Dark 字典 + 设置重启生效~~ → **固定浅色**（主题切换于 §16 移除）+ LayoutState + 文档 | 恢复 Dark 字典与 ThemeService | ✅ 完成（切换已按需求移除） |

**首期 S0–S2 做到业务流程零回归**；S3–S5 为增量能力。

---

## 10. 验证策略

- **SelfTest（本机唯一可编译验证）**：新增导航栈 push/pop/参数传递、RowModel 投影与 `VisibilityQuery`/`SearchQuery` 一致性、导出前置 `CanExport=false`、`IBusyGate` 锁状态、`IUndoService` 单快照跨页、`ExportCoordinator` 原子写回滚（临时目录，复用 `CaseAtomicText/CaseAtomicJson/CaseAtomicFileLockedTarget` 先例）、Token 键集合相等；守门用例 `CaseSettingsStore` / `CaseSelectionTruthy` / `CaseRuntimeCacheTtl` / `CaseBuildManifest` 必须全绿。
- **qa_verify 扩 6 项**：Binding Path 与 VM 属性/DP 一致、DP 注册与 XAML 用法匹配、资源键策略、~~**Q3 改为 Light/Dark 令牌键集合相等（COLORS-PARITY）**~~（§16 移除主题切换后该检查已删）、架构纪律（`ViewModels/**` 出现 `System.Windows*` 即 MAJOR、`MainWindow` ctor 直接 new 服务即 MAJOR）、`x:Class`↔csproj 一一对应、新 Page 事件处理器存在性。
- **真机手工清单（有编译器时）11 项**：首扫 / 取消、0/1/N 勾选导出、三态切换、`id:` / `name:`、分组折叠 + 吸顶、全套快捷键、960 窄窗、DPI 125%/150%、导出中重复点击、关闭时扫描中、第二实例唤起。

---

## 11. 不做的取舍

**首期不做**：
1. **行虚拟化**——v3 §14.2 就地折叠已把整表重建 267ms 降到 4.5ms，主要卡顿已解；虚拟化与吸顶 / 折叠 / 选择条留白 / 焦点索引全面耦合，故推到 S3 且默认关。若做须守 4 条硬规范：吸顶头常驻不回收、选择条 64px 留白仍生效、折叠就地改 Visibility、焦点用稳定 `Package.Key`。
   **2026-12-13 判据 + 结论**：`RebuildList` 带 `Stopwatch`，≥30ms 才写一行 `列表重建 N ms / M 行` 到 `app.log`。
   真机实测（110 行）拿到 **93–120ms**，远超 80ms 判据；插桩分三段：实例化 69–73ms / 渲染绑定 14–21ms / 挂树 3ms。
   据此先做了两条低风险改动（不动布局模型）：行控件按包键池化（`_rowPool`）+ 折叠组懒实例化（`_pendingRows`），
   同机同数据降到 **42–44ms**（冷启动首建 124ms，池空时躲不掉）。**虚拟化继续不做**：500 行量级按 0.2ms/行 的
   渲染成本估 120–150ms，真要支持那个规模时先做「增量复用 + 分页/搜索收敛」，虚拟化仍是最后一步。
2. **运行时实时换肤**（见 §0 事实纠正 1）。
3. **MVVM 框架 / 图标库**（零 NuGet 硬约束）。
4. **多步撤销栈**（保留单快照）。
5. **列定制、<960 底部导航**（三期）。

---

## 12. 终裁记录（设计收敛的三处冲突点）

| 冲突 | 终裁 |
|---|---|
| 左侧导航 vs v3 §2 否决 | **保留 5 目的地**。本次需求「重新规划信息架构与导航方式」覆盖历史取舍；导航只切任务、不把软件 / 运行库做成导航项；窄窗折叠回应宽度担忧 |
| `Ctrl+L` 语义 | **保持全局「打开日志文件外部查看器」**，不改语义、不与导航合并（保护肌肉记忆）。中途「导航到设置页聚焦日志」的版本作废 |
| `Esc` 优先级 | 四级：关覆盖层 → 清搜索词 → 退出批量态 → 返回主页；busy 期间不可关。中途「有词清词 / 无词关页」的两级版本作废 |

**导出事务双层边界（终裁）**：
- **内容生成失败**（如文件名 GBK 编不进）→ 沿用现网策略（`RestoreScriptMissing` + `Warnings`），**不回滚、不进新状态**（`CaseRestoreScriptMissing:1699` 守住这条已实装规则，核心流程零回归）。
- **仅落盘事务**（prepare→commit→rollback）→ 走四态契约 `Succeeded / StagingFailed / CommitFailedRolledBack / RollbackFailed`。回滚语义精确为「恢复到导出前状态」：原本存在 → 写回原字节；原本不存在 → 删除新建文件；未提交 → 只清 `<target>.<guid>.tmp`；混合逐目标处理。写回 / 删除后**回读校验**通过才算 `RolledBack`，否则升级为 `RollbackFailed`（最高严重级）。
- 三产物先全部写 `.tmp`（`Core/AtomicFile.cs:28/79/123`），再逐个 `Replace`（`:134`）；`ExportCoordinator` 编排多文件事务（AtomicFile 只有单文件原子写）。

---

## 13. 实现记录（与设计稿的偏差，均已落地）

| 项 | 设计稿 | 实际实现 | 原因 |
|---|---|---|---|
| `AppServices` 位置 | `Views/Shell/` | **`Services/AppServices.cs`** | 它本身零 WPF 依赖；放在 `Services/` 才能被 `tests/SelfTest` 的通配链接编译进来，顺带守住「Services 层不得引 WPF」的纪律 |
| 清单页形态 | `Views/Pages/PackagesPage`（搬出 1000+ 行 code-behind） | **就地宿主**：清单仍在 `MainWindow` 内容区，导航切 `ListSession` / `PagesHost` 的 Visibility | S2 未做时的最小可行方案。搬迁是无视觉收益的纯机械动作，在当前**无编译器**环境下盲搬 1500 行风险极高；两段内容已下沉到独立 Grid（`CommandBar` / `ListSession`），后续搬迁只需移动这两个块及其事件方法 |
| 四页数据 | 绑定 `MainViewModel` | **`ShellSnapshot` 只读快照 + 事件回调** | 页面不该能反向调业务；快照是纯数据类，可被自测直接构造 |
| 主题生效时机 | 启动期选字典 | `App.OnStartup` 里 `ThemeService.Apply` **重装 `Application.Resources` 的 MergedDictionaries**（先令牌后样式） | `App.xaml` 的字典在 `InitializeComponent` 时就解析完了；只有清空重装（此时还没有任何窗口）才能让 `Styles.xaml` 里的 `StaticResource` 重新绑定到新令牌 |
| 响应式 | VM 的 `LayoutState` | `ViewModels/LayoutState.cs` 枚举 + `MainWindow.UpdateLayoutState()` | 阈值放 `Core/Metrics`（`LayoutWide=1240` / `LayoutMedium=1040`），行密度仍走既有 `NarrowWidth=1080`，两套阈值互不干扰 |
| qa_verify 扩展 | 6 项 | 新增 **COLORS-PARITY**（浅/深令牌键集合逐键相等） | 这是换主题唯一能在无编译器环境下自动验证的契约；其余 5 项（绑定路径、事件处理器、x:Class↔csproj、分层纪律、资源键）已由既有检查覆盖 |

### 未做项与条件

- ~~**S2 行可绑定化**~~：**已在 S2 完成（见 §15）**，采用就地绑定方案，不搬文件。
- **S3 行虚拟化**：`§11` 已定为一期不做（与吸顶 / 就地折叠 / 选择条留白 / 焦点索引全面耦合），默认关的开关也未引入。

### 验证边界（已升级：从「只做静态验证」到「真编译 + 真运行」）

S1 / S4 / S5 落地时本机没有可用编译器，当时只做了静态验证。**后续已打通真编译链路（见 §14），验证边界随之升级**：

| 项 | 状态 |
|---|---|
| 编译 | ✅ `dotnet build` 0 error / 0 warning（`tools/pack-sdk` 旁路工程，等价于主工程） |
| 自测 | ✅ `tests/SelfTest` **610 / 610 断言通过**（含 S0 新增 T54–T62） |
| 静态校验 | ✅ `tools/qa_verify.py` BLOCKER=0 / MAJOR=0 / MINOR=2（两条为 `Styles.xaml` 模板 namescope 内良性重名） |
| 令牌同构 | ✅ COLORS-PARITY 逐键相等 |
| 真机 UI | ✅ 五页全部实截验证：概览 / 清单 / 导出中心 / 设置诊断 / 帮助关于；导出对话框（Ctrl E）与 `DialogChrome` 模板化后正常渲染 |
| 启动冒烟 | ✅ 便携模式启动 → 扫描 111 项 → 元数据核查 → 正常退出 `exit=0`，日志零 WARN / ERROR |

仍未覆盖的一项：**Ctrl 1~5 的实际按键**。自动化注入环境里 `Ctrl+A`、`F5`、`D1`（单独按）都能到达窗口，唯独 `Ctrl+<数字>` 只到达 `LeftCtrl`、数字键事件丢失——这是输入注入/输入法的限制，不是代码路径问题（同一入口已用 `聚焦导航项 + 空格` 的真实键盘激活验证通过：`OnItemClick → ApplyDestination`）。**上机时请手工按一次 Ctrl 1~5 确认**；若发现被输入法吞掉，可把快捷键改为 `Ctrl+Shift+1~5` 或 `Alt+1~5`（只需改 `OnPreviewKeyDown` 一处分支 + 帮助页与导航脚注文案）。

---

## 14. 打包链路（真编译）与它揪出的三个真实缺陷

### 14.1 为什么需要旁路工程

`WingetManagerWpf.csproj` 是 legacy 非 SDK 工程。`dotnet msbuild` 能编 C#，但**不跑 WPF 的 markup compile**，于是所有 `x:Name` 生成字段缺失 → 353 个 `CS0103`。仓库原有的 `build-release.bat` 依赖 VS MSBuild 或 `tools/build-deps` 离线工具链，本机两者都没有，只有 .NET SDK。

`tools/pack-sdk/Pack.csproj` 用 SDK 风格工程 + `UseWPF` + `TargetFramework=net48` 重新 glob 同一批源码 / XAML / 资源，让 markup compile 正常执行，产出与主工程等价的单文件 exe。**主 csproj 一行未改**。

要点（都是踩过的坑，改动时别丢）：

- `Assets\app.ico` 与 `Templates\*.tmpl` 在工程目录外，必须显式给 `Link` / `LogicalName`，否则资源逻辑名退化成裸文件名 → 运行期 `XamlParseException: 找不到 assets/app.ico`、导出模板取不到。
- `GenerateSupportedRuntime=false`，否则 al.exe 会附带 `WingetManager.exe.config`，绿色版就不是单文件了。
- `GenerateAssemblyInfo=false`：源码里有自己的 `AssemblyInfo.cs`。
- 每次构建先清 `obj/`：残留的 `*.g.cs` 会让**已删除的 `x:Name` 继续存在**，正好掩盖本节的三类缺陷。

### 14.2 真编译揪出的三个缺陷（静态验证全部漏过）

| 缺陷 | 症状 | 根因 | 修复 |
|---|---|---|---|
| **`ThemeLookup` 找不到** | 3 个 `CS0103` | `MainWindow.V3.cs` 少 `using WingetManagerWpf.Controls;`（`ThemeLookup` 在这个命名空间下，而 `MainWindow.xaml.cs` 有、分部类文件没有） | 补 using |
| **`DialogChrome` 内 `x:Name` 全部失效** | `MC3093` 重复名 + **运行期字段为 null**（对话框一加载就空引用） | `DialogChrome` 是 `UserControl`，三个对话框把正文塞进它的 `Body` 属性。`UserControl` 的 `Content` 会**另起 namescope**，正文里的 `x:Name` 注册不到对话框的 `.g.cs` | 改为模板化 `ContentControl`（`Content` 不进 namescope），模板搬进 `Theme/Styles.xaml` 的 `Style TargetType="controls:DialogChrome"`；删除 `DialogChrome.xaml`，csproj 去掉对应 `Page` 与 `DependentUpon` |
| **自测缺 `ContainsLogLevel` 辅助** | 自测编译失败 | 早前编辑时把该断言辅助方法弄丢，调用点还在 | 补回方法 |

第一条和三第条是纯遗漏；第二条是**结构性**的，静态校验（XML 可解析、x:Class 对应、事件处理器存在）不可能发现——它只在 markup compile 与运行期同时暴露。这也是"能不能真编译"这件事本身的价值。

### 14.3 怎么打包

```
build-exe.bat            # 只用 .NET SDK，不需要 Visual Studio
build-release.bat        # 原路径：VS MSBuild 或 tools\build-deps 离线工具链
```

`build-exe.bat` 会：前置检查 exe 未被占用 → 清 `obj/out` → `dotnet build -c Release` → 只把 `WingetManager.exe` 复制进 `dist\` → 依赖泄漏检查（`*.dll` / `*.config` / `*.pdb` 出现即告警）→ 打印 SHA256。

产物：`dist\WingetManager.exe`，**386,048 字节，单文件，零依赖**，目标机只需 .NET Framework 4.8。`dist\SHA256SUMS.txt` 记录校验和。

**确定性构建已验证**：同一源码两次独立构建产出字节完全一致的 exe（`711E4BD5…C971`），可用于校验分发文件是否被篡改。

### 14.4 便携模式的数据位置

exe 同级的 `Data\`（`selection.json` / `metadata-cache.json` / `settings.json` / `logs\app.log`）与 `Export\`。打包脚本刻意**不**清空 `dist\`——那会连用户勾选一起删掉。

---

## 15. S2 行可绑定化（已实现，2026-12-12）

### 15.1 落地的「技术实质」与方案偏差

S2 的设计意图是「行从 `PackageRowControl.Bind(Package,bool)` 的命令式刷控件，改为绑定
`PackageRowModel`」，让 S0 就位的可绑定模型真正成为列表数据源，为 S3 虚拟化留接口。
设计稿 §8.2/§13 把这一步与「把 1500+ 行 code-behind 搬进 `PackagesPage`」绑在一起，
但**搬迁是零视觉收益的纯机械动作**，且会把吸顶头 / 就地折叠 / 焦点索引 / 右键菜单
这四类强依赖控件实例的交互卷进来重写——正是 §11 把虚拟化推到 S3 的同一组耦合。

因此本次采用**就地绑定**达成同样的技术实质，不搬文件、不引 ItemsControl：

| 改动 | 文件 |
|---|---|
| 新增可绑定投影 `GroupRowModels`（`GroupHeaderModel` + `IList<PackageRowModel>`）与 `ListPresenter.BuildRowModels(query)` | `Views/ListPresenter.cs` |
| 行控件新增 `RowModel` 依赖属性；`Bind(Package,bool)` 退化为「构造 Model 再赋值」的兼容包装；渲染统一在 `OnRowModelChanged → RenderFromModel` | `Controls/PackageRowControl.xaml.cs` |
| 分组头新增 `HeaderModel` 依赖属性，赋值即 `Bind(title,count,expanded,selectable)` | `Controls/GroupHeaderControl.xaml.cs` |
| `RebuildList` 改走 `BuildRowModels` 投影 + 控件绑定；`CreateRow` 改吃 `PackageRowModel` 并在勾选后同步模型 | `Views/MainWindow.xaml.cs` |

**关键不变量（全部保留，未动一行逻辑）**：`_rowByKey` / `_flatRows` / `_sectionOrder` /
`_sectionByTitle` / `_sectionTops` 五个实例字典、`ToggleGroupInPlace` 就地折叠、
`UpdateStickyHeader`/`RebuildStickyTable` 吸顶、`MoveRowFocus` 焦点索引、
`FindPackageAt` 右键菜单反查——它们仍拿到同一批控件实例，故零交互回归。

### 15.2 为什么这仍是 S2

- 行与分组头的**唯一数据入口**已是依赖属性 `RowModel` / `HeaderModel`，
  数据源是 WPF-free 的 `PackageRowModel` / `GroupHeaderModel`；
- `RenderFromModel` 与原 `Bind` 的展示逻辑逐字一致（只把取值来源从 `Package` 换成 Model 投影），
  因此**截图逐像素等价**这一验收标准成立；
- 未来 S3 若要接 `ItemsControl`/虚拟化，只需让面板绑定 `BuildRowModels` 的集合、模板里
  绑 `RowModel`，无需再改行控件的渲染代码——接口已经就位。

### 15.3 验证（真编译 + 真运行 + 逐像素）

| 项 | 结果 |
|---|---|
| 编译（pack-sdk 旁路工程，等价主工程） | 0 error / 0 warning |
| SelfTest | **637 / 637**（新增 T63：模型树与 `Rebuild` 同构，覆盖勾选 / 折叠 / 搜索 / 不可重装恒不勾） |
| qa_verify | BLOCKER=0 / MAJOR=0 / MINOR=2（与基线一致） |
| 清单页逐像素对比 | 15 行软件名称/版本/勾选态完全一致；全部差异仅剩两处：吸顶计数文字（46/46 vs 45/45，两次独立扫描对 1 个包的分组判定不同，属输入数据非渲染）与复选框 1px 抗锯齿抖动（每 62px 一行各 2px） |
| 单文件产物 | `dist\WingetManager.exe` 388,096 字节，零依赖，SHA256 `9FFF8659…40EF` |

### 15.4 未做项（条件同 §11）

- **S3 行虚拟化**：仍首期不做。`BuildRowModels` 已把「虚拟化所需的可绑定数据源」备好，
  但吸顶头常驻、就地折叠改 Visibility、选择条 64px 留白、焦点用稳定 `Package.Key`
  四条硬规范需一并处理，属独立一次提交。
- **`PackagesPage` 文件搬迁**：无视觉收益、纯机械，且当前「就地宿主 + Visibility 切换」
  已实现同样的导航语义与状态保留；不在本次范围。


---

## 16. 固定浅色：移除深浅主题切换（2026-12-12）

### 16.1 需求与取舍

S5 曾实现「启动期选浅/深字典 + 设置页重启生效」。产品侧决定**不需要主题切换，界面固定浅色**。
因此把整套「切换机制」移除，只保留浅色令牌与其访问层：

| 移除 | 保留 |
|---|---|
| `Theme/Tokens.Dark.xaml`（深色令牌字典） | `Theme/Tokens.xaml`（浅色令牌，唯一令牌源） |
| `Views/Shell/ThemeService.cs`（启动期换 `MergedDictionaries`） | `Theme/Styles.xaml`（样式，`StaticResource` 直接吃浅色令牌） |
| `ViewModels/IThemeService.cs`（`AppTheme` 枚举 + 接口） | `Controls/ThemeLookup.cs`（令牌访问层，全仓控件经此取画刷/字号/圆角） |
| 诊断页「外观」卡片（浅/深单选 + 重启提示） | `App.xaml` 默认合并 `Tokens.xaml` + `Styles.xaml`（本就是浅色） |
| `AppSettings.Theme` / `SettingsStore` 的 `appearance.theme` 读写 / `ShellSnapshot.Theme` | — |
| `qa_verify.py` 的 `THEME-PARITY`（浅/深键集合相等） | — |

### 16.2 为什么 `ThemeLookup` 必须留

`ThemeLookup` 不是"切换器"，是"令牌查询器"——所有自绘控件（`CheckBoxEx` / `StatCard` /
`CountPill` / `PackageRowControl` …）都通过它按 key 从 `Application.Resources` 取画刷。
它天然只认当前装载的那一套令牌，所以固定浅色后行为完全不变，**无需改一行控件代码**。

### 16.3 迁移兼容

- 老 `settings.json` 里残留的 `appearance` 段被**忽略**：`SettingsStore.Load` 不再读取，
  `Save` 也不再写出。文件里多一个未知键不影响解析（`JsonValue` 按需取值）。
- 不再有"重启后才生效"的中间态：启动即浅色，不存在半新半旧的混色风险。

### 16.4 验证

| 项 | 结果 |
|---|---|
| 编译（pack-sdk 旁路工程） | 0 error / 0 warning |
| SelfTest | 637 / 637（主题相关用例本就不在自测内，计数不变） |
| qa_verify | BLOCKER=0 / MAJOR=0 / MINOR=2（与基线一致；`FILE` 数 19→18 xaml、79→77 cs） |
| 残留引用扫描 | `AppTheme` / `IThemeService` / `ThemeService` / `Tokens.Dark` / `appearance` 全仓 0 命中 |
| 单文件产物 | `dist\WingetManager.exe`，零依赖，浅色渲染 |

## 17. 恢复脚本审计闭环（#1–#10，2026-12-12）

导出产物 `恢复-<stem>.bat` 经逐项审计，10 条问题全部落到模板
`WingetManagerWpf/Templates/restore-bat.tmpl`（GBK 导出、UTF-8 存源）。

| # | 问题 | 落地方式 |
|---|---|---|
| 1 | 预览版更新 `Add-AppxPackage -Path <https URI>` 缺 `errorlevel` 检查，失败时下一行仍打印「环境准备完成」 | 3 行 `rem` 锁住「`-Path` 接受 http/https URI」的事实 + `if errorlevel 1 echo` 提示；**不** `exit /b`——「已是同版本」是良性失败，中断会掐掉后面本该成功的导入 |
| 2 | `winget upgrade --all` 的破坏面未提示 | 开场明说「升的是整机所有软件」；执行前 `set /p` 确认，Y 才升、回车即跳过；输入先剥引号，防 `if` 引号配对被打乱 |
| 3 | 旧版 winget（`pin` 需 1.6+）下排除失效 → 代理被升断 | `winget pin list` 能力探测，不支持则整步跳过升级；`pin add` 自身失败也跳过——钉不住就别硬升 |
| 4 | 中断残留 blocking pin | 清理汇聚到 `:skip_upgrade` 单点（升级完 / 用户跳过 / 钉不住三条路径都过）；只有 `WP_TEMP_PIN` 置位才移除，用户自有包钉不碰。**另外把确认提示提到 `pin add` 之前**——在提示处 Ctrl+C / 关窗口时钉还没建，机器上不会留残留（见 §17.3） |
| 5 | `import` 失败无感知 | `if errorlevel 1` → 提示「导入未全部成功」+ `exit /b 1`（措辞避开「失败」：部分成功 winget 也返回非零） |
| 6 | `net session` 判管理员会误判（依赖 Server 服务，服务被停时管理员也返回非 0） | `fltmc` 先探、`net session` 后备，`WP_IS_ADMIN` 任一成功即置位，汇合到 `:admin_ok` |
| 7 | 全文缺 `setlocal` | `setlocal EnableExtensions DisableDelayedExpansion`：不继承父 cmd 状态，路径/文件名里的 `!` 不会被当变量吞掉 |
| 8 | `winget install Microsoft.WindowsAppRuntime.1.8` 缺 agreements | 补 `--accept-package-agreements --accept-source-agreements`（干净机器源协议未接受会停在交互提示），并按同一口径补 `errorlevel` 检查 |
| 9 | `chcp 936` 代码页依赖 | stderr 一起吞（精简系统不再喷 `Invalid code page`）；无 936 时明确提示「乱码但不中断」；`for /f` 先抓旧值，三条出口都 `if defined WP_OLDCP chcp %WP_OLDCP%` 还原 |
| 10 | `-ExecutionPolicy Bypass` | 去掉：`-Command` 传入的字符串本就不受执行策略约束（只约束 `.ps1` 文件），该参数无效且是杀软高危特征；改带 `-NonInteractive`，防将来弹提示把窗口挂死 |

### 17.1 验证（真编译 + 真运行）

| 项 | 结果 |
|---|---|
| 编译 | VS2022 BuildTools，**0 error / 0 warning** |
| SelfTest | 当时 **678 / 678**；§18 给 T18 加了 17 条后实测 **695 / 695 通过、0 失败、0 跳过**（66 个用例；T18 34、T45 28、T63 27、T64 25，最多的是 T10 的 52 条） |
| qa_verify | BLOCKER=0 / MAJOR=0 / MINOR=2（与基线一致） |
| 模板静态校验 | 标签 7 个无重复、7 个 `goto` 目标齐全、括号净差 0、GBK 危险尾字节 0、占位符只余 4 个标准键 |
| 产物 | `dist\Export\恢复-apps.bat`：7507 B / 164 行 / GBK + CRLF，无裸 LF、无 BOM、无占位符残留；echo 行最宽 79 列（80 列控制台不折行） |

### 17.2 三个过程中的更正（避免以后按错的口径改）

- **`Add-AppxPackage -Path <URL>` 是合法的**。曾误判为「命令非法」，实测推翻：`-WhatIf` 以 URL
  为目标执行「部署程序包」；事件日志出现「检查被阻止的 URI…允许该 URI」「为 https://… 获取暂存会话」；
  对照本地不存在路径在参数校验阶段即报「找不到路径」——错误类型不同。问题改判为「缺失败可见性」。
- **`-ForceApplicationShutdown` 只关该包关联进程**，不会关浏览器。
- **断言不能锚在自然语言上**。文件头新增 `if errorlevel 1 echo` 后，T45 里锚 `"if errorlevel 1 echo"`
  会命中第 11 行的提示句，`check > ps` 直接假失败。已改为从 `ps` 之后起找，并补
  `CommandLineIndex` / `LineAt` 两个只认整行行首的辅助（这个坑本项目已踩三次）。

### 17.3 `set /p` 确认提示专项补审（同日）

提示行本身没问题（49 列、含缩进整行 69 列，80 列控制台不折行——cmd 的 `set /p` 不续行，
一旦折行，用户看到的输入位置就和提示分家了）。但顺着这个提示查下去，发现两个真问题：

| 检查项 | 结论与处置 |
|---|---|
| **提示位置** | 原先在 `pin add` **之后**。用户在提示处按 Ctrl+C（cmd 会问「终止批处理操作吗」）或直接关窗口，`pin remove` 永远执行不到 → 机器上永久留一个阻断性包钉，该包以后再也升不了，而且极难自查。**已把确认整块提到 `pin add` 之前**：不确认就一个钉都不建；确认后再钉、再升，中断窗口内没有需要回收的状态 |
| **输入宽容度** | 原先 `if /i "%X%"=="Y"` 只认孤零零一个 `Y`。`Y␣` / `␣Y` / `yes` / `"Y"` 都会被静默当成「跳过」——用户以为按了同意、实际没升，只会觉得「这脚本没生效」。改为：剥引号 → 去空格 → 取首字符比对 |
| 空输入 | 直接回车 → 变量为空 → 跳过（与提示文案「直接回车=跳过」一致）。另外 `set /p` 在 stdin 已 EOF 时**不会**清空变量，所以提示前先 `set "WP_CONFIRM="` 显式清零，避免沿用旧值 |
| 特殊字符 | `%WP_CONFIRM%` 只在引号内展开，输入里若有 `&` `|` 也不会变成命令分隔符。同理**有意不回显**用户输入：`echo 收到 %X%` 会让其中的 `&` 直接执行 |
| 全角空格 / IME | 未处理，也没有必要：cmd 里中文输入法按空格产生的是 ASCII 0x20；输入中文时首字符不是 Y，统一判跳过（安全方向） |
| 判定方向 | 一切「拿不准」都落到**跳过**：漏装的代价是重跑一次，误升整机的代价是当场崩掉代理和后面全部导入 |

按 batch 语义复刻的容忍度表（17 例，全部符合预期）：

| 输入 | 结果 |
|---|---|
| `Y` / `y` / `Y␣` / `␣Y` / `Yes` / `yes` / `"Y"` / `Y e s` / `ye` | 升级 |
| 空 / `␣` / `"` / `N` / `n` / `no` / `是` / `随便` | 跳过 |

> **补审时又踩了一次「锚在自然语言上」**：校验脚本用 `text.index("fltmc") < text.index("net session")`
> 判断先后，直接假失败——因为第 27 行的 `rem` 注释里把这两个词都写了一遍。改成只认整行行首才对。
> 这已经是同一类问题的第四次，所以 C# 侧那套 `CommandLineIndex` 不是洁癖，是必需。

### 17.4 提示语的排版：折行会顶格，宽度要在产物上量

提示位置本身是对的——它紧跟 `=== 环境准备 [1/3] … ===` 之后、光标停在提示末尾，
中间刻意不留空行（这句问的就是这一步，视觉上要跟标题绑在一起）：

```
  === 环境准备 [1/3] 升级本机所有已安装软件 ===
  确认升级整机所有软件？[Y=升级 / 直接回车=跳过] ▮
```

但把前 60 行按 80 列渲染出来才发现：**超宽的 echo 行会被 cmd 硬折，续行从第 1 列开始**，
视觉上像另起一段，把用户视线从提示上带走。例如：

```
  升级阶段会跳过 ClashVergeRev.ClashVergeRev：它一升级就可能中断代理，后面的导入
会全部失败。
```

处置：把 8 条超宽 echo 折成手工两行，续行保持与首行相同的缩进。现在**产物里 0 行超过 80 列**
（最宽 79 列），提示行 49 列。

> **踩坑记录**：第一遍是拿**模板**量的宽度，量完 8 条都 ≤78，看着干净；
> 但 `{{DEFERRED_ID}}` 只有 15 字符，替换成 `ClashVergeRev.ClashVergeRev`（27 字符）后
> 每行多出 12 列，产物里仍有一条 81 列在折行。**宽度必须在产物上量**，模板上的数字不等于用户看到的。

### 17.5 不跑真脚本也能验排版

`恢复-apps.bat` 会真的升级整机软件、导入几十个包，还会在提示处等输入——为了看排版去跑它，
代价不对。用这一对命令生成一个只走界面的预览版：

```bat
python tools\build_export_bat.py
tools\preview-restore-prompt.bat
```

`build_export_bat.py` 用当前模板 + `dist\Export\apps.json` 重建产物，同时输出预览版：
把每条 `winget` / `powershell` 命令换成 `echo [dry-run] <子命令>`，其余字节原样保留。
两份文件共 165 行，**只有 9 行不同**（8 条命令 + 1 行 `title`），提示块前后 9 行逐字节一致，
所以在预览版里看到的行宽、缩进、光标位置就是真脚本的样子，按 Y 或回车都能走到对应分支，
但不会改动系统任何东西。


## 18. 导出 HTML 审计闭环（#1–#8，2026-12-12）

对 `dist\Export\无法自动重装清单-apps.html`（43 项 / 463 行）做结构与可读性审计。
先说没问题的：单 `style` + 单 `script`、零外部资源（`src=` 0 处）、标签配对 0 错、
`HtmlText` 五字符全转义、`Templates.Fill` 单遍填充无二次替换、`data-key` 稳定。

### 18.1 改动对照

| # | 问题 | 落地方式 |
|---|---|---|
| 1 | **空清单模板零样式** | `uninstallable-empty.html.tmpl` 引用了 `.wrap`/`.meta`/`.lead` 三个 class 却 **0 个 `<style>`** → 0 项时导出的是铺满全宽、16px 默认字体的裸页。补一份与主模板同源的精简样式（令牌、字体栈、暗色、打印全对齐） |
| 2 | **三级文字对比度 2.89** | `--ink3` 从 `#8b93a1` 改 `#667080`（对 bg 4.67 / 对卡片 5.01）；暗色从 `#7b8394` 提到 `#8b93a1`（对卡片 5.33）。**版本号、导出时间、节说明、页脚全挂在这个色上**，2.89 在弱视或差屏上等于没写 |
| 3 | **同名重复无架构标注** | `Ink.Handwriting.zh-Hans.1.0` 与 `.Net Native Framework Package 2.2` 各出现两条，名字+版本一字不差（x64/x86）。按包键推出架构，只给重名项标 `x64`/`x86` 徽标并带解释性 `title`；**合并成一条是错的** —— 32 位程序要 x86 runtime，两个都得装 |
| 4 | **筛选/搜索零命中无提示** | 原本所有 `section` 被 `display:none`，中间一片空白而统计卡还写着「待装 43」，像坏了。加 `#empty` 兜底节点，`apply()` 按命中数切 `hidden` |
| 5 | **打印时勾选不可见** | `:checked` 靠 `background:var(--brand)` + 白勾显现，打印「经济模式」丢弃背景 → 白勾白底。**但不能直接加 `print-color-adjust:exact`**：`ul` 背景是 `var(--card)`，暗色系统下会打出黑块。改为把一切压成白底 + 对勾改黑色（不依赖背景），并取消 `li.done` 的 `opacity:.55` |
| 6 | **暗色选中按钮 2.97** | 白字配 `#5b93ff`。改深字 `#0f1216`（同一底色 6.15），比再压暗背景更稳 —— 暗色主题里「亮底 + 深字」本来就是正确配对 |
| 7 | **`tag.warn` 3.97** | 11px 小字需 4.5。`--warn` 从 `#a4620a` 改 `#95570a`（在实际叠加底 `#f4ebdd` 上 4.89） |
| 8 | **`word-break:break-all`** | 用在 `.note` 会在英文单词中间、标点前任意断开；中文本来就能在字间断行，这行的唯一效果是把英文名切碎。改 `overflow-wrap:anywhere`（只在单词超宽时才断），`.nm` 同改 |

### 18.2 对比度实测

| 位置 | 改前 | 改后 |
|---|---|---|
| 三级文字 / 页面底（浅） | 2.89 ❌ | **4.67** ✅ |
| 三级文字 / 卡片（浅） | 3.16 ❌ | **5.01** ✅ |
| 三级文字 / 卡片（暗） | 4.32 ❌ | **5.33** ✅ |
| 暗色选中按钮白字 | 2.97 ❌ | **6.15** ✅（改深字） |
| `tag.warn`（11px） | 3.97 ❌ | **4.89** ✅ |
| 正文 / 卡片 | 16.88 ✅ | 16.88 ✅ |

### 18.3 有意不做

- **合并同名 x64/x86**：看着像去重的明显收益，但它们是两个独立安装单位，合并会让人漏装 32 位 runtime —— 比重复更糟。正解是标架构。
- **让搜索覆盖标签**：搜「商店」能命中 31 项看似不错，但「应用」「软件」这类词会把所有项都翻出来，收益不明确。

### 18.4 一个必须记住的坑：`newline=""`

用 Python 读产物做校验时，`open(path)` 默认走 universal newlines，`\r\n` 会被静默转成 `\n`，
正则里写的 `\r\n` 全部落空 —— 第一遍重建直接产出 0 条目、把产物覆盖成空壳。
**读带 CRLF 的文件做结构校验，必须 `open(path, encoding="utf-8", newline="")`。**
同类问题在本项目已出现四次（前三次是断言锚在自然语言上），根子是「默认行为悄悄改了输入」。

### 18.5 回归锁

`tests/SelfTest` 的 **T18** 由 17 → 34 条，新增断言只锚「整段规则」或「精确色值」，
不锚自然语言（本项目在这上面栽过三次）：

| 断言 | 锁住的行为 |
|---|---|
| `--ink3:#667080` + `CountOccurrences("--ink3:#8b93a1") == 1` | 浅色不再是 2.89 的旧值，暗色仍保留提亮后的值 |
| `--warn:#95570a` | 11px 标签文字达标 |
| `nav button.on{color:#0f1216}` | 暗色选中按钮改深字 |
| `input[type=checkbox]:checked::after{border-color:#000}` | 打印对勾不依赖背景 |
| `!Contains("print-color-adjust")` | 没引入会把暗色列表打成黑块的属性 |
| `ul,li{background:#fff...}` | 打印强制白底 |
| `li.done{opacity:1}` | 打印不淡化 |
| `!Contains("break-all")` + `.nm`/`.note` 各含 `overflow-wrap:anywhere` | 折行不回退 |
| `id="empty"` + `getElementById('empty')` | 零命中兜底在 |
| `Equal(2, CountOccurrences("class=\"arch\""))` | 重名两条各标一次 |
| 独名项 `IndexOf("class=\"arch\"", soloPos) < 0` | 不标不该标的 |
| `title="同名的 x64 与其它架构是两个独立包，都要装"` | 标记自带解释 |
| 空模板含 `<style>` 与 `.wrap{max-width:820px` | 不再是无样式裸页 |

**踩到的自锚陷阱**：模板注释里写了「不要用 `word-break:break-all`」，
而断言是 `!Contains("word-break:break-all")` —— 注释本身就会让它假失败。

**实跑验证（2026-12-12 21:08，`verify-once.bat`）**：真编译 0 error / 0 warning，
`总计: 695 项断言, 通过 695, 失败 0`，退出码 0，66 个用例无一空跑。
T18 的 34 条在日志里逐条可见，含上表全部新增项。
注释已改成「不要用 break-all」，保留可读性的同时不污染断言。

## 19. 导出清单的自动排除（2026-12-12）

`无法自动重装清单` 原来把**全部**非可重装包都列出来（本机 43 项），绝大多数是运行库、
系统自带应用和驱动 —— 用户要的是「重装系统后需要我自己装的」，不是装机清单全集。
本轮加入自动排除，页面从 43 项收敛到 10 项（后续三处漏判修复又从 13 → 10；夸克网盘别名修复后 10 → 9）。

### 19.1 五类规则

| 类别 | 判定依据 | 本机实例 |
|---|---|---|
| 运行库 | `IsDependency` 元数据 + 关键词 `redistributable` / `runtime` / `framework package` / `.net native` / `handwriting` / `directx` / `visual c++` / `hrcontextmenu` / `contextmenu` | MSVC++ 2005 Redistributable、.Net Native Framework、WinAppRuntime.Main/Singleton、Windows App Runtime DDLM、Ink.Handwriting、**HRContextMenu（火绒右键菜单扩展，随宿主回来）** |
| 系统自带 | msix 家族前缀 `msix\microsoft.windows*` / `microsoft.winget.*` / `microsoft.screensketch` / `microsoft.webpimageextension` + 关键词 `microsoft edge` / `game bar` / `截图工具` / `windows package manager` | Windows 记事本 / 计算器、截图工具、Microsoft Edge、Game Bar 的 Edge、winget 源包、**WebP 映像扩展（随系统更新）** |
| 驱动 | `driver` / `驱动` / `realtek` / `nvidia` / `radeon` / `amd software` / `management engine` / `chipset` / `audio control` | AMD Software / Radeon / Install Manager、Realtek Audio Driver / Control、Intel Management Engine |
| 清单已含 | 名字、整个标识符、标识符里**除厂商段以外**的段做包含匹配；厂商段只做「服务类」弱匹配；再叠加**显式别名表**（`weixin`/`weixinshare`/`微信` → `wechat`；`夸克网盘`/`quarkclouddrive` → `alibabaquarkclouddrive`，只用于本类） | Mozilla Maintenance Service（Firefox 在清单里）、LocalSend MSIX Helper、ThunderExt1/2、PixPin、WorkBuddy、Microsoft Edge、**Weixin（= 清单里的 Tencent.WeChat.Universal）**、**夸克网盘（= 清单里的 Alibaba.QuarkCloudDrive）** |
| 附属组件 | `SatelliteHostRules`：附属组件**精确特征**命中 + 同批存在**另一个**包命中同一规则的主程序家族关键词（按包键排除自身，且候选自身命中任一附属组件特征时不得当宿主）；宿主不在则保守保留。优先级在「清单已含」之后 | **Microsoft.Office.ActionsServer / OfficePushNotificationsUtility / Local AI Manager for Microsoft 365**（宿主 Microsoft 365 企业应用版，键含 `o365proplusretail`）、**vs_CoreEditorFonts**（宿主 VS 生成工具 2022，键含 `37f690cd`） |

`hrcontextmenu` / `contextmenu` 只按**显示名**匹配：PixPin 的包键虽含 `pixpincontextmenu`，
但显示名是 `PixPin`，不会命中；中文「右键菜单」有意不收，避免把右键菜单管理/增强类正常工具一起藏掉。
msix 家族前缀必须逐条列明产品，绝不放宽成 `msix\microsoft.` —— 那会把 Office / VS 一起误判为系统自带。

「附属组件归主」的两段关键词分工同样不可颠倒：附属组件侧只收逐条列明的精确特征
（`microsoft.office.actionsserver` / `officepushnotification` / `aimgr` / `vs_coreeditorfonts`），
主程序家族侧也只收能锁定主程序的词（`o365proplusretail` / `microsoft 365` / `visual studio` / `37f690cd`），
**不用裸 `office` / `vs`** —— 仅名字含宽词的无关模板库不是宿主。候选宿主若自身命中任一附属组件
特征也要跳过：删掉真实主程序后，几个孤立组件不得互相当宿主继续被藏掉。
规则表在 `ExportProfiles.SatelliteHostRules` 与 `tools/rebuild_uninstallable_html.py:SATELLITE_HOST_RULES`
两处逐条同步，`--check` 会程序化比对，漂移即报错。

### 19.2 两条必须记住的判定原则

**① 厂商段不能参与强匹配。** 第一版把 `Microsoft.Edge` 的每一段都放进匹配集合，
`microsoft` 这一段命中了 `Microsoft 365 企业应用版`、`Microsoft Visual Studio Installer`、
`Microsoft.Office.ActionsServer` —— 真实要手装的软件被整片藏掉。现在的分界是：
标识符**第一段**只进「厂商段集合」，且只有条目名字里带 `service`/`helper`/`更新`
这类词时才拿它做弱匹配（正是 Mozilla Maintenance Service 那种「只报厂商名」的服务条目）。

**② 拿不准就不排。** 关键词表刻意写窄：不写裸 `graphics`（会误伤绘图软件）、
不写 `elan`（会命中 `Melan…`）、不猜「厂商相同就是同一个软件」。
少排一项的代价是多看一眼，误排一项的代价是重装后漏装 —— 后者不可接受。

### 19.3 不静默丢弃

被排除的 38 项没有消失，页面里是一个折叠块：

```
已自动隐藏 38 项（运行库 12 · 系统自带 8 · 驱动 6 · 清单已含 8 · 附属组件 4），点击展开
  Microsoft Visual C++ 2005 Redistributable (x64)   运行库
  HRContextMenu                                     运行库
  WebP 映像扩展                                      系统自带
  Weixin                                            清单已含
  夸克网盘                                           清单已含
  Realtek Audio Driver                              驱动
  Mozilla Maintenance Service                       清单已含
  Microsoft.Office.ActionsServer                    附属组件
  OfficePushNotificationsUtility                    附属组件
  Local AI Manager for Microsoft 365                附属组件
  vs_CoreEditorFonts                                附属组件
  ...
```

三个理由：① 用户能核对规则有没有误判，误判了能直接反馈；② 「清单为什么这么短」
有据可查；③ 打印时该块隐藏，纸面上不留无用信息。折叠块排在正文**之后**，
先看要装的，再看被藏起来的（`{{SECTIONS}}` 在前、`{{EXCLUDED}}` 在后）。

配套的一致性：页面条数、`{{TOTAL}}`、统计卡、`ExportResult.UninstallableCount`
全部取**排除后**的数量。全部被排除时走空清单模板，但会补一句
「其中 N 项无法自动重装，但都属于运行库，已自动隐藏」—— **「没有」和「全被过滤」
是两件事**，后者不能说成「全部都能自动重装」。

### 19.4 有意不做的

- **合并同名 x64/x86**：仍是两个独立安装单位，合并会让人漏装 32 位 runtime。架构徽标保留。
- **按读音/厂商做模糊推断**：仍不做。`Weixin`（微信共享目标 msix）与清单里的
  `Tencent.WeChat.Universal` 没有任何共同 token，先前选择接受它多留一行；本轮改为
  **只收逐条列明的显式别名**（`weixin` / `weixinshare` / `微信` → `wechat`；
  `夸克网盘` / `quarkclouddrive` → `alibabaquarkclouddrive`，即 `norm("Alibaba.QuarkCloudDrive")`，
  点号去掉后两段拼接），且只在 Duplicate 判定里生效。别名表不做拼音猜测，也不参与其余三类判定。
- **把 Office / VS 的主程序也折叠**：只收显式列明的 4 个附属组件，
  `Microsoft 365 企业应用版 - zh-cn`、`Microsoft Visual Studio Installer`、
  `Visual Studio 生成工具 2022` 仍是正文里的主程序。附属组件侧绝不用裸 `office` / `vs`
  这类宽词，家族关键词只用于验证宿主存在；宿主不在时保守保留，绝不误杀孤立组件。

### 19.5 验证

| 项 | 结果 |
|---|---|
| 规则离线复算（`tools/rebuild_uninstallable_html.py`） | 43 → **保留 5 / 排除 38**（运行库 12 · 系统自带 8 · 驱动 6 · 清单已含 8 · 附属组件 4）；三处漏判与夸克网盘归类不变，新增 4 项落到附属组件；C#/Python `SatelliteHostRules` 程序化比对一致，`--check` 幂等 |
| 产物结构校验 | 重建后核对：5 条正文（DeepSeek / Microsoft 365 / VS Installer / VS 生成工具 2022 / 雷电模拟器14）、38 条折叠、4 项各标「附属组件」且不在正文、无残留占位符、UTF-8 无 BOM / CRLF / 裸 LF 0（原 56 项基线工具本轮未重跑） |
| 产物 | 18220 B / 254 行 / UTF-8 无 BOM / CRLF / 裸 LF 0 |
| SelfTest | T18 改分节标题、T18b 改成「运行库被排除」语义（正文在前、折叠块在后）、T65（四类各命中 + 厂商段不误判 + 无清单时不猜重复）、T66（三处漏判各一条结构化原因断言 + 计数 + 全隐藏时空模板 `HIDDEN_NOTE` 整句锚定 + PixPin 误杀边界锁）、T67（夸克网盘别名归一的 4 条结构化断言，含清单无该包时的反向边界锁）、新增 **T68**（4 项 `Reason=Satellite` + 5 主程序 `Keep` + 六类误杀边界，共 22 条）；总数预期 **743**（70 用例；其后「标题栏去掉 ⓘ」再减 1 条 Info 字形断言 → 742），**待复跑（先 `build-exe.bat` 重编 `dist\WingetManager.exe`，再 `tests\SelfTest\verify-once.bat`）** |
| SelfTest（终审三条修复后） | 新增 **T55b**（`ExportCoordinator` 失败的那一个也回滚，回不动如实报 `RollbackFailed`，7 条）、**T69**（C# ↔ Python 两套排除规则表逐条一致，35 条）与 **T70**（导出初始路径真的读回 `settings.ExportPath`，8 条）；**实跑 794/794 PASS**（73 用例；T70 于 2.19.1 增至 10 条，锁住「读取侧必须校验文件存在」，2026-12-13） |

`tools/rebuild_uninstallable_html.py` 是为「不动系统就能看效果」准备的离线重建工具：
数据来自 `tools/uninstallable-source.json`（上次导出的一次快照）+ `apps.json` 的包 ID，
判定规则与 `SplitUninstallable` 一一对应。它只做看得见的验证，**不替代 SelfTest**；
两边规则任何一处改了都要同步。
