using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WingetManagerWpf.Core;
using WingetManagerWpf.Core.Json;
using WingetManagerWpf.Models;
using WingetManagerWpf.Services;
using WingetManagerWpf.ViewModels;
using WingetManagerWpf.Views;

namespace WingetManagerWpf.SelfTest
{
    /// <summary>
    /// WingetManagerWpf 逻辑自测（QA 独立验证）。
    /// <para>
    /// 每个用例注明「对应原版哪个行为」——原版指 GitHub 项目 Sword6988/winget-manager
    /// 的 Python 参考实现（_ref/），测试输入样例已用原版解析器逐条验证过。
    /// </para>
    /// </summary>
    internal static class Program
    {
        private static int _passed;
        private static int _failed;
        private static string _current = "(init)";

        private static void Main()
        {
            try
            {
                Console.OutputEncoding = Encoding.UTF8;
            }
            catch (Exception)
            {
                // 某些宿主不支持改控制台编码：中文输出可能乱码但不影响结果判定
            }

            Console.WriteLine("WingetManagerWpf SelfTest (net48, 零依赖)");
            Console.WriteLine("对照组：_ref（Python 原版）行为");
            Console.WriteLine(new string('=', 64));

            // ── 1~3 显示宽度 / 编码解码（对应 _ref/services/winget_table.py 的 display_width
            //    与 _ref/services/winget_cli.py 的输出解码顺序） ──
            RunCase("T01 显示宽度：中文=2列、ASCII=1列（winget_table.py:53 display_width）", CaseDisplayWidth);
            RunCase("T02 中文表头 winget list 解析（winget_table.py:100 parse_list_output）", CaseParseChineseHeader);
            RunCase("T03 英文表头 winget list 解析（winget_table.py:18 _HEADER_LABELS）", CaseParseEnglishHeader);
            RunCase("T04 表头缺失时按 2+ 空格兜底（winget_table.py:140 _parse_by_gaps）", CaseParseFallbackGaps);
            RunCase("T05 空输出 → 0 条且不抛（winget_table.py:100）", CaseParseEmpty);
            RunCase("T06 带 BOM 的 UTF-8 解码（winget_cli.py 输出解码 utf-8-sig 优先）", CaseDecodeUtf8Bom);
            RunCase("T07 GBK 字节解码（cmd 代码页 936 输出）", CaseDecodeGbk);
            RunCase("T08 emoji 名称宽度与解析（display_width 代理对整体算 2 列）", CaseEmojiWidthAndParse);

            // ── 4~10 目录判定（对应 _ref/services/catalog.py） ──
            RunCase("T09 IsReinstallable 只看源列（catalog.py:74 _is_reinstallable）", CaseIsReinstallable);
            RunCase("T10 IsDependencyKeyword 关键词初判 + 19 词命中词（catalog.py:82 _is_dependency）", CaseIsDependencyKeyword);
            RunCase("T11 IdKindOf 包 ID 形态（catalog.py:88 _id_kind）", CaseIdKindOf);
            RunCase("T12 Groups 三分组与顺序（qt_app.py:1588 SOFTWARE_GROUP 常量）", CaseGroups);

            // ── 11~16 导出三产物（对应 _ref/services/profiles.py） ──
            RunCase("T13 NormalizeWingetVersion（profiles.py:20）", CaseNormalizeVersion);
            RunCase("T14 BuildManifest 结构（profiles.py:26 build_winget_manifest）", CaseBuildManifest);
            RunCase("T15 BuildManifest 空选择不抛（profiles.py:26 空列表）", CaseBuildManifestEmpty);
            RunCase("T16 BuildRestoreBat 主体（profiles.py:95 _render_restore_bat）", CaseRestoreBatBody);
            RunCase("T17 BuildRestoreBat % 转义与防目录穿越（profiles.py:83 basename）", CaseRestoreBatEscape);
            RunCase("T18 BuildUninstallableHtml（单文件 HTML：统计/筛选/勾选 key/搜索/空集合）", CaseUninstallableList);
            RunCase("T18b HTML 清单分节、类型标签、转义与内部路径不外泄", CaseUninstallableListSections);
            RunCase("T18c BuildUninstallableTxt（TXT：列出全部非可重装包、不做任何筛选）", CaseUninstallableTxtNoFilter);

            // ── 17~21 原子写盘与 JSON（对应 _ref/core/fsio.py） ──
            RunCase("T19 WriteTextAtomic 覆盖写、无 .tmp 残留（fsio.py:17 atomic_write_text）", CaseAtomicText);
            RunCase("T20 WriteJsonAtomic 无 BOM/2 空格缩进/尾换行（fsio.py:40 atomic_write_json）", CaseAtomicJson);
            RunCase("T21 JSON 序列化↔解析回环（json.dumps ensure_ascii=False 等价）", CaseJsonRoundtrip);
            RunCase("T22 JSON 解析容忍 BOM（metadata.py:150 read_text utf-8 留 BOM 的老文件）", CaseJsonBom);
            RunCase("T23 非法 JSON 抛 BadRequestException（core/errors.py BadRequest）", CaseJsonInvalid);

            // ── 24~28 状态文件（对应原版 settings/selection/metadata-cache 读写） ──
            RunCase("T24 SettingsStore 存取回环与损坏回退（原版 QSettings→JSON 等价语义）", CaseSettingsStore);
            RunCase("T25 SelectionStore 严格布尔读入（原版 isinstance(x,bool) 语义）", CaseSelectionTruthy);
            RunCase("T26 SelectionStore 保存后为 {id:true} 严格布尔（qt_app.py _save_selection）", CaseSelectionSave);
            RunCase("T27 RuntimeCache 严格 bool 与 schema 校验（metadata.py:131 RuntimeCache）", CaseRuntimeCache);
            RunCase("T27b RuntimeCache TTL：过期不采信、不删条目、不落盘（本轮改造 1）", CaseRuntimeCacheTtl);
            RunCase("T28 MetadataProbe.Analyze 信号词判定（metadata.py:91 analyze_runtime_signal）", CaseMetadataAnalyze);

            // ── 29~32 搜索 / 渲染 / ViewModel ──
            RunCase("T29 SearchQuery 语法与 AND（qt_app.py:742 _search_tokens / 758 _pkg_matches）", CaseSearchQuery);
            RunCase("T30 ListPresenter.Rebuild 三组顺序与过滤（qt_app.py 分组渲染等价）", CaseListPresenter);
            RunCase("T31 MainViewModel 批量勾选作用域（qt_app.py:1521 _scoped_packages）", CaseViewModelScopedKeys);
            RunCase("T32 EncodeText.NormalizeNewlines / JsonWriter 控制字符转义（fsio.py CRLF 保真）", CaseMiscUtils);

            // ── 33~37 运行库判定三项改造（TTL / 计数口径 / 关键词补漏） ──
            RunCase("T33 CatalogCounts 双口径与 JSON 双键（本轮改造 2）", CaseCatalogCountsJson);
            RunCase("T34 计数口径端到端：1 可重装运行库 + 1 不可重装运行库 + 1 软件（本轮改造 2）",
                CaseCatalogCountsScope);
            RunCase("T35 关键词命中诊断日志：明细排序 + 去重前口径差异（本轮改造 3）", CaseKeywordHitLog);
            RunCase("T36 TTL 与 PendingMetadataIds 联动：过期条目会重新核查（本轮改造 1）", CasePendingMetadataWithTtl);
            RunCase("T37 AppConfig 元数据 TTL：可选参数 + WPM_META_TTL_DAYS 校验（本轮改造 1）", CaseAppConfigMetadataTtl);

            // ── 38~40 全面审计修复的回归锁 ──
            RunCase("T38 JSON 嵌套深度上限：超深文件抛可捕获异常而不是 StackOverflow（审计修复）", CaseJsonDepthLimit);
            RunCase("T39 解码兜底识别 U+FFFD 乱码，GBK 兜底不会被静默跳过（审计修复）", CaseDecodeReplacementGuard);
            RunCase("T40 打包脚本只替换 exe，不删除 dist\\Data 便携数据（审计修复）", CaseBuildScriptKeepsData);
            RunCase("T41 窗口按钮字形已矢量化：不再依赖字体字符，最大化/还原走 DataTemplate 切换", CaseWindowGlyphsVectorized);
            RunCase("T42 选择条按钮已接线 + 直接改勾选表后必须提交落盘（本轮审计修复）", CaseSelectionBarWiring);
            RunCase("T43 批量操作的底栏提示只数真正改了状态的行", CaseBatchFlashCountsChanges);

            // ── Clash Verge 的两条导出规则（代理软件不能早升级、不能早导入）──
            RunCase("T44 清单把 ClashVergeRev 排在本组末尾（等于整份清单最后导入）", CaseDeferredImportOrder);
            RunCase("T45 恢复脚本用阻断性包钉在 upgrade --all 时排除它，且不碰已有包钉", CaseRestoreBatDeferredRules);

            // ── 46~53 本轮审计修复（导出缺件/模板缺键/绝对路径/核查上限/JSON 文法/名称切碎/原子写） ──
            RunCase("T46 导出文件名含 emoji → BuildRestoreBat 抛 BadRequestException（P0-1a）", CaseRestoreBatGbkFailure);
            RunCase("T47 模板占位符缺键必须报错，不再原样回写 {{KEY}}（P0-2）", CaseTemplateMissingKey);
            RunCase("T48 WriteAll 在 bat 失败时标记 RestoreScriptMissing 并给 warning（P0-1a）", CaseExportRestoreScriptMissing);
            RunCase("T49 元数据核查按 MetaMaxPerRun 截断，只发起上限次数的 show（P1-7）", CaseMetadataMaxPerRun);
            RunCase("T50 JSON 数字文法严格化：1-2 / +1 / 1. 一律 false，-1.5e3 为 true（P2-22）", CaseJsonStrictNumber);
            RunCase("T51 兜底切列时名称里的双空格不再把名称切碎（P2-23）", CaseGapParseKeepsDoubleSpaceName);
            RunCase("T52 SystemTools 的 taskkill / explorer 必须是存在的绝对路径（P0-3a）", CaseSystemToolsPaths);
            RunCase("T53 原子写目标被 FileShare.None 占用时抛受控 IOException 且不留 .tmp（P1-11）", CaseAtomicFileLockedTarget);

            // ── S0 底座件（v7 UI 重构第一阶段：只加 WPF-free 逻辑底座，不动旧行为） ──
            RunCase("T54 ExportCoordinator 成功事务：三产物全部提交、Files 齐全", CaseExportCoordinatorSuccess);
            RunCase("T55 ExportCoordinator commit 中途失败 → 回滚到导出前原字节（CommitFailedRolledBack）", CaseExportCoordinatorRollback);
            RunCase("T55b ExportCoordinator 失败的那一个也回滚（就地截断后回不动 → 如实报 RollbackFailed）",
                CaseExportCoordinatorFailingTargetRolledBack);
            RunCase("T56 ExportCoordinator 准备阶段失败 → StagingFailed 且不留 .tmp、不动目标", CaseExportCoordinatorStagingFailed);
            RunCase("T57 RuntimeCache.Clear() 清空条目并落盘空 schema", CaseRuntimeCacheClear);
            RunCase("T58 PackageRowModel 投影 + IsChecked 只在可重装行生效并通知", CasePackageRowModel);
            RunCase("T59 GroupHeaderModel 计数文案 + Expanded 通知", CaseGroupHeaderModel);
            RunCase("T60 UndoService 单快照：防御性拷贝、取走即失效", CaseUndoService);
            RunCase("T61 NavigationStack 默认主页 / push / pop / 参数 / Reset", CaseNavigationStack);
            RunCase("T62 BusyGate 幂等置位与 Changed 只在意值时触发", CaseBusyGate);
            RunCase("T63 BuildRowModels 可绑定投影与 Rebuild 同构（勾选/折叠/搜索）", CaseBuildRowModels);
            RunCase("T64 恢复脚本的环境探测与调用卫生（bat 审计 #6–#10）", CaseRestoreBatEnvHygiene);
            RunCase("T65 无法自动重装清单的自动排除（运行库/系统自带/驱动/清单已含）", CaseUninstallableExclusion);
            RunCase("T66 自动排除三处漏判回归（HRContextMenu / WebP 映像扩展 / Weixin）",
                CaseUninstallableExclusionRegressions);
            RunCase("T67 夸克网盘别名归一（夸克网盘 = Alibaba.QuarkCloudDrive）",
                CaseQuarkCloudDriveAlias);
            RunCase("T68 附属组件归主（Office 三项 / VS 字体包 + 主程序保护与误杀边界）",
                CaseSatelliteOfHost);
            RunCase("T69 双实现排除规则表同步：ExportProfiles 与 rebuild_uninstallable_html.py 逐条一致",
                CaseRuleTablesInSync);
            RunCase("T70 导出初始路径真的读回「上次导出路径」（PRD P0-F.2，终审缺口）",
                CaseExportPathRemembered);

            // 当前基线：73 个用例 / 794 条断言。T66 内含 contextmenu「只按显示名、
            // 不按包键匹配」的误杀边界锁（PixPin → Keep/None）；T67 锁夸克网盘中英文别名
            // 与「清单无该包时不猜重复」的反向边界；T68 锁四条 Satellite 原因、五个主程序
            // 仍在正文，以及「主程序/独立工具/宿主缺失/孤立组件互相当宿主/裸宽词无关包」
            // 五类不得误判的边界；T69 把「C# 与 Python 两套排除规则表」锁在一起
            // （这两张表长期只能靠人工同步，漂移的后果是 HTML 清单与 app 内导出结论不一致）。
            // 改动断言数请同步 tests/README.md 与 docs/UI-REDESIGN-v7.md 的计数。
            Console.WriteLine(new string('=', 64));
            Console.WriteLine("总计: " + (_passed + _failed) + " 项断言, 通过 " + _passed + ", 失败 " + _failed);
            if (_failed > 0)
            {
                Console.WriteLine("结果: FAIL");
            }
            else
            {
                Console.WriteLine("结果: PASS");
            }

            Environment.ExitCode = _failed == 0 ? 0 : 1;
        }

        // ══════════════ 样例（已用 _ref/services/winget_table.py 验证过期望值） ══════════════

        private const string WingetListCn =
            "已找到 3 个已安装的、与可用升级版本兼容的程序包。" + "\r\n" +
            "名称                 ID                           版本      可用    源" + "\r\n" +
            "---------------------------------------------------------------------------" + "\r\n" +
            "谷歌浏览器           Google.Chrome                126.0.6           winget" + "\r\n" +
            "微软商店示例         9NBLGGH4NNS1                 2.7.1     3.0.0   msstore" + "\r\n" +
            "Visual Studio Code   Microsoft.VisualStudioCode   1.90.0            winget" + "\r\n" +
            "" + "\r\n";

        private const string WingetListEn =
            "The following packages are installed." + "\r\n" +
            "Name            Id                             Version   Available   Source" + "\r\n" +
            "--------------------------------------------------------------------------------" + "\r\n" +
            "Google Chrome   Google.Chrome                  126.0.6               winget" + "\r\n" +
            "VC++ Redist     Microsoft.VCRedist.2015+.x64   14.40.3   14.42.3     winget" + "\r\n" +
            "" + "\r\n";

        private const string WingetListEmoji =
            "名称        ID           版本   可用   源" + "\r\n" +
            "----------------------------------------------" + "\r\n" +
            "测试🦊App   Test.Emoji   1.0           winget" + "\r\n" +
            "" + "\r\n";

        private const string WingetListFallback =
            "名称  ID  版本  源" + "\r\n" +
            "谷歌浏览器  Google.Chrome  126.0.6  winget" + "\r\n" +
            "记事本  Microsoft.WindowsNotepad  11.2404  msstore" + "\r\n" +
            "" + "\r\n";

        // ══════════════ 运行库判定改造（TTL / 计数口径 / 关键词补漏）专用样例 ══════════════
        // 这三份样例故意不带「-----」分隔线，走 ParseByGaps 兜底路径（按 2+ 空格切列），
        // 每行的期望解析结果已用 parse_list_output 的等价逻辑逐行推演过：
        //   ① 可重装运行库（源=winget，ID 命中 vcredist）
        //   ② 不可重装运行库（无源列，ID 命中 vc_redist）
        //   ③ 普通软件（源=winget，不命中任何关键词）

        /// <summary>1 可重装运行库 + 1 不可重装运行库 + 1 普通软件。</summary>
        private const string WingetListCounts =
            "已找到 3 个已安装的、与可用升级版本兼容的程序包。" + "\r\n" +
            "名称            ID                              版本      源" + "\r\n" +
            "VC++ Redist     Microsoft.VCRedist.2015+.x64    14.40.3   winget" + "\r\n" +
            "Legacy Redist   Some.VC_redist.9               4.0" + "\r\n" +
            "谷歌浏览器      Google.Chrome                   126.0.6   winget" + "\r\n" +
            "" + "\r\n";

        /// <summary>全是普通软件（0 个关键词命中）。</summary>
        private const string WingetListPlain =
            "已找到 2 个已安装的、与可用升级版本兼容的程序包。" + "\r\n" +
            "名称            ID                              版本      源" + "\r\n" +
            "谷歌浏览器      Google.Chrome                   126.0.6   winget" + "\r\n" +
            "记事本          Microsoft.WindowsNotepad        11.2404   msstore" + "\r\n" +
            "" + "\r\n";

        /// <summary>同一 ID 出现两行（x86/x64），用于验证「初判计数按 raw 行累加」。</summary>
        private const string WingetListDuplicate =
            "已找到 3 个已安装的、与可用升级版本兼容的程序包。" + "\r\n" +
            "名称            ID                              版本      源" + "\r\n" +
            "VC++ x64        Microsoft.VCRedist.2015+.x64    14.40.3   winget" + "\r\n" +
            "VC++ x86        Microsoft.VCRedist.2015+.x64    14.40.3   winget" + "\r\n" +
            "谷歌浏览器      Google.Chrome                   126.0.6   winget" + "\r\n" +
            "" + "\r\n";

        // ══════════════ 断言工具 ══════════════

        private static void RunCase(string name, Action body)
        {
            _current = name;
            Console.WriteLine();
            Console.WriteLine("── " + name);
            try
            {
                body();
            }
            catch (Exception ex)
            {
                Fail("用例意外抛出异常: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void Fail(string detail)
        {
            _failed++;
            Console.WriteLine("  [FAIL] " + detail + "   (case: " + _current + ")");
        }

        private static void True(bool condition, string what)
        {
            if (condition)
            {
                _passed++;
                Console.WriteLine("  [PASS] " + what);
            }
            else
            {
                Fail(what);
            }
        }

        /// <summary>
        /// 日志 sink 收到的条目形如 <c>level:text</c>。按「存在一条该等级的记录」判定，
        /// 不断言下标 —— 导出流程会顺手记 info（比如清理过期 .tmp），按位置断言会被它挤掉。
        /// </summary>
        private static bool ContainsLogLevel(IList<string> logs, string level)
        {
            if (logs == null || level == null)
            {
                return false;
            }

            string prefix = level + ":";
            for (int i = 0; i < logs.Count; i++)
            {
                string entry = logs[i];
                if (entry != null && entry.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static void Equal(object expected, object actual, string what)
        {
            string e = expected == null ? "null" : expected.ToString();
            string a = actual == null ? "null" : actual.ToString();
            if (string.Equals(e, a, StringComparison.Ordinal))
            {
                _passed++;
                Console.WriteLine("  [PASS] " + what + " == " + Truncate(e));
            }
            else
            {
                Fail(what + " 期望 " + Truncate(e) + " 实际 " + Truncate(a));
            }
        }

        private static void Throws<T>(Action action, string what) where T : Exception
        {
            try
            {
                action();
                Fail(what + " 期望抛出 " + typeof(T).Name + "，但没有抛");
            }
            catch (T)
            {
                _passed++;
                Console.WriteLine("  [PASS] " + what + " → " + typeof(T).Name);
            }
            catch (Exception ex)
            {
                Fail(what + " 期望 " + typeof(T).Name + "，实际 " + ex.GetType().Name);
            }
        }

        private static string Truncate(string text)
        {
            if (text == null || text.Length <= 60)
            {
                return text;
            }

            return text.Substring(0, 57) + "...";
        }

        // ══════════════ 用例实现 ══════════════

        /// <summary>原版 winget_table.py:53 display_width：汉字 2 列、ASCII 1 列。</summary>
        private static void CaseDisplayWidth()
        {
            Equal(4, EncodedText.DisplayWidth("名称"), "DisplayWidth(\"名称\")");
            Equal(4, EncodedText.DisplayWidth("Name"), "DisplayWidth(\"Name\")");
            Equal(0, EncodedText.DisplayWidth(""), "DisplayWidth(\"\")");
            Equal(2, EncodedText.DisplayWidth("\U0001F9A9"), "DisplayWidth(emoji) 代理对整体 2 列");
            Equal(1, EncodedText.DisplayWidth("e\u0301"), "DisplayWidth 组合字符 0 宽（e + 组合符 = 1）");
        }

        /// <summary>原版 winget_table.py:100 parse_list_output 中文表头 + 噪音行 + 分隔线。</summary>
        private static void CaseParseChineseHeader()
        {
            IList<RawPackage> result = WingetTableParser.Parse(WingetListCn);
            Equal(3, result.Count, "解析出 3 条记录");
            Equal("谷歌浏览器", result[0].Name, "[0] 名称");
            Equal("Google.Chrome", result[0].PackageId, "[0] ID");
            Equal("126.0.6", result[0].Version, "[0] 版本");
            Equal("", result[0].Available, "[0] 可用（空列）");
            Equal("winget", result[0].Source, "[0] 源");
            Equal("微软商店示例", result[1].Name, "[1] 名称");
            Equal("9NBLGGH4NNS1", result[1].PackageId, "[1] ID");
            Equal("2.7.1", result[1].Version, "[1] 版本");
            Equal("3.0.0", result[1].Available, "[1] 可用（有新版本）");
            Equal("msstore", result[1].Source, "[1] 源");
            Equal("Visual Studio Code", result[2].Name, "[2] 名称（含空格不切碎）");
            Equal("Microsoft.VisualStudioCode", result[2].PackageId, "[2] ID");
            Equal("1.90.0", result[2].Version, "[2] 版本");
            Equal("winget", result[2].Source, "[2] 源");
        }

        /// <summary>原版 winget_table.py:18 英文表头 {名称/Name} 双语标签。</summary>
        private static void CaseParseEnglishHeader()
        {
            IList<RawPackage> result = WingetTableParser.Parse(WingetListEn);
            Equal(2, result.Count, "解析出 2 条记录");
            Equal("Google Chrome", result[0].Name, "[0] Name");
            Equal("Google.Chrome", result[0].PackageId, "[0] Id");
            Equal("126.0.6", result[0].Version, "[0] Version");
            Equal("winget", result[0].Source, "[0] Source");
            Equal("VC++ Redist", result[1].Name, "[1] Name");
            Equal("Microsoft.VCRedist.2015+.x64", result[1].PackageId, "[1] Id");
            Equal("14.40.3", result[1].Version, "[1] Version");
            Equal("14.42.3", result[1].Available, "[1] Available");
            Equal("winget", result[1].Source, "[1] Source");
        }

        /// <summary>原版 winget_table.py:140 表头认不出来时按 2+ 空格兜底、从右认领字段。</summary>
        private static void CaseParseFallbackGaps()
        {
            IList<RawPackage> result = WingetTableParser.Parse(WingetListFallback);
            Equal(2, result.Count, "兜底解析出 2 条记录");
            Equal("谷歌浏览器", result[0].Name, "[0] name");
            Equal("Google.Chrome", result[0].PackageId, "[0] id");
            Equal("126.0.6", result[0].Version, "[0] version");
            Equal("", result[0].Available, "[0] available（兜底不产可用列）");
            Equal("winget", result[0].Source, "[0] source");
            Equal("记事本", result[1].Name, "[1] name");
            Equal("Microsoft.WindowsNotepad", result[1].PackageId, "[1] id");
            Equal("11.2404", result[1].Version, "[1] version");
            Equal("msstore", result[1].Source, "[1] source");
        }

        /// <summary>原版 winget_table.py:100 空文本返回空列表不抛。</summary>
        private static void CaseParseEmpty()
        {
            IList<RawPackage> result = WingetTableParser.Parse("");
            True(result != null, "空输入返回非 null");
            Equal(0, result.Count, "空输入 → 0 条");
            True(WingetTableParser.Parse(null) != null, "null 输入不抛");
        }

        /// <summary>原版 winget_cli.py 输出解码顺序 utf-8-sig → utf-8 → 936；BOM 必须剥掉。</summary>
        private static void CaseDecodeUtf8Bom()
        {
            byte[] raw = Encoding.UTF8.GetPreamble();
            byte[] body = Encoding.UTF8.GetBytes("名称 ID 版本");
            byte[] all = new byte[raw.Length + body.Length];
            Array.Copy(raw, 0, all, 0, raw.Length);
            Array.Copy(body, 0, all, raw.Length, body.Length);

            string decoded = EncodedText.Decode(all);
            Equal("名称 ID 版本", decoded, "BOM 被剥掉且内容不变");
            True(!decoded.StartsWith("\uFEFF", StringComparison.Ordinal), "首字符不是 \\uFEFF");
            Equal("名称 ID 版本", EncodedText.Decode(body), "无 BOM 的 UTF-8 正常解码");
        }

        /// <summary>原版 winget_cli.py：非 UTF-8 字节按本机代码页 936 解码。</summary>
        private static void CaseDecodeGbk()
        {
            byte[] raw = Encoding.GetEncoding(936).GetBytes("名称版本 winget");

            // 显式钉住 ANSI = 936（中文 Windows 的真实环境）：解码结果本来就取决于
            // 「本机 ANSI 是哪一页」，用 Encoding.Default 会让本用例在英文 Windows / CI
            // 上得到一个完全不同的结论（详见 EncodedText 里 P1-12 的说明）。
            Equal("名称版本 winget", EncodedText.Decode(raw, Encoding.GetEncoding(936)),
                  "GBK 字节解码为原文（ANSI=936）");

            // 本机就是 936 时，默认重载必须给出同样的结果 —— 守住「中文 Windows 行为不变」
            if (Encoding.Default.CodePage == 936)
            {
                Equal("名称版本 winget", EncodedText.Decode(raw), "本机 ANSI=936 时默认重载结果一致");
            }
        }

        /// <summary>emoji 名称：显示宽度 2 列且不把代理对切半（winget_table.py:86-97 SplitRow）。</summary>
        private static void CaseEmojiWidthAndParse()
        {
            Equal(9, EncodedText.DisplayWidth("测试🦊App"), "\"测试🦊App\" 宽度 = 4+2+2 = 9? 应为 4+2+3=9");
            IList<RawPackage> result = WingetTableParser.Parse(WingetListEmoji);
            Equal(1, result.Count, "emoji 行解析出 1 条");
            Equal("测试🦊App", result[0].Name, "emoji 名称完整不切半");
            Equal("Test.Emoji", result[0].PackageId, "ID 正确");
            Equal("1.0", result[0].Version, "版本正确");
            Equal("winget", result[0].Source, "源正确");
        }

        /// <summary>原版 catalog.py:74：源列 ∈ {winget, msstore} 才可重装。</summary>
        private static void CaseIsReinstallable()
        {
            True(PackageCatalog.IsReinstallable(new RawPackage("A", "a.b", "1.0", "", "winget")), "source=winget → true");
            True(PackageCatalog.IsReinstallable(new RawPackage("A", "a.b", "1.0", "", "msstore")), "source=msstore → true");
            True(PackageCatalog.IsReinstallable(new RawPackage("A", "a.b", "1.0", "", " winget ")), "source 带空白仍算（Trim）");
            True(!PackageCatalog.IsReinstallable(new RawPackage("A", "a.b", "1.0", "", "")), "source 空 → false");
            True(!PackageCatalog.IsReinstallable(new RawPackage("A", "MSIX\\Foo", "1.0", "", "")), "MSIX → false");
            True(!PackageCatalog.IsReinstallable(new RawPackage("A", "ARP\\Foo", "1.0", "", "")), "ARP（注册表）→ false");
            True(!PackageCatalog.IsReinstallable(null), "null → false");
        }

        /// <summary>
        /// 原版 catalog.py:36 关键词表 + catalog.py:82 名称或 ID 命中即算。
        /// 本轮改造 3：尾部追加 4 个窄词（vc_redist / net runtime / windowsdesktop.app / aspnetcore），
        /// 并新增 <see cref="PackageCatalog.MatchedDependencyKeyword"/> 暴露「命中的是哪个词」。
        /// </summary>
        private static void CaseIsDependencyKeyword()
        {
            True(PackageCatalog.IsDependencyKeyword(
                new RawPackage("x", "Microsoft.VCRedist.2015+.x64", "1", "", "winget")), "VCRedist ID → true");
            True(PackageCatalog.IsDependencyKeyword(
                new RawPackage("x", "Microsoft.DotNet.Runtime.8", "1", "", "winget")), "DotNet.Runtime ID → true");
            True(PackageCatalog.IsDependencyKeyword(
                new RawPackage("Visual C++ Redistributable", "Other.Id", "1", "", "winget")), "名称含 redistributable → true");
            True(!PackageCatalog.IsDependencyKeyword(
                new RawPackage("Google Chrome", "Google.Chrome", "1", "", "winget")), "普通软件 → false");
            True(!PackageCatalog.IsDependencyKeyword(null), "null → false");

            // 改造后 IsDependencyKeyword 复用 MatchedDependencyKeyword：新增词同样生效
            True(PackageCatalog.IsDependencyKeyword(
                new RawPackage("VC_redist.x64", "Microsoft.VC_redist.14", "1", "", "winget")),
                "vc_redist 命中 → IsDependencyKeyword true");

            // ── 关键词表：19 个，前 15 个顺序与拼写必须与原版逐字一致 ──
            Equal(19, PackageCatalog.DependencyKeywords.Length, "关键词表共 19 个（原版 15 + 新增 4）");
            string[] original15 =
            {
                "vcredist", "visualc++", "redistributable", "dotnet", "windowsappruntime", "vclibs",
                "ui.xaml", "appinstaller", "directx", "webview2", ".net framework", "net framework",
                "net.native", "desktopappruntime", "xna"
            };
            for (int i = 0; i < original15.Length; i++)
            {
                Equal(original15[i], PackageCatalog.DependencyKeywords[i],
                      "原版第 " + (i + 1).ToString(CultureInfo.InvariantCulture) + " 个关键词未变");
            }

            True(HasDependencyKeyword("vc_redist"), "新增关键词 vc_redist 存在");
            True(HasDependencyKeyword("net runtime"), "新增关键词 net runtime 存在");
            True(HasDependencyKeyword("windowsdesktop.app"), "新增关键词 windowsdesktop.app 存在");
            True(HasDependencyKeyword("aspnetcore"), "新增关键词 aspnetcore 存在");

            // ── 19 个词各自的命中用例（期望值均按 MatchedDependencyKeyword 的「首个命中」规则推演） ──
            string[][] hitCases =
            {
                new[] { "x", "Microsoft.VCRedist.2015+.x64", "vcredist" },
                new[] { "VisualC++ Runtime", "x.vendor", "visualc++" },
                new[] { "Redistributable Package", "x.vendor", "redistributable" },
                new[] { "x", "Microsoft.DotNet.Runtime.8", "dotnet" },
                new[] { "x", "Microsoft.WindowsAppRuntime.1.6", "windowsappruntime" },
                new[] { "x", "Microsoft.VCLibs.140.00", "vclibs" },
                new[] { "x", "Microsoft.UI.Xaml.2.8", "ui.xaml" },
                new[] { "x", "Microsoft.DesktopAppInstaller", "appinstaller" },
                new[] { "x", "Microsoft.DirectX", "directx" },
                new[] { "x", "Microsoft.EdgeWebView2Runtime", "webview2" },
                new[] { ".NET Framework 4.8", "x.vendor", ".net framework" },
                new[] { "NET Framework 4.8", "x.vendor", "net framework" },
                new[] { "x", "Microsoft.NET.Native.Framework.2.2", "net.native" },
                new[] { "x", "Microsoft.DesktopAppRuntime.1.0", "desktopappruntime" },
                new[] { "x", "Microsoft.XNAClassic", "xna" },
                new[] { "VC_redist.x64", "Microsoft.VC_redist.14", "vc_redist" },
                new[] { ".NET Runtime 8.0.1", "Some.Vendor.Legacy", "net runtime" },
                new[] { "Microsoft Windows Desktop App", "Microsoft.WindowsDesktop.App.Runtime", "windowsdesktop.app" },
                new[] { "ASP.NET Core Runtime 8.0", "Microsoft.AspNetCore.App", "aspnetcore" }
            };
            for (int i = 0; i < hitCases.Length; i++)
            {
                string[] item = hitCases[i];
                Equal(item[2], PackageCatalog.MatchedDependencyKeyword(item[0], item[1]),
                      "命中词 [" + item[2] + "] ← " + item[1]);
            }

            // ── 关键词顺序副作用（追加在尾部，不得抢走原来的命中词） ──
            Equal("vcredist", PackageCatalog.MatchedDependencyKeyword("VCRedist", "VCRedist"),
                  "VCRedist → vcredist（新增 vc_redist 不抢）");
            Equal("dotnet", PackageCatalog.MatchedDependencyKeyword(".NET Runtime 8.0.1", "Microsoft.DotNet.Runtime.8"),
                  "ID 里有 dotnet 时仍归 dotnet（net runtime 排在后面，不抢）");
            Equal("windowsdesktop.app",
                  PackageCatalog.MatchedDependencyKeyword("Microsoft Windows Desktop App", "Microsoft.WindowsDesktop.App.Runtime"),
                  "WindowsDesktop.App 归 windowsdesktop.app（不是 desktopappruntime：ID 里 desktopapp 后没有紧跟 runtime）");

            // ── 不命中/不误判 ──
            True(PackageCatalog.MatchedDependencyKeyword("Google.Chrome", "Google.Chrome") == null,
                 "Google.Chrome → null");
            True(PackageCatalog.MatchedDependencyKeyword(null, null) == null, "(null,null) → null 且不抛");
            True(PackageCatalog.MatchedDependencyKeyword("Microsoft Visual Studio Code", "Microsoft.VisualStudioCode") == null,
                 "VisualStudioCode 不被 visualc++ 误判");
            True(PackageCatalog.MatchedDependencyKeyword("Java Runtime", "Oracle.JavaRuntime") == null,
                 "单独的 runtime 不是关键词（Java 不被误判成运行库）");
        }

        private static bool HasDependencyKeyword(string keyword)
        {
            return Array.IndexOf(PackageCatalog.DependencyKeywords, keyword) >= 0;
        }

        /// <summary>原版 catalog.py:88 _id_kind：msix\ / arp\ / 含反斜杠 / 普通。</summary>
        private static void CaseIdKindOf()
        {
            Equal(IdKind.Msix, PackageCatalog.IdKindOf("MSIX\\App"), "msix\\ 前缀（大小写不敏感）→ Msix");
            Equal(IdKind.Registry, PackageCatalog.IdKindOf("ARP\\Demo"), "arp\\ 前缀 → Registry");
            Equal(IdKind.Registry, PackageCatalog.IdKindOf("HKCU\\Software\\Foo"), "其他反斜杠路径 → Registry");
            Equal(IdKind.Winget, PackageCatalog.IdKindOf("Google.Chrome"), "普通 ID → Winget");
            Equal(IdKind.Winget, PackageCatalog.IdKindOf(""), "空串 → Winget");
            Equal(IdKind.Winget, PackageCatalog.IdKindOf(null), "null → Winget");
        }

        /// <summary>原版 qt_app.py:1586-1590 分组常量与顺序（软件/运行库/winget 不支持）。</summary>
        private static void CaseGroups()
        {
            Equal("软件", Groups.Software, "分组名「软件」");
            Equal("运行库", Groups.Dependency, "分组名「运行库」");
            Equal("winget 不支持", Groups.Unsupported, "分组名「winget 不支持」");
            Equal(3, Groups.Order.Length, "固定三组");
            Equal(0, Groups.Rank(Groups.Software), "软件权重 0");
            Equal(1, Groups.Rank(Groups.Dependency), "运行库权重 1");
            Equal(2, Groups.Rank(Groups.Unsupported), "winget 不支持权重 2");

            var sw = new Package { Reinstallable = true, IsDependency = false };
            var dep = new Package { Reinstallable = true, IsDependency = true };
            var un = new Package { Reinstallable = false };
            Equal(Groups.Software, Groups.GroupOf(sw), "可重装∧非运行库 → 软件");
            Equal(Groups.Dependency, Groups.GroupOf(dep), "可重装∧运行库 → 运行库");
            Equal(Groups.Unsupported, Groups.GroupOf(un), "不可重装 → winget 不支持");
            True(Groups.IsKnown("软件") && Groups.IsKnown("winget 不支持") && !Groups.IsKnown("垃圾"), "IsKnown 校验");
        }

        /// <summary>原版 profiles.py:20 normalize_winget_version：v 前缀剥掉、不匹配回落 1.0.0。</summary>
        private static void CaseNormalizeVersion()
        {
            Equal("1.30.100-preview", ExportProfiles.NormalizeWingetVersion("v1.30.100-preview"), "v 前缀剥掉保留 preview");
            Equal("1.2.3", ExportProfiles.NormalizeWingetVersion("1.2.3"), "纯版本原样");
            Equal("1.0.0", ExportProfiles.NormalizeWingetVersion("unknown"), "unknown → 1.0.0");
            Equal("1.0.0", ExportProfiles.NormalizeWingetVersion(""), "空串 → 1.0.0");
            Equal("1.0.0", ExportProfiles.NormalizeWingetVersion(null), "null → 1.0.0");
        }

        /// <summary>
        /// 原版 profiles.py:26 build_winget_manifest：$schema、Sources 按源名排序
        /// （msstore &lt; winget，msstore 在前）、Packages 只有 PackageIdentifier。
        /// </summary>
        private static void CaseBuildManifest()
        {
            var wingetPkg = new Package { PackageIdentifier = "Google.Chrome", Source = "winget", Reinstallable = true };
            var msStorePkg = new Package { PackageIdentifier = "9NBLGGH4NNS1", Source = "msstore", Reinstallable = true };
            var wingetPkg2 = new Package { PackageIdentifier = "Microsoft.VisualStudioCode", Source = "winget", Reinstallable = true };
            var unsupported = new Package { PackageIdentifier = "ARP\\Legacy", Source = "", Reinstallable = false };

            string manifest = ExportProfiles.BuildManifest(
                new List<Package> { wingetPkg, msStorePkg, wingetPkg2, unsupported }, "v1.30.100-preview");

            True(!manifest.StartsWith("\uFEFF", StringComparison.Ordinal), "manifest 无 BOM 字符");
            True(manifest.EndsWith("\n", StringComparison.Ordinal), "manifest 以换行结尾");
            True(manifest.Contains("\"PackageIdentifier\""), "含 PackageIdentifier 键");
            True(!manifest.Contains("\"Version\""), "不写 Version（下架不炸）");

            JsonValue root = JsonReader.Parse(manifest);
            Equal(ExportProfiles.SchemaUrl, root.Get("$schema").AsString(), "$schema 为官方 2.0 地址");
            Equal(2, root.Get("Sources").Count, "Sources 只有 winget/msstore 两个");
            JsonValue firstSource = null;
            JsonValue secondSource = null;
            int i = 0;
            foreach (JsonValue entry in root.Get("Sources").Items)
            {
                if (i == 0)
                {
                    firstSource = entry;
                }
                else if (i == 1)
                {
                    secondSource = entry;
                }

                i++;
            }

            True(firstSource != null && secondSource != null, "Sources 两项都在");
            Equal("msstore", firstSource.Get("SourceDetails").Get("Name").AsString(), "msstore 排在前面（字典序）");
            Equal("StoreEdgeFD", firstSource.Get("SourceDetails").Get("Identifier").AsString(), "msstore SourceDetails");
            Equal("winget", secondSource.Get("SourceDetails").Get("Name").AsString(), "winget 排在后面");
            Equal("Microsoft.Winget.Source_8wekyb3d8bbwe", secondSource.Get("SourceDetails").Get("Identifier").AsString(), "winget SourceDetails");
            Equal("1.30.100-preview", root.Get("WinGetVersion").AsString(), "WinGetVersion 数字开头");
            Equal(1, CountMembers(firstSource.Get("Packages").Items.GetEnumerator()), "msstore 包条目 1 个");
            foreach (JsonValue item in firstSource.Get("Packages").Items)
            {
                Equal(1, CountObjectMembers(item), "Packages 条目只有 PackageIdentifier 一个键");
                True(item.Get("PackageIdentifier").AsString().Length > 0, "PackageIdentifier 非空");
            }
        }

        private static int CountMembers(IEnumerator<JsonValue> enumerator)
        {
            int count = 0;
            while (enumerator.MoveNext())
            {
                count++;
            }

            return count;
        }

        private static int CountObjectMembers(JsonValue value)
        {
            int count = 0;
            foreach (KeyValuePair<string, JsonValue> member in value.Members)
            {
                count++;
            }

            return count;
        }

        /// <summary>原版 profiles.py:26 空选择列表 → Sources 空数组，不抛异常。</summary>
        private static void CaseBuildManifestEmpty()
        {
            string manifest = ExportProfiles.BuildManifest(new List<Package>(), "unknown");
            JsonValue root = JsonReader.Parse(manifest);
            Equal(0, root.Get("Sources").Count, "Sources 为空数组");
            Equal("1.0.0", root.Get("WinGetVersion").AsString(), "WinGetVersion 回落 1.0.0");
            Equal(ExportProfiles.SchemaUrl, root.Get("$schema").AsString(), "$schema 仍在");

            string manifestNull = ExportProfiles.BuildManifest(null, "unknown");
            JsonValue rootNull = JsonReader.Parse(manifestNull);
            Equal(0, rootNull.Get("Sources").Count, "null 选择集合同样不抛");
        }

        /// <summary>原版 profiles.py:95：chcp 936 / --ignore-unavailable / %~dp0 / CRLF / 结尾 CRLF。</summary>
        private static void CaseRestoreBatBody()
        {
            byte[] bytes = ExportProfiles.BuildRestoreBat("apps.json", 3, 1);
            Encoding gbk = Encoding.GetEncoding(936);
            string text = gbk.GetString(bytes);

            True(text.StartsWith("@echo off\r\n", StringComparison.Ordinal), "以 @echo off 开头");
            True(text.Contains("chcp 936"), "含 chcp 936（cmd 代码页）");
            True(text.Contains("title 恢复软件清单"), "标题与原版一致");
            True(text.Contains("cd /d \"%~dp0\""), "cd /d %~dp0");
            True(text.Contains("--ignore-unavailable"), "含 --ignore-unavailable");
            True(text.Contains("winget import -i \"%~dp0apps.json\""), "winget import 指向清单");
            True(text.Contains("其中 1 个来自微软商店 msstore"), "msstore 数量提示（msstore>0）");
            True(text.EndsWith("\r\n", StringComparison.Ordinal), "结尾是 CRLF");
            True(text.Contains("[x] 未找到 winget，请先安装「应用安装程序 / App Installer」。"),
                 "winget 缺失提示文案与原版一致");
            // 不允许孤立 \n（没有 \r 的换行）
            True(!HasLoneLf(text), "全篇没有孤立 \\n");
            // msstore=0 时提示行换成 echo.
            byte[] bytes0 = ExportProfiles.BuildRestoreBat("apps.json", 3, 0);
            string text0 = Encoding.GetEncoding(936).GetString(bytes0);
            True(text0.Contains("echo."), "msstore=0 时用 echo. 占位");
            True(!text0.Contains("个来自微软商店"), "msstore=0 时无商店提示");
        }

        /// <summary>
        /// 按「整行命令」定位：返回以 <paramref name="commandPrefix"/> 开头的行的起始偏移，找不到 -1。
        /// 只认行首——<c>rem</c>/<c>echo</c> 的说明文字里常出现同名字样，直接 IndexOf 会锚错行
        /// （本项目已经因此误判过两次：`winget import` 撞上说明句、`winget pin remove` 撞上开场提示）。
        /// </summary>
        private static int CommandLineIndex(string text, string commandPrefix)
        {
            int index = 0;
            while (index < text.Length)
            {
                int end = text.IndexOf("\r\n", index, StringComparison.Ordinal);
                if (end < 0)
                {
                    end = text.Length;
                }

                string line = text.Substring(index, end - index).TrimStart();
                if (line.StartsWith(commandPrefix, StringComparison.Ordinal))
                {
                    return index;
                }

                index = end + 2;
            }

            return -1;
        }

        /// <summary>取 <paramref name="offset"/> 所在整行（不含行尾 CRLF）。</summary>
        private static string LineAt(string text, int offset)
        {
            if (offset < 0 || offset >= text.Length)
            {
                return string.Empty;
            }

            int end = text.IndexOf("\r\n", offset, StringComparison.Ordinal);
            return end < 0 ? text.Substring(offset) : text.Substring(offset, end - offset);
        }

        private static int CountOccurrences(string text, string sub)
        {
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(sub, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += sub.Length;
            }

            return count;
        }

        private static bool HasLoneLf(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n' && (i == 0 || text[i - 1] != '\r'))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>原版 profiles.py:83：basename 防目录穿越、% 双写防变量展开。</summary>
        private static void CaseRestoreBatEscape()
        {
            string text = Encoding.GetEncoding(936).GetString(ExportProfiles.BuildRestoreBat("a%b.json", 1, 0));
            True(text.Contains("a%%b.json"), "% 双写为 %%");
            True(!text.Contains("a%b.json\""), "未转义的 % 不出现在 import 行");

            string safe = Encoding.GetEncoding(936).GetString(ExportProfiles.BuildRestoreBat("..\\..\\evil.json", 1, 0));
            True(safe.Contains("evil.json"), "只保留文件名 evil.json");
            True(!safe.Contains(".."), "不含 .. 目录穿越片段");

            string empty = Encoding.GetEncoding(936).GetString(ExportProfiles.BuildRestoreBat("", 1, 0));
            True(empty.Contains("apps.json"), "空文件名回落 apps.json");
        }

        /// <summary>
        /// Clash Verge 必须**最后导入**：<c>winget import</c> 按 JSON 数组顺序逐个安装，
        /// 所以在它所属的 source 组内被挪到末尾。同时锁住「不跨组搬」——搬错组会装错源。
        /// </summary>
        private static void CaseDeferredImportOrder()
        {
            var clash = new Package { PackageIdentifier = "ClashVergeRev.ClashVergeRev", Source = "winget", Reinstallable = true };
            var chrome = new Package { PackageIdentifier = "Google.Chrome", Source = "winget", Reinstallable = true };
            var code = new Package { PackageIdentifier = "Microsoft.VisualStudioCode", Source = "winget", Reinstallable = true };
            var store = new Package { PackageIdentifier = "9NBLGGH4NNS1", Source = "msstore", Reinstallable = true };

            // Clash 放在输入最前面：导出的 winget 组里它必须跑到最后
            string manifest = ExportProfiles.BuildManifest(
                new List<Package> { clash, chrome, code, store }, "v1.30.100-preview");
            JsonValue root = JsonReader.Parse(manifest);

            var wingetIds = new List<string>();
            JsonValue lastSource = null;
            foreach (JsonValue entry in root.Get("Sources").Items)
            {
                lastSource = entry;
                if (!string.Equals(entry.Get("SourceDetails").Get("Name").AsString(), "winget",
                                   StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (JsonValue item in entry.Get("Packages").Items)
                {
                    wingetIds.Add(item.Get("PackageIdentifier").AsString());
                }
            }

            Equal(3, wingetIds.Count, "winget 组仍是 3 个包（没丢没多）");
            Equal("ClashVergeRev.ClashVergeRev", wingetIds[2], "Clash 排在 winget 组末尾");
            Equal("Google.Chrome", wingetIds[0], "其余包保持输入顺序（稳定分区）");
            Equal("Microsoft.VisualStudioCode", wingetIds[1], "其余包保持输入顺序（稳定分区）");

            // msstore 字典序在前、winget 在后，所以「组内末尾」等价于「整份清单最后」
            string lastId = string.Empty;
            foreach (JsonValue item in lastSource.Get("Packages").Items)
            {
                lastId = item.Get("PackageIdentifier").AsString();
            }

            Equal("ClashVergeRev.ClashVergeRev", lastId, "整份清单最后导入的也是它");

            foreach (JsonValue entry in root.Get("Sources").Items)
            {
                if (!string.Equals(entry.Get("SourceDetails").Get("Name").AsString(), "msstore",
                                   StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (JsonValue item in entry.Get("Packages").Items)
                {
                    True(item.Get("PackageIdentifier").AsString() != "ClashVergeRev.ClashVergeRev",
                         "Clash 没有被搬到 msstore 组（否则会装错源）");
                }
            }

            // 包 ID 大小写不敏感：实际清单里大小写不一定跟常量完全一致
            var lower = new Package { PackageIdentifier = "clashvergerev.clashvergerev", Source = "winget", Reinstallable = true };
            var lowerIds = new List<string>();
            foreach (JsonValue entry in JsonReader.Parse(
                         ExportProfiles.BuildManifest(new List<Package> { lower, chrome }, "1.30.0")).Get("Sources").Items)
            {
                foreach (JsonValue item in entry.Get("Packages").Items)
                {
                    lowerIds.Add(item.Get("PackageIdentifier").AsString());
                }
            }

            Equal(2, lowerIds.Count, "小写场景 2 个包");
            Equal("clashvergerev.clashvergerev", lowerIds[1], "小写 ID 同样被挪到末尾");
        }

        /// <summary>
        /// 恢复脚本的升级阶段必须排除 Clash Verge：<c>winget upgrade</c> **没有** <c>--exclude</c>
        /// （v1.30 实测仍没有），只能用阻断性包钉——blocking pin 的包不进入 <c>--all</c> 的候选。
        /// 并且「已有该包包钉时不动」：用户自己钉的，脚本无权替他撤销。
        /// </summary>
        private static void CaseRestoreBatDeferredRules()
        {
            string text = Encoding.GetEncoding(936).GetString(ExportProfiles.BuildRestoreBat("apps.json", 3, 0));

            True(!text.Contains("{{"), "模板占位符已全部替换（无残留 {{）");
            True(text.Contains("--id ClashVergeRev.ClashVergeRev --exact --blocking"), "升级前打阻断性包钉");
            True(text.Contains("winget pin remove --id ClashVergeRev.ClashVergeRev --exact"), "升级后撤销包钉");
            True(text.Contains("findstr /i /c:\"ClashVergeRev.ClashVergeRev\""), "先探测是否已有包钉");
            // 只看真正执行的命令行：rem/echo 里的说明文字会提到 --exclude，不能算数
            bool upgradeLineHasExclude = false;
            foreach (string line in text.Split(new[] { "\r\n" }, StringSplitOptions.None))
            {
                string command = line.TrimStart();
                if (command.StartsWith("winget upgrade", StringComparison.OrdinalIgnoreCase)
                    && command.IndexOf("--exclude", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    upgradeLineHasExclude = true;
                }
            }

            True(!upgradeLineHasExclude, "upgrade 命令行不带 --exclude（winget 没有这个参数）");

            int add = text.IndexOf("winget pin add", StringComparison.Ordinal);
            int upgrade = text.IndexOf("winget upgrade --all", StringComparison.Ordinal);
            // LastIndexOf：开场提示里也有一句「请手动执行 winget pin remove …」，那不是真清理
            int remove = text.LastIndexOf("winget pin remove", StringComparison.Ordinal);
            True(add >= 0, "存在 pin add");
            True(upgrade > add, "pin add 在 upgrade --all 之前");
            True(remove > upgrade, "pin remove 在 upgrade --all 之后");

            True(text.IndexOf("set \"WP_TEMP_PIN=\"", StringComparison.Ordinal) >= 0,
                 "临时标记先清零（防上一次运行残留）");
            True(CountOccurrences(text, "WP_TEMP_PIN") >= 4, "标记的置位/判断/清理齐全（≥4 处）");
            True(text.Contains("排在最后导入"), "import 前告知它最后导入");
            True(!HasLoneLf(text), "全篇没有孤立 \\n");

            // winget 自身升级：单独一条命令，且必须在 --all 之前——
            // 批量升级跑到 winget 那一步会整体中止（winget-cli #4283），
            // 而自升级又常报 0x80073d02「包正在使用」却其实已经装上（#3377），故只提示不中断。
            int selfUpg = CommandLineIndex(text, "winget upgrade --id Microsoft.AppInstaller");
            True(selfUpg > 0, "单独一条升级 winget 自身（不再靠 --all 顺手升）");
            string selfUpgText = LineAt(text, selfUpg);
            True(selfUpgText.Contains("--accept-package-agreements")
                 && selfUpgText.Contains("--accept-source-agreements"),
                 "自升级带 agreements（干净机器上不会停在源协议交互提示）");
            int upgAll = text.IndexOf("winget upgrade --all", StringComparison.Ordinal);
            True(upgAll > 0 && selfUpg < upgAll,
                 "自升级在 --all 之前（否则批量升级会被 winget 自升级打断）");
            int selfCheck = text.IndexOf("if errorlevel 1 echo", selfUpg, StringComparison.Ordinal);
            True(selfCheck > selfUpg, "自升级之后有 errorlevel 检查（失败要可见）");
            // 注意匹配的是命令行 `winget import -i`，不是开场那句面向用户的说明文字
            True(text.IndexOf("winget import -i", StringComparison.Ordinal) > selfCheck,
                 "errorlevel 检查在 import 之前（提示完继续导入）");
            True(!text.Contains("Add-AppxPackage"), "不再装 winget 预览版（该步已移除）");

            // 旧版 winget（pin 是 1.6 才有的子命令）下必须整步跳过升级：
            // 钉不住就硬升 = 把代理升断 = 后面导入全崩，正是脚本最该防的失败模式。
            int upg = text.IndexOf("winget upgrade --all", StringComparison.Ordinal);
            int skipOld = text.IndexOf("goto :after_upgrade", StringComparison.Ordinal);
            True(text.Contains("if not errorlevel 1 goto :pin_ok"), "先探测 pin 能力，不支持则跳步");
            True(skipOld > 0 && text.IndexOf("\r\n:after_upgrade", StringComparison.Ordinal) > upg,
                 "跳转目标在 upgrade --all 之后（真的跳过了，不是空跳）");
            int pinAdd = text.IndexOf("winget pin add", StringComparison.Ordinal);
            True(pinAdd > 0
                 && text.IndexOf("if not errorlevel 1 goto :do_upgrade", pinAdd, StringComparison.Ordinal) > pinAdd,
                 "pin add 成功才升级（钉不住就别升）");

            // 整机升级的破坏面远大于「恢复清单」，必须有显式 Y 确认。
            // 位置有两重要求：在 upgrade 之前（不确认不准升），也在 pin add 之前——
            // 若用户在这个提示处 Ctrl+C 或直接关窗口，此时 pin 还没建，机器上不会留残留。
            int confirm = text.IndexOf("set /p \"WP_CONFIRM=", StringComparison.Ordinal);
            True(confirm > 0, "整机升级前有交互确认");
            True(text.Contains("if /i \"%WP_CONFIRM:~0,1%\"==\"Y\" goto :pin_do"),
                 "只有 Y（取首字符）才继续升级");
            True(confirm < upg, "确认在 upgrade --all 之前");
            True(confirm < add, "确认在 pin add 之前（提示处中断不会留下临时包钉）");

            // 输入解析容错：剥引号（防 if 的引号配对被打乱）→ 去空格（Y␣ / ␣Y / yes 都算同意）。
            // 两条都必须夹在 set /p 与判断之间，顺序不能反。
            int stripQuote = text.IndexOf("set \"WP_CONFIRM=%WP_CONFIRM:\"=%\"", confirm, StringComparison.Ordinal);
            int stripSpace = text.IndexOf("set \"WP_CONFIRM=%WP_CONFIRM: =%\"", confirm, StringComparison.Ordinal);
            True(stripQuote > confirm, "剥掉输入里的引号");
            True(stripSpace > stripQuote, "再去掉输入里的空格（空格不影响判定）");

            // 提示行要能在一屏 80 列里放下：cmd 的 set /p 不会续行，超宽会折到下一行，
            // 用户看到的输入位置就和提示分了家。宽度按中文 2 列算（EncodedText.DisplayWidth）。
            int promptStart = confirm + "set /p \"WP_CONFIRM=".Length;
            int promptEnd = text.IndexOf('"', promptStart);
            string promptText = text.Substring(promptStart, promptEnd - promptStart);
            True(promptText.Contains("直接回车=跳过"), "提示写明「直接回车=跳过」，与空值即跳过的实现一致");
            int promptWidth = EncodedText.DisplayWidth(promptText);
            True(promptWidth <= 80, "提示行 " + promptWidth + " 列（≤80，不折行）");

            // import 失败必须可见并非零退出（原版无论成败都打印「执行结束」）
            int imp = text.IndexOf("winget import -i", StringComparison.Ordinal);
            True(text.IndexOf("导入未全部成功", StringComparison.Ordinal) > imp, "import 失败有明确提示");
            True(text.LastIndexOf("exit /b 1", StringComparison.Ordinal) > imp,
                 "import 失败以非零码退出（前面 winget 缺失那处 exit /b 1 不算）");
        }

        /// <summary>
        /// 恢复脚本的「环境探测与调用卫生」（本轮 bat 审计 #6–#10）：<br/>
        /// #6 管理员判定不能被 Server 服务状态带偏（net session 服务停掉时管理员也会失败）；<br/>
        /// #7 脚本不能继承父 cmd 的 extensions / 延迟展开状态；<br/>
        /// #8/#10 随「环境准备三步 → 两步」作废（App Runtime 与 winget 预览版都不再安装），<br/>
        /// 改为反向断言，锁住「这两步是有意删掉的，以后不许重新长回来」；<br/>
        /// #9 chcp 936 有代码页依赖，改动要能还原。<br/>
        /// #6–#9 只锚「整行命令」，不锚自然语言说明——模板里解释这些改动的 rem 会提到同样字样；
        /// #8/#10 反过来是全文反向断言，所以这两步删掉后模板里连字样都不许再出现。
        /// </summary>
        private static void CaseRestoreBatEnvHygiene()
        {
            string text = Encoding.GetEncoding(936).GetString(ExportProfiles.BuildRestoreBat("apps.json", 3, 0));
            True(!text.Contains("{{"), "占位符已全部替换（无残留 {{）");

            // ── #7 显式 setlocal ────────────────────────────────────────────────
            int setlocal = CommandLineIndex(text, "setlocal");
            int chcpLine = CommandLineIndex(text, "chcp 936");
            True(setlocal > 0, "#7 显式 setlocal（不继承父 cmd 状态）");
            True(chcpLine > setlocal, "#7 setlocal 在 chcp 之前（代码页改动受 setlocal 保护）");
            string setlocalText = LineAt(text, setlocal);
            True(setlocalText.Contains("EnableExtensions"), "#7 显式 EnableExtensions");
            True(setlocalText.Contains("DisableDelayedExpansion"),
                 "#7 显式关延迟展开：路径/文件名里的 ! 不会被当变量吞掉");

            // ── #9 chcp 936 的代码页依赖 ────────────────────────────────────────
            True(LineAt(text, chcpLine).Contains(">nul 2>&1"),
                 "#9 chcp 936 连 stderr 一起吞（否则精简系统会喷 Invalid code page）");
            int capture = CommandLineIndex(text, "for /f");
            True(capture > 0 && capture < chcpLine, "#9 改代码页之前先抓下旧值");
            True(text.Contains("chcp 2^>nul") || LineAt(text, capture).Contains("chcp"),
                 "#9 旧值来自 chcp 自身的输出（不写死 936/65001）");
            Equal(3, CountOccurrences(text, "chcp %WP_OLDCP%"),
                  "#9 三条出口（winget 缺失 / 导入失败 / 正常结束）都还原代码页");
            True(text.Contains("if defined WP_OLDCP chcp"), "#9 抓不到旧值时还原语句自动 no-op");
            True(text.Contains("本机没有 936 代码页"), "#9 没有 936 时明确提示（乱码但不中断）");

            // ── #6 管理员判定：两个信号取并集 ───────────────────────────────────
            int fltmc = CommandLineIndex(text, "fltmc");
            int netSession = CommandLineIndex(text, "net session");
            True(fltmc > 0, "#6 fltmc 参与探测（走筛选器管理器，不依赖 Server 服务）");
            True(netSession > fltmc, "#6 fltmc 先探，net session 只作后备");
            Equal(2, CountOccurrences(text, "if not errorlevel 1 set \"WP_IS_ADMIN=1\""),
                  "#6 两个探测任一成功即视为管理员（不被服务状态误判）");
            True(text.IndexOf("\r\n:admin_ok", StringComparison.Ordinal) > netSession,
                 "#6 汇合点 :admin_ok 在两个探测之后");
            True(text.Contains("if defined WP_IS_ADMIN goto :admin_done"), "#6 判定为管理员就跳过提示");
            True(!text.Contains("net session >nul 2>nul\r\nif errorlevel 1 ("),
                 "#6 不再单独拿 net session 当唯一依据（旧写法已移除）");

            // ── #8 / #10 已随「三步环境准备 → 两步」作废 ──────────────────────────
            // App Runtime 与升级 winget 无关；预览版也不再安装。改成反向断言：
            // 锁住这两步是有意删除的，而不是漏改。
            True(!text.Contains("WindowsAppRuntime"), "#8 不再安装额外的运行时组件（该步已移除）");
            True(!text.Contains("Add-AppxPackage"), "#10 不再用 Add-AppxPackage 装预览版");
            True(!text.Contains("getwingetpreview"), "#10 预览版 URL 不再出现");
            True(!text.Contains("powershell"), "#10 不再调用 PowerShell（已无需要它的步骤）");
            True(text.Contains("=== 环境准备 [1/2]") && text.Contains("=== 环境准备 [2/2]"),
                 "步骤编号收敛为 [1/2] 与 [2/2]");
            True(!text.Contains("[3/3]") && !text.Contains("[2/3]"), "旧的三步编号已彻底消失");
        }

        /// <summary>
        /// T18c：TXT 清单 = **全部非可重装包一项不丢 + 分两区展示**。
        /// 「建议手动安装」区在前（连续编号），「大概率不用手动装」区在后并按
        /// 运行库 / 系统自带 / 驱动 / 清单已含 / 附属组件 分小组（只是移后，不是删除）。
        /// 同时锁住：可重装包不出现、内部包键不外泄、CRLF 换行、分区内按名称排序。
        /// </summary>
        private static void CaseUninstallableTxtNoFilter()
        {
            var runtime = new Package
            {
                Name = "Microsoft Visual C++ Redistributable", PackageIdentifier = "VC.Redist",
                Version = "2022", Reinstallable = false, IsDependency = true
            };
            var builtin = new Package
            {
                Name = "Windows Calculator", PackageIdentifier = @"msix\microsoft.windowscalculator_11__8wekyb3d8bbwe",
                Version = "11.0", Reinstallable = false, IdKind = WingetManagerWpf.Models.IdKind.Msix
            };
            var driver = new Package
            {
                Name = "Realtek Audio Driver", PackageIdentifier = "Realtek.Audio",
                Version = "1.0", Reinstallable = false
            };
            var registry = new Package
            {
                Name = "Some Utility", PackageIdentifier = @"arp\machine\x64\{GUID}",
                Version = "3.2", Reinstallable = false, IdKind = WingetManagerWpf.Models.IdKind.Registry
            };
            var reinstallable = new Package
            {
                Name = "Google Chrome", PackageIdentifier = "Google.Chrome",
                Version = "120", Reinstallable = true, Source = "winget"
            };

            var all = new List<Package> { driver, runtime, reinstallable, registry, builtin };
            string txt = ExportProfiles.BuildUninstallableTxt(all);

            // 全部 4 个非可重装包都在，一个都没被筛掉
            True(txt.Contains("Microsoft Visual C++ Redistributable"), "运行库仍在 TXT 里（没被删）");
            True(txt.Contains("Windows Calculator"), "系统自带仍在 TXT 里（没被删）");
            True(txt.Contains("Realtek Audio Driver"), "驱动仍在 TXT 里（没被删）");
            True(txt.Contains("Some Utility"), "无独立安装包的注册表项照列");
            True(!txt.Contains("Google Chrome"), "可重装包不进 TXT");

            // 总览与两区计数
            True(txt.Contains("共 4 项：建议手动安装 1 项 · 大概率不用手动装 3 项"),
                 "顶部总览：总数 + 两区计数");
            True(txt.Contains("【建议手动安装】1 项"), "第一区标题带计数");
            True(txt.Contains("【大概率不用手动装】3 项：运行库 1 · 系统自带 1 · 驱动 1"),
                 "第二区标题带总类计数（DescribeReasons 口径）");

            // 分区归属：主程序候选在前，系统/运行库/驱动在后
            int manualPos = txt.IndexOf("【建议手动安装】", StringComparison.Ordinal);
            int autoPos = txt.IndexOf("【大概率不用手动装】", StringComparison.Ordinal);
            int utilityPos = txt.IndexOf("Some Utility", StringComparison.Ordinal);
            int runtimePos = txt.IndexOf("Microsoft Visual C++", StringComparison.Ordinal);
            True(manualPos > 0 && autoPos > manualPos, "第一区在第二区之前");
            True(utilityPos > manualPos && utilityPos < autoPos, "Some Utility 落在「建议手动安装」区");
            True(runtimePos > autoPos, "运行库落在「大概率不用手动装」区");

            // 建议手动安装区：编号 + 版本 + 类型标签，不带打不出来的勾选框
            True(txt.Contains("1. Some Utility  v3.2  [无独立安装包]"),
                 "建议手动安装项带编号 + 版本 + 类型标签");
            True(!txt.Contains("☐"), "纯文本里打不了勾，不输出 ☐ 勾选框");

            // 第二区按原因分小组，顺序 = 运行库 → 系统自带 → 驱动
            True(txt.Contains("── 运行库（1 项："), "运行库小组标题");
            True(txt.Contains("── 系统自带（1 项："), "系统自带小组标题");
            True(txt.Contains("── 驱动（1 项："), "驱动小组标题");
            int builtinPos = txt.IndexOf("Windows Calculator", StringComparison.Ordinal);
            True(runtimePos > autoPos && builtinPos > runtimePos, "小组顺序：运行库 → 系统自带");

            // 版本
            True(txt.Contains("v2022"), "逐项带版本");
            True(txt.Contains("v11.0") && txt.Contains("v1.0"), "系统自带 / 驱动也带版本");

            // 内部包键不外泄
            True(!txt.Contains(@"arp\machine") && !txt.Contains("8wekyb3d8bbwe"), "系统内部包键不写进 TXT");

            // 格式：CRLF、无 HTML 痕迹、连续编号
            True(!HasLoneLf(txt), "全部 CRLF，无孤立 \\n");
            True(!txt.Contains("<") && !txt.Contains("<!DOCTYPE"), "纯文本，无 HTML 标签");
            True(txt.Contains("1. ") && txt.Contains("2. ") && txt.Contains("3. ") && txt.Contains("4. "),
                 "编号跨两区连续（1..4）");
        }

        /// <summary>
        /// 「无法自动重装清单」：**单文件 HTML**（有意替换掉原版 txt）。锁住结构、分节、
        /// 勾选 key、筛选/搜索、统计卡、搜官网链接、空集合、以及「不再输出内部源名」。
        /// </summary>
        private static void CaseUninstallableList()
        {
            var alpha = new Package { Name = "alpha", PackageIdentifier = "Alpha.Id", Version = "1.0", Source = "", Reinstallable = false };
            var beta = new Package
            {
                Name = "Beta", PackageIdentifier = "Beta.Id", Version = "", Source = "ARP",
                IdKind = WingetManagerWpf.Models.IdKind.Registry, Reinstallable = false
            };

            string html = ExportProfiles.BuildUninstallableHtml(new List<Package> { beta, alpha });
            True(html.StartsWith("<!DOCTYPE html>\r\n", StringComparison.Ordinal), "以 DOCTYPE 开头");
            True(html.Contains("<meta charset=\"utf-8\">"), "声明 UTF-8（写盘无 BOM 也能正确显示中文）");
            True(html.EndsWith("</html>\r\n", StringComparison.Ordinal), "以 </html> + CRLF 收尾");
            True(!HasLoneLf(html), "没有孤立 \\n");
            True(html.Contains("无法自动重装清单 · 2 项"), "标题带总项数");
            True(html.Contains("待装") && html.Contains("已装好") && html.Contains("完成度"), "三个统计卡都在");
            True(html.Contains("data-filter=\"all\"") && html.Contains("data-filter=\"todo\"")
                 && html.Contains("data-filter=\"done\""), "全部/未装/已装筛选");
            True(html.Contains("id=\"q\"") && html.Contains("搜软件名"), "带搜索框");
            True(html.Contains("需要手动重装 <em>2</em>"), "正文只有一节「需要手动重装」，带计数");
            True(!html.Contains("<section>\r\n<h2>系统组件"), "运行库不再单独成节（全部走自动排除）");
            True(!html.Contains("class=\"excluded\""), "没有可排除的项时不输出折叠块");
            True(html.Contains("data-key=\"alpha.id\""), "复选框带稳定 key（localStorage 用）");
            True(html.Contains(">alpha</span>") && html.Contains(">v1.0</span>"), "名称与版本分开渲染");
            True(html.Contains(">搜官网</a>"), "每项有搜官网入口");
            True(html.Contains("bing.com/search?q="), "搜索链接指向必应（国内可直连）");

            int alphaIndex = html.IndexOf("data-key=\"alpha.id\"", StringComparison.Ordinal);
            int betaIndex = html.IndexOf("data-key=\"beta.id\"", StringComparison.Ordinal);
            True(alphaIndex > 0 && betaIndex > 0 && alphaIndex < betaIndex, "按名称小写排序（alpha 在 Beta 前）");

            // ── 外观与可读性（导出 HTML 审计 #1–#8）─────────────────────────
            // 三级文字（版本号/导出时间/节说明/页脚）必须过 AA 4.5：旧值 #8b93a1 只有 2.89
            True(html.Contains("--ink3:#667080"), "浅色三级文字用 #667080（对 bg 4.67、对卡片 5.01）");
            Equal(1, CountOccurrences(html, "--ink3:#8b93a1"), "浅色不再用 #8b93a1（2.89 不达标），只剩暗色那一处");
            True(html.Contains("--warn:#95570a"), "警告标签文字加深到 #95570a（11px 小字需 4.5）");
            True(html.Contains("nav button.on{color:#0f1216}"), "暗色下选中按钮改深字（白字配 #5b93ff 只有 2.97）");

            // 打印：不能靠背景色表达勾选。经济模式丢弃背景，蓝底白勾会变成两张空框
            True(html.Contains("input[type=checkbox]:checked::after{border-color:#000}"),
                 "打印时对勾改成黑色（不依赖背景色也能看出勾没勾）");
            True(!html.Contains("print-color-adjust"),
                 "没有引入 print-color-adjust:exact（会把暗色 --card 的列表整块打成黑底）");
            True(html.Contains("ul,li{background:#fff;border-color:#c8c8c8}"), "打印强制白底（暗色下 --card 是深色）");
            True(html.Contains("li.done{opacity:1}"), "打印时取消已装项淡化（低分辨率打印会糊成灰块）");

            // 折行：break-all 会切碎英文单词，而中文本来就能在字间断行
            True(!html.Contains("word-break:break-all"), "不再用 word-break:break-all");
            True(html.Contains("overflow-wrap:anywhere"), "改用 overflow-wrap:anywhere（仅在超宽时断）");

            // 零命中兜底：否则筛选/搜索没结果时整页只剩标题与「待装 N」，看着像坏了
            True(html.Contains("id=\"empty\"") && html.Contains("没有匹配的条目"), "有零命中兜底提示");
            True(html.Contains("getElementById('empty')"), "JS 按命中数切换兜底提示");

            // 同名不同架构：x64/x86 是两个独立包（32 位程序要 x86 runtime），两个都得装。
            // 但它们名字与版本一字不差，不标架构用户只会以为「怎么重复了两遍」。
            var ink64 = new Package
            {
                Name = "Ink", PackageIdentifier = @"msix\ink_1.0.0.0_x64__8wekyb3d8bbwe",
                Version = "1.0", Source = "msix", IdKind = WingetManagerWpf.Models.IdKind.Msix
            };
            var ink86 = new Package
            {
                Name = "Ink", PackageIdentifier = @"msix\ink_1.0.0.0_x86__8wekyb3d8bbwe",
                Version = "1.0", Source = "msix", IdKind = WingetManagerWpf.Models.IdKind.Msix
            };
            var solo = new Package
            {
                Name = "Solo", PackageIdentifier = @"arp\machine\x64\{GUID}",
                Version = "2.0", Source = "", IdKind = WingetManagerWpf.Models.IdKind.Registry
            };
            string dup = ExportProfiles.BuildUninstallableHtml(new List<Package> { ink64, ink86, solo });
            Equal(2, CountOccurrences(dup, "class=\"arch\""), "重名的两条各标一次架构（共 2 处）");
            True(dup.Contains(">x64</span>") && dup.Contains(">x86</span>"), "架构值取自包键而非名称猜测");
            int soloPos = dup.IndexOf(">Solo</span>", StringComparison.Ordinal);
            True(soloPos > 0
                 && dup.IndexOf("class=\"arch\"", soloPos, StringComparison.Ordinal) < 0,
                 "独名项不标架构（否则整页都是没有信息量的后缀）");
            True(dup.Contains("title=\"同名的 x64 与其它架构是两个独立包，都要装\""),
                 "架构标记带解释性 title，点不出也能看懂");

            string empty = ExportProfiles.BuildUninstallableHtml(new List<Package>());
            True(empty.Contains("<style>") && empty.Contains(".wrap{max-width:820px;margin:0 auto"),
                 "空清单也带完整样式（旧版只有 class 名没有 <style>，导出的是无样式裸页）");
            True(empty.Contains("（没有这类软件，全部都能自动重装）"),
                 "空集合文案与原版逐字一致（qa_verify 有对照检查，不能顺手改写）");
            True(!empty.Contains("<ul>") && !empty.Contains("<section>"), "空集合不输出列表与分节");
        }

        /// <summary>
        /// HTML 清单的类型标签与说明：MSIX / 注册表 / 源不可用三类各给不同标签；
        /// 注册表登记是默认情况不再逐项写说明；用户数据必须转义；内部路径不出现在可见文本里。
        /// </summary>
        private static void CaseUninstallableListSections()
        {
            var app = new Package
            {
                Name = "A & B <工具>", PackageIdentifier = "Some.App", Version = "2.0", Source = "",
                IdKind = WingetManagerWpf.Models.IdKind.Winget, Reinstallable = false, IsDependency = false
            };
            var store = new Package
            {
                Name = "某商店应用", PackageIdentifier = "msix\\SomeStore_1.0_x64", Version = "1.0", Source = "msix",
                IdKind = WingetManagerWpf.Models.IdKind.Msix, Reinstallable = false, IsDependency = false
            };
            var desktop = new Package
            {
                Name = "某桌面软件", PackageIdentifier = "ARP\\Machine\\X64\\{GUID}", Version = "3.1", Source = "",
                IdKind = WingetManagerWpf.Models.IdKind.Registry, Reinstallable = false, IsDependency = false
            };
            var vc = new Package
            {
                Name = "Microsoft Visual C++ 2015-2022 Redistributable (x64)",
                PackageIdentifier = "ARP\\Machine\\X64\\{GUID-VC}", Version = "14.38.33130", Source = "",
                IdKind = WingetManagerWpf.Models.IdKind.Registry, Reinstallable = false, IsDependency = true
            };

            string html = ExportProfiles.BuildUninstallableHtml(new List<Package> { vc, store, app, desktop });

            // 运行库被排除后正文只剩 2 条；它没有消失，而是进了折叠块（带原因）
            True(html.Contains("需要手动重装 <em>3</em>"), "正文 3 项（winget / msix / 注册表各一）");
            True(!html.Contains("<section>\r\n<h2>系统组件"), "运行库不再单独成节");
            True(html.Contains("已自动隐藏 1 项（运行库 1）"), "折叠块标题带条数与分类计数");
            True(html.Contains("class=\"excluded\""), "有被排除项时输出折叠块");
            int hiddenPos = html.IndexOf("Microsoft Visual C++ 2015-2022 Redistributable", StringComparison.Ordinal);
            True(hiddenPos > html.IndexOf("class=\"excluded\"", StringComparison.Ordinal),
                 "被排除项的名字出现在折叠块里，不是凭空消失");
            True(html.IndexOf("需要手动重装", StringComparison.Ordinal) < html.IndexOf("class=\"excluded\"", StringComparison.Ordinal),
                 "正文在折叠块之前（先看要装的，再看被藏起来的）");

            True(html.Contains(">商店应用</span>"), "MSIX 标签：商店应用");
            True(html.Contains("Microsoft Store → 库"), "MSIX 说明指到商店「库」");
            True(html.Contains(">无独立安装包</span>"), "注册表标签：无独立安装包");
            True(html.Contains(">源不可用</span>"), "winget 形态标签：源不可用");
            True(html.Contains("可按 ID 搜官方下载页：Some.App"), "winget 形态给出可搜的 ID");

            True(html.Contains("A &amp; B &lt;工具&gt;"), "名称里的 & < > 已转义");
            True(!html.Contains("A & B <工具>"), "不出现未转义的原始名");
            True(!html.Contains(">ARP\\Machine"), "注册表内部路径不作为可见文本");
            True(!html.Contains(">msix\\SomeStore"), "MSIX 内部 ID 不作为可见文本");

            // 全被排除时不能说「全部都能自动重装」—— 那是另一回事，页面上必须区分
            string allHidden = ExportProfiles.BuildUninstallableHtml(new List<Package> { vc });
            True(allHidden.Contains("其中 1 项无法自动重装，但都属于运行库，已自动隐藏。"),
                 "全被排除时，空页仍说明「这 1 项去哪了」");
        }

        /// <summary>
        /// T65 导出清单的自动排除（运行库 / 系统自带 / 驱动 / 清单已含）。
        /// <para>
        /// 关键回归锁是最后两条：**厂商段不能参与强匹配**。第一版没区分「Microsoft.Edge 的
        /// 第一段是厂商名」和「Edge 是产品名」，结果任何含 Microsoft 的名字都被判成
        /// 「清单里已有」，把 Microsoft 365、Visual Studio 这类真正要手装的软件全藏了 ——
        /// 这是真实数据上跑出来的，不是假想的边界。
        /// </para>
        /// </summary>
        private static void CaseUninstallableExclusion()
        {
            var wingetList = new List<Package>
            {
                new Package
                {
                    Name = "Mozilla Firefox", PackageIdentifier = "Mozilla.Firefox", Source = "winget",
                    Reinstallable = true
                },
                new Package
                {
                    Name = "LocalSend", PackageIdentifier = "LocalSend.LocalSend", Source = "winget",
                    Reinstallable = true
                },
                new Package
                {
                    Name = "Edge 相关工具", PackageIdentifier = "Microsoft.Edge", Source = "winget",
                    Reinstallable = true
                }
            };

            var candidates = new List<Package>
            {
                // 保留：真正需要手动装的（第二条是「厂商名不得误判」的靶子）
                new Package { Name = "夸克网盘", PackageIdentifier = "arp\\user\\x64\\{Q}", IdKind = WingetManagerWpf.Models.IdKind.Registry },
                new Package { Name = "Microsoft 365 企业应用版", PackageIdentifier = "arp\\machine\\x64\\o365", IdKind = WingetManagerWpf.Models.IdKind.Registry },
                // 运行库
                new Package { Name = "Microsoft Visual C++ 2015 Redistributable", PackageIdentifier = "arp\\machine\\x64\\{VC}", IdKind = WingetManagerWpf.Models.IdKind.Registry },
                // 系统自带：靠本地化名字
                new Package { Name = "截图工具", PackageIdentifier = "msix\\microsoft.screensketch_11.0_x64__8wekyb3d8bbwe", IdKind = WingetManagerWpf.Models.IdKind.Msix },
                // 系统自带：靠 msix 家族前缀（名字是本地化的，只有家族名稳定）
                new Package { Name = "记事本", PackageIdentifier = "msix\\microsoft.windowsnotepad_11.0_x64__8wekyb3d8bbwe", IdKind = WingetManagerWpf.Models.IdKind.Msix },
                // 驱动
                new Package { Name = "Realtek Audio Driver", PackageIdentifier = "arp\\machine\\x86\\{RT}", IdKind = WingetManagerWpf.Models.IdKind.Registry },
                // 清单已含：服务类条目，只有厂商段能对上
                new Package { Name = "Mozilla Maintenance Service", PackageIdentifier = "arp\\machine\\x64\\mozillamaintenance", IdKind = WingetManagerWpf.Models.IdKind.Registry },
                // 清单已含：包含关系
                new Package { Name = "LocalSend MSIX Helper", PackageIdentifier = "msix\\localsend.app_1.0.0.0_x64__jmy6vb", IdKind = WingetManagerWpf.Models.IdKind.Msix }
            };

            string html = ExportProfiles.BuildUninstallableHtml(candidates, wingetList);

            Equal(2, CountOccurrences(html, "class=\"item\""), "8 条里只有 2 条进正文");
            True(html.Contains("无法自动重装清单 · 2 项"), "标题与统计卡用的是排除后的条数");
            True(html.Contains("已自动隐藏 6 项（运行库 1 · 系统自带 2 · 驱动 1 · 清单已含 2）"),
                 "四类计数逐项正确（且只列非零项、按固定顺序）");

            Equal(1, CountOccurrences(html, ">夸克网盘</span>"), "保留项在正文里只出现一次（没被同时写进折叠块）");
            Equal(1, CountOccurrences(html, ">Microsoft 365 企业应用版</span>"),
                  "含 Microsoft 的真实软件没被误判成「清单已含」");

            True(html.Contains(">运行库</span>") && html.Contains(">系统自带</span>")
                 && html.Contains(">驱动</span>") && html.Contains(">清单已含</span>"), "折叠块逐条标了原因");
            True(html.Contains("Mozilla Maintenance Service"), "服务类条目靠厂商段弱匹配命中");
            True(html.Contains("LocalSend MSIX Helper"), "包含关系命中（LocalSend 是清单里的包）");
            Equal(1, CountOccurrences(html, ">Realtek Audio Driver</span>"), "驱动项只在折叠块里出现一次");

            // 不传 all 时退回旧行为：没有清单可比，只能按前三类过滤
            string standalone = ExportProfiles.BuildUninstallableHtml(candidates);
            True(standalone.Contains("已自动隐藏 4 项"), "没有 winget 清单时不猜重复（只排运行库/系统自带/驱动）");
        }

        /// <summary>
        /// T66 三处漏判回归：火绒右键菜单扩展 → 运行库；系统 WebP 编解码扩展 → 系统自带；
        /// 微信共享目标（Weixin）→ 清单已含（显式别名表命中 Tencent.WeChat.Universal）。
        /// <para>
        /// 锚点取 <see cref="ExportProfiles.SplitUninstallable"/> 的结构化结果（按包键找原因），
        /// 不在 HTML 文本里做自然语言 IndexOf —— 正文和折叠块都可能出现同一软件名，字符串命中会假锚。
        /// 三条全被排除时走空清单模板（没有折叠块），HTML 那条断言整句锚定 HIDDEN_NOTE 的去向说明，
        /// 不锚「运行库」这种散词。
        /// </para>
        /// </summary>
        private static void CaseUninstallableExclusionRegressions()
        {
            var wingetList = new List<Package>
            {
                new Package
                {
                    Name = "WeChat", PackageIdentifier = "Tencent.WeChat.Universal",
                    Source = "winget", Reinstallable = true
                }
            };
            var candidates = new List<Package>
            {
                new Package
                {
                    Name = "HRContextMenu",
                    PackageIdentifier = @"msix\hrcontextmenu_1.0.0.0_neutral__m6ed0pe7fcjg8",
                    IdKind = WingetManagerWpf.Models.IdKind.Msix
                },
                new Package
                {
                    Name = "WebP 映像扩展",
                    PackageIdentifier = @"msix\microsoft.webpimageextension_1.2.47.0_x64__8wekyb3d8bbwe",
                    IdKind = WingetManagerWpf.Models.IdKind.Msix
                },
                new Package
                {
                    Name = "Weixin",
                    PackageIdentifier = @"msix\weixinshare_1.0.0.0_neutral__fv0hcek9q9tbw",
                    IdKind = WingetManagerWpf.Models.IdKind.Msix
                }
            };

            UninstallableSelection selection = ExportProfiles.SplitUninstallable(candidates, wingetList);
            Equal(0, selection.Keep.Count, "三条漏判不再留在「需要手动重装」正文");
            Equal(3, selection.Hidden.Count, "三条都进了自动排除区");
            Equal(ExcludeReason.Dependency,
                  ReasonOfExcluded(selection, @"msix\hrcontextmenu_1.0.0.0_neutral__m6ed0pe7fcjg8"),
                  "HRContextMenu（火绒右键菜单扩展）→ 运行库/依赖");
            Equal(ExcludeReason.Builtin,
                  ReasonOfExcluded(selection, @"msix\microsoft.webpimageextension_1.2.47.0_x64__8wekyb3d8bbwe"),
                  "WebP 映像扩展（随系统更新）→ 系统自带");
            Equal(ExcludeReason.Duplicate,
                  ReasonOfExcluded(selection, @"msix\weixinshare_1.0.0.0_neutral__fv0hcek9q9tbw"),
                  "Weixin → 清单已含（别名表命中 WeChat）");

            string html = ExportProfiles.BuildUninstallableHtml(candidates, wingetList);
            True(html.Contains("其中 3 项无法自动重装，但都属于运行库、系统自带、清单已含，已自动隐藏。"),
                 "全部隐藏时走空模板，note 逐类说明去向（整句锚定，不锚散词）");

            // 误杀边界锁：contextmenu 只扫**显示名**，绝不扫包键。PixPin 的包键含
            // pixpincontextmenu，但显示名是正经软件名且不在清单里 → 必须留在 Keep、Reason=None。
            // 这条一旦回归（比如改成按 key 匹配），PixPin 会被静默藏掉，用户重装后漏装。
            const string pixPinKey = @"msix\pixpincontextmenu_1.0.0.0_x64__xxx";
            var pixPinCandidates = new List<Package>
            {
                new Package
                {
                    Name = "PixPin", PackageIdentifier = pixPinKey,
                    IdKind = WingetManagerWpf.Models.IdKind.Msix
                }
            };
            UninstallableSelection pixPinSelection =
                ExportProfiles.SplitUninstallable(pixPinCandidates, wingetList);
            True(pixPinSelection.Keep.Count == 1
                 && string.Equals(pixPinSelection.Keep[0].PackageIdentifier, pixPinKey, StringComparison.Ordinal)
                 && ReasonOfExcluded(pixPinSelection, pixPinKey) == ExcludeReason.None,
                 "PixPin 包键含 pixpincontextmenu 但显示名是 PixPin → Keep/None（不按包键匹配）");
        }

        /// <summary>
        /// T67 夸克网盘别名归一回归：注册表条目显示名是中文「夸克网盘」，winget 清单里是
        /// <c>Alibaba.QuarkCloudDrive</c>，两者没有任何共同 token。整标识符归一化后是
        /// <c>alibabaquarkclouddrive</c>（点号去掉、两段拼接），中文名经显式别名表映射到
        /// 同一个 key 才能命中 Duplicate。锚点为 <see cref="ExportProfiles.SplitUninstallable"/>
        /// 的结构化结果（按包键取原因），不在 HTML 文本里做自然语言 IndexOf。
        /// </summary>
        private static void CaseQuarkCloudDriveAlias()
        {
            const string quarkKey = @"arp\user\x64\{6fcbefa0-dd11-4eb0-a87d-46daf26bf2b7}_is1";
            var wingetList = new List<Package>
            {
                new Package
                {
                    Name = "Quark Cloud Drive", PackageIdentifier = "Alibaba.QuarkCloudDrive",
                    Source = "winget", Reinstallable = true
                }
            };
            var candidates = new List<Package>
            {
                new Package { Name = "夸克网盘", PackageIdentifier = quarkKey }
            };

            UninstallableSelection selection = ExportProfiles.SplitUninstallable(candidates, wingetList);
            Equal(0, selection.Keep.Count, "夸克网盘不再留在「需要手动重装」正文");
            Equal(1, selection.Hidden.Count, "夸克网盘进了自动排除区");
            Equal(ExcludeReason.Duplicate, ReasonOfExcluded(selection, quarkKey),
                  "夸克网盘 → 清单已含（别名归一到 Alibaba.QuarkCloudDrive）");

            // 反向边界：清单里没有夸克时，不能凭「网盘」二字或别名表本身猜重复。
            UninstallableSelection withoutQuark =
                ExportProfiles.SplitUninstallable(candidates, new List<Package>());
            True(withoutQuark.Keep.Count == 1
                 && ReasonOfExcluded(withoutQuark, quarkKey) == ExcludeReason.None,
                 "清单无夸克网盘时仍保留、原因为 None（别名表只在有清单包时生效）");
        }

        /// <summary>
        /// T68 附加产物归主（第五类排除）：Office 三项 + VS 字体包判 Satellite，
        /// 五个主程序留在正文。锚点一律取 <see cref="ExportProfiles.SplitUninstallable"/>
        /// 的结构化结果（按包键取原因），不在 HTML 文本里对软件名做 IndexOf 假锚。
        /// <para>
        /// 误杀边界：① 主程序名含 microsoft 365 / visual studio 不命中精确特征；
        /// ② 独立工具 Office Toolbox Pro 无特征也无宿主；③ 只有 actionsserver 无宿主时保留；
        /// ④ 两个孤立 Office 附加产物不得互相当宿主；⑤ aimgr 名字含 microsoft 365 但自身是
        /// 附加产物，不得冒充宿主；⑥ 宿主侧已去掉裸 office / vs，仅含宽词的无关包不是宿主。
        /// </para>
        /// </summary>
        private static void CaseSatelliteOfHost()
        {
            const string deepSeekKey = @"msix\chat.deepseek.com-a7e55cb8_1.0.0.0_neutral__w2jz3x6ee1x0m";
            const string office365Key = @"arp\machine\x64\o365proplusretail - zh-cn";
            const string vsInstallerKey = @"arp\machine\x64\{6f320b93-ee3c-4826-85e0-adf79f8d4c61}";
            const string vsBuildKey = @"arp\machine\x86\37f690cd";
            const string ldPlayerKey = @"arp\machine\x86\leidian14";
            const string actionsKey = @"msix\microsoft.office.actionsserver_16.0.20527.20192_neutral__8wekyb3d8bbwe";
            const string pushKey = @"msix\microsoft.officepushnotificationutility_16.0.20527.20192_neutral__8wekyb3d8bbwe";
            const string aiMgrKey = @"msix\aimgr_0.20.63.0_x64__8wekyb3d8bbwe";
            const string fontsKey = @"arp\machine\x86\{1851460e-0e63-4117-b5ba-25a2f045801b}";
            const string toolboxKey = @"arp\machine\x64\{11111111-2222-3333-4444-555555555555}";
            const string officeTemplateKey = @"arp\machine\x64\{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}";
            const string vsTemplateKey = @"arp\machine\x64\{bbbbbbbb-cccc-dddd-eeee-ffffffffffff}";

            // 真实快照形状：主程序与附加产物都是非可重装包，同批传入（all 含全部包）。
            var batch = new List<Package>
            {
                new Package { Name = "DeepSeek", PackageIdentifier = deepSeekKey, IdKind = WingetManagerWpf.Models.IdKind.Msix },
                new Package { Name = "Microsoft 365 企业应用版 - zh-cn", PackageIdentifier = office365Key, IdKind = WingetManagerWpf.Models.IdKind.Registry },
                new Package { Name = "Microsoft Visual Studio Installer", PackageIdentifier = vsInstallerKey, IdKind = WingetManagerWpf.Models.IdKind.Registry },
                new Package { Name = "Visual Studio 生成工具 2022", PackageIdentifier = vsBuildKey, IdKind = WingetManagerWpf.Models.IdKind.Registry },
                new Package { Name = "雷电模拟器14", PackageIdentifier = ldPlayerKey, IdKind = WingetManagerWpf.Models.IdKind.Registry },
                new Package { Name = "Microsoft.Office.ActionsServer", PackageIdentifier = actionsKey, IdKind = WingetManagerWpf.Models.IdKind.Msix },
                new Package { Name = "OfficePushNotificationsUtility", PackageIdentifier = pushKey, IdKind = WingetManagerWpf.Models.IdKind.Msix },
                new Package { Name = "Local AI Manager for Microsoft 365", PackageIdentifier = aiMgrKey, IdKind = WingetManagerWpf.Models.IdKind.Msix },
                new Package { Name = "vs_CoreEditorFonts", PackageIdentifier = fontsKey, IdKind = WingetManagerWpf.Models.IdKind.Registry }
            };

            UninstallableSelection selection = ExportProfiles.SplitUninstallable(batch, batch);
            Equal(5, selection.Keep.Count, "五个主程序仍在正文");
            Equal(4, selection.Hidden.Count, "四个附属组件进了排除区");
            Equal(ExcludeReason.Satellite, ReasonOfExcluded(selection, actionsKey),
                  "Microsoft.Office.ActionsServer → 附属组件（Office 家族）");
            Equal(ExcludeReason.Satellite, ReasonOfExcluded(selection, pushKey),
                  "OfficePushNotificationsUtility → 附属组件（Office 家族）");
            Equal(ExcludeReason.Satellite, ReasonOfExcluded(selection, aiMgrKey),
                  "Local AI Manager for Microsoft 365 → 附属组件（aimgr 特征）");
            Equal(ExcludeReason.Satellite, ReasonOfExcluded(selection, fontsKey),
                  "vs_CoreEditorFonts → 附属组件（VS 家族）");

            True(InKeep(selection, deepSeekKey), "DeepSeek 仍在正文");
            True(InKeep(selection, office365Key), "Microsoft 365 企业应用版仍在正文（Office 宿主）");
            True(InKeep(selection, vsInstallerKey), "Microsoft Visual Studio Installer 仍在正文");
            True(InKeep(selection, vsBuildKey), "Visual Studio 生成工具 2022 仍在正文（VS 宿主）");
            True(InKeep(selection, ldPlayerKey), "雷电模拟器14 仍在正文");
            Equal(4, selection.CountOf(ExcludeReason.Satellite), "新增第五类分项：附属组件计 4 项");

            string html = ExportProfiles.BuildUninstallableHtml(batch, batch);
            True(html.Contains("<summary>已自动隐藏 4 项（附属组件 4），点击展开</summary>"),
                 "折叠块按新增原因计数（整元素锚定）");
            Equal(5, CountOccurrences(html, "class=\"item\""), "正文只剩五个主程序");

            // 边界① 主程序名含家族关键词（microsoft 365 / visual studio）也不会命中精确特征
            True(ReasonOfExcluded(selection, office365Key) == ExcludeReason.None
                 && ReasonOfExcluded(selection, vsInstallerKey) == ExcludeReason.None
                 && ReasonOfExcluded(selection, vsBuildKey) == ExcludeReason.None,
                 "主程序本身不会被判成附属组件");

            // 边界② 独立工具：名字含 office（家族关键词），但没有附加产物特征、也没有宿主
            var toolboxBatch = new List<Package>
            {
                new Package { Name = "Office Toolbox Pro", PackageIdentifier = toolboxKey }
            };
            UninstallableSelection toolboxSelection = ExportProfiles.SplitUninstallable(toolboxBatch, toolboxBatch);
            True(toolboxSelection.Keep.Count == 1
                 && ReasonOfExcluded(toolboxSelection, toolboxKey) == ExcludeReason.None,
                 "独立工具 Office Toolbox Pro（无精确特征、无宿主）→ Keep/None");

            // 边界③ 宿主不在同批：只有 actionsserver，没有任何 Microsoft 365 / office 包
            var orphanBatch = new List<Package>
            {
                new Package { Name = "Microsoft.Office.ActionsServer", PackageIdentifier = actionsKey,
                              IdKind = WingetManagerWpf.Models.IdKind.Msix }
            };
            UninstallableSelection orphanSelection = ExportProfiles.SplitUninstallable(orphanBatch, orphanBatch);
            True(orphanSelection.Keep.Count == 1
                 && ReasonOfExcluded(orphanSelection, actionsKey) == ExcludeReason.None,
                 "宿主 Microsoft 365 不存在时保守保留 actionsserver（不误杀孤立组件）");

            // 边界④ 两个孤立 Office 附加产物成批：删除真实主程序后不得互相当宿主
            var isolatedBatch = new List<Package>
            {
                new Package { Name = "Microsoft.Office.ActionsServer", PackageIdentifier = actionsKey,
                              IdKind = WingetManagerWpf.Models.IdKind.Msix },
                new Package { Name = "OfficePushNotificationsUtility", PackageIdentifier = pushKey,
                              IdKind = WingetManagerWpf.Models.IdKind.Msix }
            };
            UninstallableSelection isolatedSelection = ExportProfiles.SplitUninstallable(isolatedBatch, isolatedBatch);
            Equal(2, isolatedSelection.Keep.Count, "孤立 actionserver + push 两项都留在正文");
            True(ReasonOfExcluded(isolatedSelection, actionsKey) == ExcludeReason.None
                 && ReasonOfExcluded(isolatedSelection, pushKey) == ExcludeReason.None,
                 "孤立 Office 两项原因均为 None（不得互相当宿主）");

            // 边界⑤ 候选自身若也是附加产物就不能当宿主：aimgr 名字里带 microsoft 365，
            // 收紧前它会给 actionserver 冒充宿主；feature-skip 后两者都留在正文。
            var fakeHostBatch = new List<Package>
            {
                new Package { Name = "Microsoft.Office.ActionsServer", PackageIdentifier = actionsKey,
                              IdKind = WingetManagerWpf.Models.IdKind.Msix },
                new Package { Name = "Local AI Manager for Microsoft 365", PackageIdentifier = aiMgrKey,
                              IdKind = WingetManagerWpf.Models.IdKind.Msix }
            };
            UninstallableSelection fakeHostSelection = ExportProfiles.SplitUninstallable(fakeHostBatch, fakeHostBatch);
            True(fakeHostSelection.Keep.Count == 2
                 && ReasonOfExcluded(fakeHostSelection, actionsKey) == ExcludeReason.None,
                 "aimgr 虽含 microsoft 365 但自身是附属组件，不得给 actionserver 当宿主");

            // 边界⑥ 宿主侧已去掉裸 office / vs：仅名字含宽词的无关包不是宿主
            var bareOfficeBatch = new List<Package>
            {
                new Package { Name = "Local AI Manager for Microsoft 365", PackageIdentifier = aiMgrKey },
                new Package { Name = "Microsoft Office 模板库", PackageIdentifier = officeTemplateKey }
            };
            UninstallableSelection bareOfficeSelection = ExportProfiles.SplitUninstallable(bareOfficeBatch, bareOfficeBatch);
            True(bareOfficeSelection.Keep.Count == 2
                 && ReasonOfExcluded(bareOfficeSelection, aiMgrKey) == ExcludeReason.None,
                 "仅名字含裸 office 的模板库不能当 aimgr 的宿主");

            var bareVsBatch = new List<Package>
            {
                new Package { Name = "vs_CoreEditorFonts", PackageIdentifier = fontsKey },
                new Package { Name = "VS 模板库", PackageIdentifier = vsTemplateKey }
            };
            UninstallableSelection bareVsSelection = ExportProfiles.SplitUninstallable(bareVsBatch, bareVsBatch);
            True(bareVsSelection.Keep.Count == 2
                 && ReasonOfExcluded(bareVsSelection, fontsKey) == ExcludeReason.None,
                 "仅名字含裸 vs 的模板库不能当字体包的宿主");
        }

        /// <summary>按包键判断某包是否留在正文；找不到就是没留住，让断言显式失败。</summary>
        private static bool InKeep(UninstallableSelection selection, string key)
        {
            for (int i = 0; i < selection.Keep.Count; i++)
            {
                if (string.Equals(selection.Keep[i].PackageIdentifier ?? string.Empty, key, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>按包键从排除结果取原因；找不到时返回 None，让断言显式失败而不是空跑。</summary>
        private static ExcludeReason ReasonOfExcluded(UninstallableSelection selection, string key)
        {
            for (int i = 0; i < selection.Hidden.Count; i++)
            {
                Package package = selection.Hidden[i].Package;
                if (string.Equals(package.PackageIdentifier ?? string.Empty, key, StringComparison.Ordinal))
                {
                    return selection.Hidden[i].Reason;
                }
            }

            return ExcludeReason.None;
        }

        /// <summary>原版 fsio.py:17 atomic_write_text：覆盖写、失败清理、无临时文件残留。</summary>
        private static void CaseAtomicText()
        {
            string dir = NewTempDir();
            string path = Path.Combine(dir, "data.txt");
            File.WriteAllText(path, "OLD-CONTENT");

            AtomicFile.WriteTextAtomic(path, "NEW-CONTENT\r\n第二行", Encoding.UTF8);
            Equal("NEW-CONTENT\r\n第二行", File.ReadAllText(path), "覆盖后内容完整");
            True(Directory.GetFiles(dir, "*.tmp").Length == 0, "无 .tmp 残留");

            AtomicFile.WriteTextAtomic(path, "", null);
            Equal(string.Empty, File.ReadAllText(path), "空文本可写");
            True(Directory.GetFiles(dir, "*.tmp").Length == 0, "空文本写盘同样无残留");
        }

        /// <summary>原版 fsio.py:40：UTF-8 无 BOM、2 空格缩进、尾随换行、中文不转义。</summary>
        private static void CaseAtomicJson()
        {
            string dir = NewTempDir();
            string path = Path.Combine(dir, "out.json");
            var payload = JsonValue.NewObject();
            payload.Set("名称", JsonValue.From("值"));
            payload.Set("n", JsonValue.From(3));

            AtomicFile.WriteJsonAtomic(path, payload);
            byte[] bytes = File.ReadAllBytes(path);
            True(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), "无 BOM");
            string text = Encoding.UTF8.GetString(bytes);
            True(text.Contains("\"名称\": \"值\""), "中文原样输出（ensure_ascii=False）且 2 空格缩进");
            True(text.Contains("\"n\": 3"), "整数不带小数尾巴");
            True(text.EndsWith("\n", StringComparison.Ordinal), "尾随换行");
            JsonValue round = JsonReader.Parse(text);
            Equal("值", round.Get("名称").AsString(), "写出的 JSON 可被自己解析");
        }

        /// <summary>原版 json.dumps(..., ensure_ascii=False) 的等价序列化与解析回环。</summary>
        private static void CaseJsonRoundtrip()
        {
            var root = JsonValue.NewObject();
            root.Set("中文", JsonValue.From("引号\"反斜杠\\换行\n制表\t"));
            var arr = JsonValue.NewArray();
            arr.Add(JsonValue.From(true));
            arr.Add(JsonValue.From(false));
            arr.Add(JsonValue.Null);
            arr.Add(JsonValue.From(42));
            arr.Add(JsonValue.From(-2.5));
            root.Set("list", arr);
            var nested = JsonValue.NewObject();
            nested.Set("deep", JsonValue.NewArray(new[] { JsonValue.From("x") }));
            root.Set("nested", nested);

            string text = JsonWriter.Serialize(root);
            JsonValue parsed = JsonReader.Parse(text);
            string text2 = JsonWriter.Serialize(parsed);
            Equal(text, text2, "序列化 → 解析 → 序列化 稳定不变");

            Equal("引号\"反斜杠\\换行\n制表\t", parsed.Get("中文").AsString(), "特殊字符回环不丢");
            int boolCount = 0;
            foreach (JsonValue item in parsed.Get("list").Items)
            {
                if (item.IsBool && item.TryGetBool(out bool flag) && flag)
                {
                    boolCount++;
                }
            }

            Equal(1, boolCount, "数组回环后恰好 1 个 true");
            True(text.Contains("\\\""), "引号被转义");
            True(text.Contains("\\\\"), "反斜杠被转义为 \\\\");
            True(text.Contains("\\n"), "换行被转义");
            True(text.Contains("中文"), "中文不转义");
        }

        /// <summary>原版读老文件时 BOM 会留在文本里：解析器必须容忍（metadata.py:150）。</summary>
        private static void CaseJsonBom()
        {
            JsonValue value = JsonReader.Parse("\uFEFF{\"a\": 1}");
            Equal(1, value.Get("a").AsLong(), "带 BOM 的 JSON 正常解析");
        }

        /// <summary>非法 JSON 抛 BadRequestException（原版 core/errors.py BadRequest，调用方回退默认）。</summary>
        private static void CaseJsonInvalid()
        {
            Throws<BadRequestException>(delegate { JsonReader.Parse("{\"a\": }"); }, "缺值");
            Throws<BadRequestException>(delegate { JsonReader.Parse("{\"a\": 1,}"); }, "尾逗号不容忍");
            Throws<BadRequestException>(delegate { JsonReader.Parse("not json"); }, "纯垃圾");
            Throws<BadRequestException>(delegate { JsonReader.Parse("{\"a\" 1}"); }, "缺冒号");
            JsonValue ignored;
            True(!JsonReader.TryParse("{bad", out ignored), "TryParse 失败返回 false");
        }

        /// <summary>原版 settings 读写：回环保存/读取；损坏文件静默回退默认值。</summary>
        private static void CaseSettingsStore()
        {
            string dir = NewTempDir();
            string path = Path.Combine(dir, "settings.json");
            var store = new SettingsStore(path, null);

            // 文件缺失 → 默认
            AppSettings loaded = store.Load();
            Equal((int)Metrics.WindowWidth, loaded.WindowWidth, "缺文件 → 默认窗宽");
            True(!loaded.HasWindowPosition, "缺文件 → 无窗口坐标");

            var settings = new AppSettings
            {
                WindowX = 100,
                WindowY = 50,
                WindowWidth = 1300,
                WindowHeight = 900,
                Maximized = true,
                LogHeight = 200,
                LogExpanded = false,
                Category = "运行库",
                ExportPath = "D:\\apps.json"
            };
            store.Save(settings);

            AppSettings again = new SettingsStore(path, null).Load();
            Equal(100, again.WindowX, "回环 WindowX");
            Equal(50, again.WindowY, "回环 WindowY");
            Equal(1300, again.WindowWidth, "回环 WindowWidth");
            Equal(900, again.WindowHeight, "回环 WindowHeight");
            True(again.Maximized, "回环 Maximized");
            Equal(200, again.LogHeight, "回环 LogHeight");
            True(!again.LogExpanded, "回环 LogExpanded");
            Equal("运行库", again.Category, "回环 Category");
            Equal("D:\\apps.json", again.ExportPath, "回环 ExportPath");

            File.WriteAllText(path, "{ 这是半截 JSON", Encoding.UTF8);
            AppSettings corrupted = new SettingsStore(path, null).Load();
            Equal((int)Metrics.WindowWidth, corrupted.WindowWidth, "损坏文件 → 默认窗宽");
            Equal((int)Metrics.LogDefault, corrupted.LogHeight, "损坏文件 → 默认日志高度");
            Equal(string.Empty, corrupted.Category, "损坏文件 → 空分组");
        }

        /// <summary>原版 qt_app 勾选读取 isinstance(x,bool) / 老文件兼容串 {1,true,yes,on}。</summary>
        private static void CaseSelectionTruthy()
        {
            string dir = NewTempDir();
            string path = Path.Combine(dir, "selection.json");
            File.WriteAllText(path,
                "{\"a\": true, \"b\": \"false\", \"c\": 0, \"d\": \"yes\", \"e\": \"1\", \"f\": \"0\", \"g\": 1}",
                Encoding.UTF8);

            IDictionary<string, bool> map = new SelectionStore(path, null).Load();
            True(map.ContainsKey("a") && map["a"], "a: true → 勾选");
            True(map.ContainsKey("b") && !map["b"], "b: \"false\"（字符串）→ 不勾选（不能误判为真）");
            True(map.ContainsKey("c") && !map["c"], "c: 0（数字）→ 不勾选");
            True(map.ContainsKey("d") && map["d"], "d: \"yes\" → 勾选");
            True(map.ContainsKey("e") && map["e"], "e: \"1\" → 勾选");
            True(map.ContainsKey("f") && !map["f"], "f: \"0\" → 不勾选");
            True(map.ContainsKey("g") && !map["g"], "g: 1（数字）→ 不勾选（严格布尔）");
        }

        /// <summary>保存后文件必须是 {"id": true} 严格布尔（qt_app.py _save_selection 等价）。</summary>
        private static void CaseSelectionSave()
        {
            string dir = NewTempDir();
            string path = Path.Combine(dir, "selection.json");
            var selection = new Dictionary<string, bool>(StringComparer.Ordinal);
            selection["A.ID"] = true;

            new SelectionStore(path, null).Save(selection);
            string text = File.ReadAllText(path);
            Equal("{\n  \"a.id\": true\n}\n", text, "保存结果为小写键 + 严格 JSON bool + 尾换行");
            True(!(Encoding.UTF8.GetBytes(text)[0] == 0xEF), "无 BOM");
            True(!text.Contains("\"A.ID\"") && !text.Contains("false"), "只写 true 项且键已小写");

            IDictionary<string, bool> reload = new SelectionStore(path, null).Load();
            True(reload.ContainsKey("a.id") && reload["a.id"], "回环读回勾选");
        }

        /// <summary>原版 metadata.py:131 RuntimeCache：严格 bool、schema 校验、损坏回退空。</summary>
        private static void CaseRuntimeCache()
        {
            string dir = NewTempDir();
            string path = Path.Combine(dir, "metadata-cache.json");

            var cache = new RuntimeCache(path, null);
            True(cache.Get("Foo.Bar") == null, "空缓存未命中");
            cache.Put("Foo.Bar", true);
            True(cache.Get("foo.bar") == true, "写入 true 读回 true（键大小写归一）");
            cache.Put("Other", false);
            True(cache.Get("Other") == false, "写入 false 读回 false");
            True(cache.Get("OTHER") == false, "键大小写不敏感");
            cache.Put("Foo.Bar", false);
            True(cache.Get("foo.bar") == false, "覆写生效");
            True(File.Exists(path), "Put 立即落盘");

            // 字符串 "true" 不算命中
            string stringFile = Path.Combine(dir, "string-dep.json");
            File.WriteAllText(stringFile, "{\"schema\":1,\"entries\":{\"dep\":{\"dep\":\"true\",\"checkedAt\":\"x\"}}}", Encoding.UTF8);
            True(new RuntimeCache(stringFile, null).Get("dep") == null, "dep 为字符串 \"true\" → 未命中");

            // schema 不符 → 整体失效
            string schemaFile = Path.Combine(dir, "schema2.json");
            File.WriteAllText(schemaFile, "{\"schema\":2,\"entries\":{\"x\":{\"dep\":true}}}", Encoding.UTF8);
            True(new RuntimeCache(schemaFile, null).Count == 0, "schema 不匹配 → 回退空缓存");

            // 损坏文件 → 回退空缓存
            string badFile = Path.Combine(dir, "bad.json");
            File.WriteAllText(badFile, "{oops", Encoding.UTF8);
            True(new RuntimeCache(badFile, null).Count == 0, "损坏文件 → 回退空缓存不抛");
        }

        /// <summary>
        /// 元数据判定缓存的 TTL（本轮改造 1）：过期只表示「本次不采信」，不删条目、不落盘。
        /// 不依赖真实等待：直接手写 metadata-cache.json 里的 checkedAt 造出「100 天前」。
        /// </summary>
        private static void CaseRuntimeCacheTtl()
        {
            string dir = NewTempDir();
            DateTimeOffset now = DateTimeOffset.Now;
            string oldStamp = FormatStamp(now.AddDays(-100));
            string path = Path.Combine(dir, "ttl.json");
            File.WriteAllText(path, BuildCacheJson("old.dep", true, oldStamp), Encoding.UTF8);

            // ① 默认 90 天：100 天前的条目视为过期（可选参数不传 = 90）
            var byDefault = new RuntimeCache(path, null);
            True(byDefault.Get("old.dep") == null, "① checkedAt=-100 天 + 默认 ttl 90 → Get == null（过期）");
            Equal(1, byDefault.Count, "① 条目仍在缓存里（Count == 1，过期不删）");
            True(byDefault.Get("OLD.DEP") == null, "① 键大小写不敏感，同样判过期");

            // ② ttl = 0 → 永不过期
            var never = new RuntimeCache(path, null, 0);
            True(never.Get("old.dep") == true, "② ttl=0 → 返回原值 true（永不过期）");

            // ③ ttl = 3650 → 100 天远未到期
            var longLived = new RuntimeCache(path, null, 3650);
            True(longLived.Get("old.dep") == true, "③ ttl=3650 → 返回原值 true");

            // ④ 时间戳坏掉（乱码 / 空串 / 缺字段）→ 一律当过期，且不抛
            string broken = Path.Combine(dir, "broken.json");
            File.WriteAllText(broken,
                "{\"schema\":1,\"entries\":{" +
                "\"bad.text\":{\"dep\":true,\"checkedAt\":\"x\"}," +
                "\"bad.empty\":{\"dep\":true,\"checkedAt\":\"\"}," +
                "\"bad.missing\":{\"dep\":true}}}", Encoding.UTF8);
            var brokenCache = new RuntimeCache(broken, null);
            True(brokenCache.Get("bad.text") == null, "④ checkedAt=\"x\" → null（解析失败当过期）");
            True(brokenCache.Get("bad.empty") == null, "④ checkedAt=\"\" → null");
            True(brokenCache.Get("bad.missing") == null, "④ 缺 checkedAt 字段 → null");
            Equal(3, brokenCache.Count, "④ 三条坏时间戳的条目都还在（只判过期，不删）");

            // ⑤ 未来时间（时钟回拨 / 文件来自未来）→ 判新鲜
            string futurePath = Path.Combine(dir, "future.json");
            File.WriteAllText(futurePath, BuildCacheJson("future.dep", true, FormatStamp(now.AddDays(5))), Encoding.UTF8);
            True(new RuntimeCache(futurePath, null).Get("future.dep") == true,
                 "⑤ checkedAt=+5 天（未来）→ 返回原值（视为新鲜，不反复重查）");

            // ⑥ 过期判定不落盘：文件内容逐字未变，原 checkedAt 仍在
            string before = File.ReadAllText(path, Encoding.UTF8);
            var reread = new RuntimeCache(path, null);
            True(reread.Get("old.dep") == null, "⑥ 重新打开仍是过期");
            string after = File.ReadAllText(path, Encoding.UTF8);
            Equal(before, after, "⑥ Get 判定过期不落盘（缓存文件内容逐字未变）");
            True(after.Contains(oldStamp), "⑥ 文件里原 checkedAt 仍在（未删条目）");

            // ⑦ Put 刷新 checkedAt → 过期立即解除
            reread.Put("old.dep", true);
            True(reread.Get("old.dep") == true, "⑦ Put 后立刻命中（刷新即解除过期）");
            Equal(1, reread.Count, "⑦ 刷新不新增条目（同键原位更新）");
            True(!File.ReadAllText(path, Encoding.UTF8).Contains(oldStamp), "⑦ 落盘后旧 checkedAt 已被替换");

            // ⑧ dep=false 的过期条目同样返回 null（不是 false）——
            //    PendingMetadataIds 用 Get().HasValue 判定，只有 null 才会重新 winget show
            string negative = Path.Combine(dir, "negative.json");
            File.WriteAllText(negative, BuildCacheJson("old.neg", false, oldStamp), Encoding.UTF8);
            True(new RuntimeCache(negative, null).Get("old.neg") == null, "⑧ 过期条目 dep=false → null（不是 false）");

            // ⑨ 同一文件里逐条独立判定过期
            string mixed = Path.Combine(dir, "mixed.json");
            File.WriteAllText(mixed,
                "{\"schema\":1,\"entries\":{" +
                "\"e.fresh\":{\"dep\":true,\"checkedAt\":\"" + FormatStamp(now.AddDays(-89)) + "\"}," +
                "\"e.stale\":{\"dep\":true,\"checkedAt\":\"" + FormatStamp(now.AddDays(-91)) + "\"}}}", Encoding.UTF8);
            var mixedCache = new RuntimeCache(mixed, null);
            True(mixedCache.Get("e.fresh") == true, "⑨ -89 天（< 90）→ 命中");
            True(mixedCache.Get("e.stale") == null, "⑨ -91 天（> 90）→ 未命中");
            Equal(2, mixedCache.Count, "⑨ 两条都还在（逐条独立判定）");
        }

        /// <summary>与原版/产品一致的 checkedAt 格式：yyyy-MM-dd'T'HH:mm:sszzz。</summary>
        private static string FormatStamp(DateTimeOffset value)
        {
            return value.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
        }

        /// <summary>手写一条 metadata-cache.json（单条目），避免自测依赖产品代码写盘。</summary>
        private static string BuildCacheJson(string packageId, bool dep, string checkedAt)
        {
            return "{\"schema\":1,\"entries\":{\"" + (packageId ?? string.Empty).ToLowerInvariant()
                   + "\":{\"dep\":" + (dep ? "true" : "false")
                   + ",\"checkedAt\":\"" + checkedAt + "\"}}}";
        }

        /// <summary>原版 metadata.py:91：命中信号词 (True,词) / 有描述无信号 (False,null) / 解析不出 (null,null)。</summary>
        private static void CaseMetadataAnalyze()
        {
            RuntimeSignal hit = MetadataProbe.Analyze("描述: This package contains the runtime components.");
            True(hit.IsDependency == true, "英文描述含 runtime → 运行库");
            Equal("runtime", hit.SignalWord, "命中信号词 runtime");

            RuntimeSignal cn = MetadataProbe.Analyze("描述: 系统运行库组件");
            True(cn.IsDependency == true, "中文描述含 运行库 → 运行库");
            Equal("运行库", cn.SignalWord, "命中信号词 运行库");

            RuntimeSignal tags = MetadataProbe.Analyze("标记:\n  vc-runtime\n");
            True(tags.IsDependency == true, "标记段命中 redist 类信号词");

            RuntimeSignal none = MetadataProbe.Analyze("描述: A fast web browser for everyone");
            True(none.IsDependency == false, "有描述无信号 → false（不是 null）");
            True(none.SignalWord == null, "无命中词");

            RuntimeSignal blank = MetadataProbe.Analyze("");
            True(blank.IsDependency == null && blank.SignalWord == null, "空输出 → (null,null)，绝不当 false");

            RuntimeSignal noLabel = MetadataProbe.Analyze("本工具需要 x64 系统支持");
            True(noLabel.IsDependency == null, "解析不出描述/标记 → (null,null)");
        }

        /// <summary>原版 qt_app.py:742/758：id:/name: 限定、多词 AND、大小写不敏感。</summary>
        private static void CaseSearchQuery()
        {
            var chrome = new Package { Name = "Google Chrome", PackageIdentifier = "Google.Chrome" };
            var chrome32 = new Package { Name = "Google Chrome 32", PackageIdentifier = "Other.Chrome32" };
            var browser = new Package { Name = "Fast Browser", PackageIdentifier = "Google.Firefox" };

            IList<SearchToken> idTokens = SearchQuery.Tokenize("id:chrome");
            Equal("id", idTokens[0].Field, "id: 前缀识别");
            Equal("chrome", idTokens[0].Value, "id: 取值已小写");
            True(SearchQuery.Matches(chrome, idTokens), "id:chrome 命中包 ID");
            True(!SearchQuery.Matches(browser, idTokens), "id:chrome 不因名称命中（browser 名称无 chrome）");
            var nameOnly = new Package { Name = "Chrome 浏览器", PackageIdentifier = "Totally.Different" };
            True(!SearchQuery.Matches(nameOnly, idTokens), "id:chrome 不匹配只有名称含 chrome 的包");

            IList<SearchToken> nameTokens = SearchQuery.Tokenize("name:google chrome");
            Equal(2, nameTokens.Count, "多词拆成 2 个条件");
            Equal("name", nameTokens[0].Field, "name: 前缀识别");
            True(SearchQuery.Matches(chrome, nameTokens), "name:google chrome 名称 AND 命中");
            True(!SearchQuery.Matches(browser, nameTokens), "名称不含 google → 不命中");
            // 原版 qt_app.py:747：name: 只作用于「紧跟它的那一个词」，后面的 chrome 是 any 词。
            // 所以 Google Chrome 32 同时含 google（名称）与 chrome（名称或 ID）→ 命中。
            True(SearchQuery.Matches(chrome32, nameTokens), "name: 前缀不向后扩散，第二词按 any 匹配");

            // 真正验证 AND：两个词都限定在名称上，缺一个就不命中
            IList<SearchToken> strictAnd = SearchQuery.Tokenize("name:google name:32");
            True(SearchQuery.Matches(chrome32, strictAnd), "name:google name:32 双词 AND 命中");
            True(!SearchQuery.Matches(chrome, strictAnd), "AND 语义：缺 name:32 则不命中");

            IList<SearchToken> anyTokens = SearchQuery.Tokenize("CHROME");
            True(SearchQuery.Matches(chrome, anyTokens), "大小写不敏感（输入大写）");
            True(SearchQuery.Matches(chrome32, anyTokens), "any 词匹配名称或 ID");

            IList<SearchToken> mixed = SearchQuery.Tokenize("google id:chrome32");
            True(SearchQuery.Matches(chrome32, mixed), "普通词 + id: 限定组合 AND");
            True(!SearchQuery.Matches(chrome, mixed), "id:chrome32 不命中 Google.Chrome");

            True(SearchQuery.Matches(chrome, SearchQuery.Tokenize("")), "空条件全命中");
            True(SearchQuery.Matches(chrome, null), "null 条件全命中");
            True(!SearchQuery.Matches(null, anyTokens), "null 包在有条件时不命中");
            // 裸 "id:"（前缀后无内容）退回普通词 → 名称+ID 都不含 "id:" → 不命中（与原版一致）
            True(!SearchQuery.Matches(chrome, SearchQuery.Tokenize("id:")), "裸 id: 前缀退回普通词且不命中");

            string[] keywords = SearchQuery.HighlightKeywords(SearchQuery.Tokenize("chrome id:google chrome"));
            Equal(2, keywords.Length, "高亮关键词去重后 2 个");
            Equal("chrome", keywords[0], "高亮词已去 id: 前缀");
            Equal("google", keywords[1], "保序");
        }

        /// <summary>原版渲染顺序（软件→运行库→winget 不支持）、空组不产出、折叠不丢行。</summary>
        private static void CaseListPresenter()
        {
            var presenter = new ListPresenter();
            var software = new Package { PackageIdentifier = "a.app", Name = "App", Reinstallable = true };
            var dependency = new Package { PackageIdentifier = "b.dep", Name = "Runtime", Reinstallable = true, IsDependency = true };
            var unsupported = new Package { PackageIdentifier = "ARP\\c", Name = "Legacy", Reinstallable = false };

            IList<GroupRender> all = presenter.Rebuild(
                new List<Package> { software, dependency, unsupported }, "", null, false, null, null);
            Equal(3, all.Count, "三个非空分组都产出");
            Equal(Groups.Software, all[0].Title, "第一组 = 软件");
            Equal(Groups.Dependency, all[1].Title, "第二组 = 运行库");
            Equal(Groups.Unsupported, all[2].Title, "第三组 = winget 不支持");
            Equal(1, all[0].Rows.Count, "软件组 1 行");
            Equal(1, all[2].Rows.Count, "不支持组 1 行");
            True(all[2].Selectable == false, "winget 不支持组不可勾选");
            True(all[0].Selectable, "软件组可勾选");

            IList<GroupRender> partial = presenter.Rebuild(
                new List<Package> { software, unsupported }, "", null, false, null, null);
            Equal(2, partial.Count, "空组（运行库）不产出分组头");

            var checkedMap = new Dictionary<string, bool>(StringComparer.Ordinal);
            checkedMap["a.app"] = true;
            IList<GroupRender> selected = presenter.Rebuild(
                new List<Package> { software, dependency, unsupported }, "", null, true, checkedMap, null);
            Equal(1, selected.Count, "仅看已选：只剩软件组");
            Equal(1, selected[0].Rows.Count, "只含已勾选的 a.app");
            Equal(1, selected[0].SelectedCount, "组头已选计数 = 1");

            var expanded = new Dictionary<string, bool>(StringComparer.Ordinal);
            expanded[Groups.Dependency] = false;
            IList<GroupRender> collapsed = presenter.Rebuild(
                new List<Package> { software, dependency, unsupported }, "", null, false, null, expanded);
            GroupRender depGroup = null;
            foreach (GroupRender section in collapsed)
            {
                if (section.Title == Groups.Dependency)
                {
                    depGroup = section;
                }
            }

            True(depGroup != null, "折叠组仍返回（分组头要显示）");
            True(depGroup != null && depGroup.Expanded == false, "Expanded=false 正确传递");
            True(depGroup != null && depGroup.Rows.Count == 1, "折叠组的行不丢（重建时用于展开恢复）");

            IList<GroupRender> byCategory = presenter.Rebuild(
                new List<Package> { software, dependency, unsupported }, Groups.Dependency, null, false, null, null);
            Equal(1, byCategory.Count, "按分组筛选只出运行库组");
        }

        /// <summary>原版 qt_app.py:1521 _scoped_packages：有筛选只动可见项，无筛选动全部可重装包。</summary>
        private static void CaseViewModelScopedKeys()
        {
            // 不启动 UI：所有依赖传 null（MainViewModel 对 null shell/store 均有保护）
            var vm = new MainViewModel(null, null, null, null, null, null, null, null);
            var packages = new List<Package>
            {
                new Package { PackageIdentifier = "A.Chrome", Name = "Google Chrome", Reinstallable = true },
                new Package { PackageIdentifier = "B.Firefox", Name = "Firefox", Reinstallable = true },
                new Package { PackageIdentifier = "Microsoft.VCRedist", Name = "VC++ Redist", Reinstallable = true, IsDependency = true },
                new Package { PackageIdentifier = "ARP\\Legacy", Name = "Legacy", Reinstallable = false }
            };
            FieldInfo field = typeof(MainViewModel).GetField("_packages", BindingFlags.NonPublic | BindingFlags.Instance);
            True(field != null, "反射取到 _packages 字段");
            if (field == null)
            {
                return;
            }

            field.SetValue(vm, packages);

            // ① 无筛选全选：只作用于可重装包（含运行库组），不可重装的 ARP 项不动
            vm.SetAll(true);
            True(vm.IsChecked("a.chrome"), "全选勾上 A");
            True(vm.IsChecked("b.firefox"), "全选勾上 B");
            True(vm.IsChecked("microsoft.vcredist"), "全选勾上运行库组");
            True(!vm.IsChecked("arp\\legacy"), "不可重装项不受全选影响");

            // ② 有筛选（搜索 chrome）→ 全不选只作用于可见项
            vm.SearchText = "chrome";
            vm.SetAll(false);
            True(!vm.IsChecked("a.chrome"), "可见项 A 被取消勾选");
            True(vm.IsChecked("b.firefox"), "屏幕外的 B 保持勾选（当前视图语义，qt_app.py:1542）");
            True(vm.IsChecked("microsoft.vcredist"), "屏幕外的运行库组保持勾选");

            // ③ 分组筛选同样限定作用域
            vm.ClearFilters();
            vm.SetAll(true);           // 重新全勾，才能验证「分组全不选不动别的组」
            vm.SelectCategory(Groups.Dependency);
            vm.SetAll(false);
            True(vm.IsChecked("a.chrome"), "运行库分组下全不选不动软件组");
            True(!vm.IsChecked("microsoft.vcredist"), "运行库分组下全不选只清本组");
            vm.SelectCategory(string.Empty);

            // ④ 反选（无筛选 → 作用于全部可重装包）
            // 先显式清空，作为反选的确定起点；否则结果依赖 ③ 结束时的残留状态
            vm.ClearFilters();
            vm.SetAll(false);
            vm.Invert();
            True(vm.IsChecked("a.chrome"), "反选后 A 被勾上");
            True(vm.IsChecked("b.firefox"), "反选后 B 被勾上");
            True(vm.IsChecked("microsoft.vcredist"), "反选后运行库被勾上");
            True(!vm.IsChecked("arp\\legacy"), "反选不影响不可重装项");

            // ⑤ 导出范围 = 已勾选的可重装包
            IList<Package> selected = vm.SelectedPackages();
            Equal(3, selected.Count, "已勾选 3 项（A + B + VCRedist）");
            True(vm.AllPackages().Count == 4, "AllPackages 返回全部 4 项（导出清单用）");
            True(vm.HasActiveFilters() == false, "无筛选状态");
        }

        /// <summary>fsio.py:17 newline="" 保 CRLF；JsonWriter 控制字符转义（json.dumps 等价）。</summary>
        private static void CaseMiscUtils()
        {
            Equal("a\nb\nc", EncodedText.NormalizeNewlines("a\r\nb\rc"), "NormalizeNewlines 统一为 \\n");
            Equal(string.Empty, EncodedText.NormalizeNewlines(null), "null → 空串");

            var value = JsonValue.NewObject();
            value.Set("s", JsonValue.From("a\u0001b\u001Fc\u2028d/e"));
            string text = JsonWriter.Serialize(value);
            True(text.Contains("\\u0001"), "控制字符转义为 \\u00XX");
            True(text.Contains("\\u001f"), "0x1F 转义");
            True(text.Contains("\\u2028"), "行分隔符转义");
            True(text.Contains("/"), "斜杠不转义（与 Python json.dumps 一致）");
            JsonValue parsed = JsonReader.Parse(text);
            Equal("a\u0001b\u001Fc\u2028d/e", parsed.Get("s").AsString(), "控制字符回环");

            Equal(3, JsonReader.Parse("3").AsLong(), "顶层整数");
            True(JsonReader.Parse("null").IsNull, "顶层 null");
            bool topBool;
            True(JsonReader.Parse("true").TryGetBool(out topBool) && topBool, "顶层 true");
        }

        // ══════════════ 运行库判定三项改造（T33~T37） ══════════════

        /// <summary>
        /// 计数口径（本轮改造 2）：<see cref="CatalogCounts"/> 新增 <c>DependenciesAll</c>，
        /// <c>Dependencies</c> 语义改为「可重装 ∧ IsDependency」，JSON 输出两个键（键名与
        /// docs/ARCHITECTURE.md 一致：<c>counts.dependencies</c> / <c>counts.dependencies_all</c>）。
        /// </summary>
        private static void CaseCatalogCountsJson()
        {
            var counts = new CatalogCounts
            {
                Total = 3,
                Reinstallable = 2,
                Unsupported = 1,
                Dependencies = 1,
                DependenciesAll = 2
            };

            JsonValue node = new CatalogSnapshot { Counts = counts }.ToJson().Get("counts");
            True(node != null, "① counts 节点存在");
            True(node != null && node.Get("dependencies") != null, "① counts.dependencies 键存在（未改名）");
            True(node != null && node.Get("dependencies_all") != null, "① counts.dependencies_all 键存在（新增）");
            Equal(1, node.Get("dependencies").AsLong(), "① counts.dependencies = 1");
            Equal(2, node.Get("dependencies_all").AsLong(), "① counts.dependencies_all = 2");
            True(node.Get("dependencies_all").AsLong() >= node.Get("dependencies").AsLong(),
                 "① dependencies_all >= dependencies");
            Equal(3, node.Get("total").AsLong(), "① counts.total 不变");
            Equal(2, node.Get("reinstallable").AsLong(), "① counts.reinstallable 不变");
            Equal(1, node.Get("unsupported").AsLong(), "① counts.unsupported 不变");

            // 序列化后的 JSON 文本里键名必须是下划线形式（导出/诊断的消费方按此取值）
            string text = JsonWriter.Serialize(new CatalogSnapshot { Counts = counts }.ToJson());
            True(text.Contains("\"dependencies_all\""), "② JSON 文本含 \"dependencies_all\" 键名");
            True(text.Contains("\"dependencies\""), "② JSON 文本含 \"dependencies\" 键名");
            JsonValue round = JsonReader.Parse(text);
            Equal(2, round.Get("counts").Get("dependencies_all").AsLong(), "② 回环读回 dependencies_all = 2");

            // Counts 为 null 时 ToJson 仍要输出这两个键（防御分支，不能让消费方读到缺键）
            JsonValue nullNode = new CatalogSnapshot { Counts = null }.ToJson().Get("counts");
            True(nullNode.Get("dependencies") != null, "③ Counts=null → dependencies 键仍存在");
            True(nullNode.Get("dependencies_all") != null, "③ Counts=null → dependencies_all 键仍存在");
            Equal(0, nullNode.Get("dependencies_all").AsLong(), "③ Counts=null → dependencies_all = 0");
        }

        /// <summary>
        /// 计数口径端到端（本轮改造 2）：跑真实的 <c>PackageCatalog.BuildSnapshotAsync</c>
        /// （仓储层用假实现回放固定 winget list 输出，不启动任何子进程）。
        /// 场景：1 可重装运行库 + 1 不可重装运行库 + 1 普通软件。
        /// </summary>
        private static void CaseCatalogCountsScope()
        {
            var emptyCache = new RuntimeCache(Path.Combine(NewTempDir(), "empty.json"), null);
            PackageCatalog catalog = NewCatalog(WingetListCounts, emptyCache, null);
            CatalogSnapshot snapshot = Scan(catalog);

            Equal(3, snapshot.Packages.Count, "① 三个包都被解析出来");
            Equal(3, snapshot.Counts.Total, "① Counts.Total = 3");
            Equal(2, snapshot.Counts.Reinstallable, "① Counts.Reinstallable = 2");
            Equal(1, snapshot.Counts.Unsupported, "① Counts.Unsupported = 1");
            Equal(1, snapshot.Counts.Dependencies, "① Counts.Dependencies = 1（可重装 ∧ IsDependency）");
            Equal(2, snapshot.Counts.DependenciesAll, "① Counts.DependenciesAll = 2（含不可重装的运行库）");
            True(snapshot.Counts.DependenciesAll >= snapshot.Counts.Dependencies, "① DependenciesAll >= Dependencies");

            // 逐条核对判定（铁律：关键词命中即运行库，与能否重装无关）
            Package vcredist = FindPackage(snapshot, "Microsoft.VCRedist.2015+.x64");
            True(vcredist != null && vcredist.Reinstallable && vcredist.IsDependency,
                 "② VCRedist：可重装 ∧ 运行库");
            Package legacy = FindPackage(snapshot, "Some.VC_redist.9");
            True(legacy != null && !legacy.Reinstallable && legacy.IsDependency,
                 "② Some.VC_redist.9：不可重装，但关键词命中 → IsDependency 仍为 true");
            Package chrome = FindPackage(snapshot, "Google.Chrome");
            True(chrome != null && chrome.Reinstallable && !chrome.IsDependency, "② Chrome：可重装 ∧ 非运行库");

            // 界面口径 = 「运行库」分组行数 = Counts.Dependencies（三者必须相等）
            int groupRows = 0;
            int dependencyPackages = 0;
            for (int i = 0; i < snapshot.Packages.Count; i++)
            {
                Package package = snapshot.Packages[i];
                if (package != null && package.IsDependency)
                {
                    dependencyPackages++;
                }

                if (package != null && string.Equals(Groups.GroupOf(package), Groups.Dependency, StringComparison.Ordinal))
                {
                    groupRows++;
                }
            }

            Equal(1, groupRows, "③ 「运行库」分组行数 = 1（与界面「运行库 N」同口径）");
            Equal(2, dependencyPackages, "③ IsDependency 的包共 2 个");
            Equal(snapshot.Counts.Dependencies, groupRows, "③ Counts.Dependencies == 分组行数（口径统一）");
            Equal(snapshot.Counts.DependenciesAll, dependencyPackages, "③ Counts.DependenciesAll == IsDependency 总数");

            // 关键词命中的运行库不得进入待核查列表（铁律：不进 PendingMetadataIds）
            IList<string> pending = catalog.PendingMetadataIds(snapshot);
            Equal(1, pending.Count, "④ 待核查只剩 1 个（运行库不进 PendingMetadataIds）");
            Equal("Google.Chrome", pending[0], "④ 待核查列表 = [Google.Chrome]");

            // 快照 JSON 的两个计数与内存计数一致
            JsonValue counts = snapshot.ToJson().Get("counts");
            Equal(1, counts.Get("dependencies").AsLong(), "⑤ 快照 JSON counts.dependencies = 1");
            Equal(2, counts.Get("dependencies_all").AsLong(), "⑤ 快照 JSON counts.dependencies_all = 2");
        }

        /// <summary>
        /// 关键词命中诊断日志（本轮改造 3）：<c>FormatTopKeywordHits</c> 的排序（次数降序、
        /// 同次数按词名字母序）与文案；无命中词时文案保持改前原样。
        /// 顺带锁定「命中行数按 raw 行累加、去重前」这一口径差异（同 ID 的 x86/x64 两行各计一次）。
        /// </summary>
        private static void CaseKeywordHitLog()
        {
            // ① 两个命中词各 1 次 → 同次数按词名字母序（ordinal：'_' < 'r'）
            AppLogger bothLog = AppLogger.CreateInMemory();
            var bothLines = new List<string>();
            bothLog.LogEmitted += delegate(DateTime at, string tag, string text) { bothLines.Add(text); };
            Scan(NewCatalog(WingetListCounts, null, bothLog));
            string both = FindLogLine(bothLines, "目录刷新完成");
            True(both != null, "① 刷新结束日志存在");
            True(both != null && both.Contains("3 项（可重装 2 项，关键词命中 2 行：vc_redist×1, vcredist×1）"),
                 "① 日志 = 计数 + 命中词明细（同次数按词名字母序）");

            // ② 无命中词 → 文案与改前逐字一致（不追加「：」明细）
            AppLogger plainLog = AppLogger.CreateInMemory();
            var plainLines = new List<string>();
            plainLog.LogEmitted += delegate(DateTime at, string tag, string text) { plainLines.Add(text); };
            Scan(NewCatalog(WingetListPlain, null, plainLog));
            string plain = FindLogLine(plainLines, "目录刷新完成");
            True(plain != null && plain.Contains("2 项（可重装 2 项，关键词命中 0 行）"),
                 "② 无命中词 → 「关键词命中 0 行）」文案不变");
            True(plain != null && !plain.Contains("×"), "② 无命中词 → 日志里没有 × 明细");

            // ③ 去重前口径差异：同一 ID 的 x86/x64 两行各计一次
            AppLogger dupLog = AppLogger.CreateInMemory();
            var dupLines = new List<string>();
            dupLog.LogEmitted += delegate(DateTime at, string tag, string text) { dupLines.Add(text); };
            CatalogSnapshot dupSnapshot = Scan(NewCatalog(WingetListDuplicate, null, dupLog));
            string dup = FindLogLine(dupLines, "目录刷新完成");
            Equal(2, dupSnapshot.Counts.Total, "③ 同 ID 两行去重后 Total = 2");
            Equal(1, dupSnapshot.Counts.Dependencies, "③ 「运行库」只有 1 项（去重后）");
            True(dup != null && dup.Contains("关键词命中 2 行：vcredist×2"),
                 "③ 日志命中行数 = 2（按 raw 行累加，与去重后的 1 项不同——已知口径差异）");
        }

        /// <summary>
        /// TTL 与 <see cref="PackageCatalog.PendingMetadataIds"/> 的联动（本轮改造 1 的实际收益）：
        /// 条目过期后不再让该包被跳过，下一轮会重新 <c>winget show</c> 纠正旧结论；
        /// <c>ttl=0</c>（永不过期）时老结论仍被采信。
        /// </summary>
        private static void CasePendingMetadataWithTtl()
        {
            string dir = NewTempDir();
            string stalePath = Path.Combine(dir, "stale.json");
            // dep=false + 100 天前：旧结论「不是运行库」，但对 Google.Chrome 这种普通软件没影响，
            // 这里只关心「是否还会再去核查」
            File.WriteAllText(stalePath, BuildCacheJson("Google.Chrome", false, FormatStamp(DateTimeOffset.Now.AddDays(-100))),
                Encoding.UTF8);

            var staleCache = new RuntimeCache(stalePath, null);
            PackageCatalog staleCatalog = NewCatalog(WingetListPlain, staleCache, null);
            IList<string> stalePending = staleCatalog.PendingMetadataIds(Scan(staleCatalog));
            Equal(2, stalePending.Count, "① 过期 → 两个包都待核查");
            True(ContainsId(stalePending, "Google.Chrome"), "① 过期条目不生效 → Chrome 重新进入待核查列表");
            Equal(1, staleCache.Count, "① 过期条目没有被删除（Count 仍 1）");

            var neverCache = new RuntimeCache(stalePath, null, 0);
            PackageCatalog neverCatalog = NewCatalog(WingetListPlain, neverCache, null);
            IList<string> neverPending = neverCatalog.PendingMetadataIds(Scan(neverCatalog));
            Equal(1, neverPending.Count, "② ttl=0 → 只剩没有缓存记录的包待核查");
            True(!ContainsId(neverPending, "Google.Chrome"), "② ttl=0 → 老结论仍被采信 → Chrome 不再核查");
            True(ContainsId(neverPending, "Microsoft.WindowsNotepad"), "② 无缓存记录的包照旧待核查");
        }

        /// <summary>
        /// 配置项（本轮改造 1）：<c>metadataTtlDays</c> 是可选参数（既有四参调用点无需改动），
        /// 环境变量 <c>WPM_META_TTL_DAYS</c> 取值范围 0~3650，非法值抛 <see cref="ConfigInvalidException"/>。
        /// </summary>
        private static void CaseAppConfigMetadataTtl()
        {
            Equal(90, AppConfig.DefaultMetadataTtlDays, "① DefaultMetadataTtlDays = 90");
            Equal(90, new AppConfig("", "", 180, 60).MetadataTtlDays, "① 四参构造（既有调用点）→ 默认 90");
            Equal(30, new AppConfig("", "", 180, 60, 30).MetadataTtlDays, "① 五参构造 → 30");
            Equal(90, AppConfig.CreateDefault().MetadataTtlDays, "① CreateDefault → 90");

            string original = Environment.GetEnvironmentVariable("WPM_META_TTL_DAYS");
            try
            {
                Environment.SetEnvironmentVariable("WPM_META_TTL_DAYS", "7");
                Equal(7, AppConfig.Load().MetadataTtlDays, "② WPM_META_TTL_DAYS=7 → 7");

                Environment.SetEnvironmentVariable("WPM_META_TTL_DAYS", " 30 ");
                Equal(30, AppConfig.Load().MetadataTtlDays, "② 两端空白被 Trim → 30");

                Environment.SetEnvironmentVariable("WPM_META_TTL_DAYS", "0");
                Equal(0, AppConfig.Load().MetadataTtlDays, "② 0（永不过期）合法");

                Environment.SetEnvironmentVariable("WPM_META_TTL_DAYS", "3650");
                Equal(3650, AppConfig.Load().MetadataTtlDays, "② 3650（上界）合法");

                Environment.SetEnvironmentVariable("WPM_META_TTL_DAYS", "3651");
                Throws<ConfigInvalidException>(delegate { AppConfig.Load(); }, "② 3651 超上界 → ConfigInvalidException");

                Environment.SetEnvironmentVariable("WPM_META_TTL_DAYS", "-1");
                Throws<ConfigInvalidException>(delegate { AppConfig.Load(); }, "② -1 低于下界 → ConfigInvalidException");

                Environment.SetEnvironmentVariable("WPM_META_TTL_DAYS", "abc");
                Throws<ConfigInvalidException>(delegate { AppConfig.Load(); }, "② 非整数 → ConfigInvalidException");

                Environment.SetEnvironmentVariable("WPM_META_TTL_DAYS", "");
                Equal(90, AppConfig.Load().MetadataTtlDays, "② 空串 → 回落默认 90");
            }
            finally
            {
                Environment.SetEnvironmentVariable("WPM_META_TTL_DAYS", original);
            }
        }

        // ══════════════ 本轮审计修复（T46~T53） ══════════════

        /// <summary>
        /// T46（P0-1a 的前置条件）：清单文件名含 emoji 时，GBK 编不进去，必须抛
        /// <see cref="BadRequestException"/> 而不是生成一个「看着正常、双击跑不了」的 bat。
        /// <para>
        /// 用 ExceptionFallback 而不是替换回退是这个用例存在的前提：默认的 936 编码器
        /// 会把 emoji 静默换成 '?'，那才是原版最容易踩的坑。
        /// </para>
        /// </summary>
        private static void CaseRestoreBatGbkFailure()
        {
            Throws<BadRequestException>(
                delegate { ExportProfiles.BuildRestoreBat("apps\U0001F98A.json", 3, 0); },
                "emoji 文件名 → BadRequestException");

            // 正常文件名不受影响（防止「一改就全挂」）
            byte[] ok = ExportProfiles.BuildRestoreBat("apps.json", 3, 1);
            True(ok != null && ok.Length > 0, "中文/ASCII 文件名仍能生成 GBK 字节");
        }

        /// <summary>
        /// T47（P0-2）：模板占位符缺键时必须抛错。
        /// 老实现把未命中的 <c>{{KEY}}</c> 原样回写，产物里就留着 <c>{{JSON_NAME}}</c> ——
        /// 对 bat 来说那是一行语法错误，用户双击后只看到一闪而过的黑框。
        /// </summary>
        private static void CaseTemplateMissingKey()
        {
            const string Template = "你好 {{A}} 世界";

            Throws<BadRequestException>(
                delegate { Templates.Fill(Template, new Dictionary<string, string>()); },
                "缺 {{A}} → BadRequestException（旧签名）");

            Throws<BadRequestException>(
                delegate { Templates.Fill(Template, "demo.tmpl", new Dictionary<string, string>()); },
                "缺 {{A}} → BadRequestException（带模板名）");

            // 错误消息要能一眼定位：模板名 + 缺的键名
            try
            {
                Templates.Fill(Template, "demo.tmpl", new Dictionary<string, string>());
                Fail("缺键时没有抛异常（期望 BadRequestException）");
            }
            catch (BadRequestException ex)
            {
                True(ex.Message.IndexOf("demo.tmpl", StringComparison.Ordinal) >= 0, "消息里带模板名");
                True(ex.Message.IndexOf("A", StringComparison.Ordinal) >= 0, "消息里带缺的键名 A");
                True(ex.UserMessage.IndexOf("demo.tmpl", StringComparison.Ordinal) >= 0, "给用户看的那句也带模板名");
            }

            Equal("你好 值 世界",
                  Templates.Fill(Template, new Dictionary<string, string> { { "A", "值" } }),
                  "键齐时正常替换");

            // 单遍语义必须保住：值里的 {{...}} 不能被二次扫描
            Equal("{{A}}",
                  Templates.Fill("{{A}}", new Dictionary<string, string> { { "A", "{{A}}" } }),
                  "单遍替换：值里的占位符不被二次替换");

            // 键存在但值为 null 同样算未命中（Append(null) 会静默产出空串）
            Throws<BadRequestException>(
                delegate { Templates.Fill("{{A}}", new Dictionary<string, string> { { "A", null } }); },
                "值为 null → 同样按缺键处理");
        }

        /// <summary>
        /// T48（P0-1a）：bat 生成失败时 <see cref="ExportResult"/> 必须如实报告，
        /// 而不是只在日志里留一行（用户根本不看日志，他会直接去目录里找 bat）。
        /// </summary>
        private static void CaseExportRestoreScriptMissing()
        {
            string dir = NewTempDir();
            var logs = new List<string>();
            Action<string, string> sink = delegate(string level, string text) { logs.Add(level + ":" + text); };

            // 含 emoji 的导出文件名 → 恢复脚本编不了 GBK；apps.json 是 UTF-8，照常写得出来
            string dest = Path.Combine(dir, "apps\U0001F98A.json");
            ExportResult broken = ExportProfiles.WriteAll(dest, new List<Package>(), new List<Package>(),
                                                          "1.0.0", sink);

            True(broken.RestoreScriptMissing, "① RestoreScriptMissing = true");
            True(broken.Warnings != null && broken.Warnings.Count == 1, "① Warnings 里恰好 1 条");
            True(broken.Warnings.Count > 0
                 && broken.Warnings[0].IndexOf("恢复脚本", StringComparison.Ordinal) >= 0,
                 "① warning 明确说了「恢复脚本」");
            Equal(1, broken.Files.Count, "① Files 只有 apps.json（没有 .bat）");
            True(File.Exists(dest), "① 主产物 apps.json 仍然写出来了（不能因为 bat 失败就白做一次导出）");
            True(!File.Exists(Path.Combine(dir, "恢复-apps\U0001F98A.bat")), "① bat 文件确实不存在");
            // 用「存在一条 fail」而不是 logs[0]：WriteAll 现在会顺手清理导出目录里过期的
            // *.tmp（正常情况返回 0 不记日志，但把断言写成「按内容找」才不会被这条 info 干扰）
            True(ContainsLogLevel(logs, ExportProfiles.LogFail), "① 日志照旧记了一条 fail");

            // 正常文件名：不报 missing、无 warning、两个文件都在
            string dir2 = NewTempDir();
            string dest2 = Path.Combine(dir2, "apps.json");
            ExportResult good = ExportProfiles.WriteAll(dest2, new List<Package>(), new List<Package>(),
                                                        "1.0.0", sink);
            True(!good.RestoreScriptMissing, "② 正常文件名 → RestoreScriptMissing = false");
            Equal(0, good.Warnings.Count, "② 正常文件名 → 无 warning");
            Equal(2, good.Files.Count, "② Files = apps.json + 恢复-apps.bat");
            True(File.Exists(Path.Combine(dir2, "恢复-apps.bat")), "② bat 确实生成了");
        }

        /// <summary>
        /// T49（P1-7）：每轮核查上限必须**按实际发起的 show 次数**截断，
        /// 而不是按循环到第几个包 —— 否则命中缓存的包会把名额白白吃掉。
        /// </summary>
        private static void CaseMetadataMaxPerRun()
        {
            string dir = NewTempDir();
            var cache = new RuntimeCache(Path.Combine(dir, "meta.json"), null);
            var repo = new FakeWingetRepository(string.Empty);

            var pending = new List<string>();
            for (int i = 0; i < 10; i++)
            {
                pending.Add("Test.Package" + i.ToString(CultureInfo.InvariantCulture));
            }

            var sink = new SyncProgress();
            MetadataProbe.EnrichAsync(repo, cache, pending, new Dictionary<string, bool>(), sink,
                                      null, CancellationToken.None, 3).GetAwaiter().GetResult();

            Equal(3, repo.ShowCalls, "① pending=10、上限=3 → 只发起 3 次 show");
            Equal(1, sink.Batches.Count, "② 收尾只报一批（本批没有改判，中间不报）");

            MetadataBatch final = sink.Batches[0];
            True(final.IsFinal, "② 收尾批次 IsFinal = true");
            True(final.Capped, "② Capped = true（被上限截断）");
            Equal(3, final.Checked, "② Checked = 3");
            Equal(7, final.Deferred, "② Deferred = 7（剩下 7 个留到下次）");

            // 上限 = 0 表示不限制：10 个包全部发起
            string dir2 = NewTempDir();
            var cache2 = new RuntimeCache(Path.Combine(dir2, "meta.json"), null);
            var repo2 = new FakeWingetRepository(string.Empty);
            var sink2 = new SyncProgress();
            MetadataProbe.EnrichAsync(repo2, cache2, pending, new Dictionary<string, bool>(), sink2,
                                      null, CancellationToken.None, 0).GetAwaiter().GetResult();
            Equal(10, repo2.ShowCalls, "③ 上限=0 → 不限制，10 个包全查");
            True(!sink2.Batches[0].Capped, "③ 上限=0 → Capped = false");
        }

        /// <summary>
        /// T50（P2-22）：JSON 数字文法严格化。老实现「一直往后吃 +-./eE\d」，
        /// 于是 <c>1-2</c> 会把后面那个 <c>-2</c> 也吃进同一个数字，<c>+1</c> 会被
        /// <c>long.TryParse(AllowLeadingSign)</c> 放行。对外语义仍是「不抛，返回 false」。
        /// </summary>
        private static void CaseJsonStrictNumber()
        {
            JsonValue value;

            True(!JsonReader.TryParse("1-2", out value), "① 1-2 → false（不再把 -2 吃进同一个数字）");
            True(!JsonReader.TryParse("+1", out value), "① +1 → false（JSON 不认正号）");
            True(!JsonReader.TryParse("1.", out value), "① 1. → false（小数点后必须有数字）");
            True(!JsonReader.TryParse("01", out value), "① 01 → false（前导零非法）");
            True(!JsonReader.TryParse("1e", out value), "① 1e → false（指数后必须有数字）");
            True(!JsonReader.TryParse("-", out value), "① - → false（缺整数部分）");

            True(JsonReader.TryParse("-1.5e3", out value), "② -1.5e3 → true");
            True(value != null && value.IsNumber, "② -1.5e3 解析成数字");
            True(JsonReader.TryParse("0", out value), "② 0 → true（单个 0 合法）");
            True(JsonReader.TryParse("-0.5", out value), "② -0.5 → true");
            Equal(42L, JsonReader.Parse("42").AsLong(), "② 整数仍按 long 解析");
            Equal(-42L, JsonReader.Parse("-42").AsLong(), "② 负整数仍按 long 解析");

            // 数组/对象里的数字同样严格（不能让 1-2 在容器里变成两个值）
            True(!JsonReader.TryParse("[1-2]", out value), "③ [1-2] → false");
            True(JsonReader.TryParse("{\"a\":-1.5e3}", out value), "③ 容器里的 -1.5e3 → true");
        }

        /// <summary>
        /// T51（P2-23）：兜底切列按「2+ 空格」切，名称里的双空格会把名称切碎。
        /// 从右往左认领完源/版本/可用之后，剩下的**最右一段是 ID**，左边的全拼回名称。
        /// </summary>
        private static void CaseGapParseKeepsDoubleSpaceName()
        {
            const string ListOutput =
                "名称  ID  版本  源" + "\r\n" +
                "Adobe  Acrobat  Adobe.AcrobatReader  24.001.20693  winget" + "\r\n" +
                "谷歌浏览器  Google.Chrome  126.0.6  winget" + "\r\n" +
                "" + "\r\n";

            IList<RawPackage> result = WingetTableParser.Parse(ListOutput);

            Equal(2, result.Count, "① 两行都解析出来");
            Equal("Adobe Acrobat", result[0].Name, "① 双空格名称被拼回完整名称（不再只剩 Adobe）");
            Equal("Adobe.AcrobatReader", result[0].PackageId, "① ID 认在最后一列（不再是 Acrobat）");
            Equal("24.001.20693", result[0].Version, "① 版本正确");
            Equal("winget", result[0].Source, "① 源正确");

            // 单空格名称的老行为不能变
            Equal("谷歌浏览器", result[1].Name, "② 单空格名称不受影响");
            Equal("Google.Chrome", result[1].PackageId, "② 单空格名称的 ID 不受影响");
        }

        /// <summary>
        /// T52（P0-3a）：taskkill / explorer 必须给出存在且绝对的路径。
        /// 裸文件名会按「exe 目录 → 当前目录 → 系统目录 → PATH」搜索，便携模式下
        /// exe 旁边就是可写目录，等于把「超时兜底」变成一条可劫持的执行路径。
        /// </summary>
        private static void CaseSystemToolsPaths()
        {
            string taskKill = SystemTools.TaskKill;
            True(Path.IsPathRooted(taskKill), "① taskkill 路径是绝对的");
            True(taskKill.EndsWith("taskkill.exe", StringComparison.OrdinalIgnoreCase), "① 文件名是 taskkill.exe");
            True(File.Exists(taskKill), "① taskkill.exe 真的存在");

            string explorer = SystemTools.Explorer;
            True(Path.IsPathRooted(explorer), "② explorer 路径是绝对的");
            True(explorer.EndsWith("explorer.exe", StringComparison.OrdinalIgnoreCase), "② 文件名是 explorer.exe");
            True(File.Exists(explorer), "② explorer.exe 真的存在");

            // 两次取值必须稳定（Lazy 缓存，不能每次返回不同字符串）
            True(string.Equals(taskKill, SystemTools.TaskKill, StringComparison.Ordinal), "③ 取值稳定");
        }

        /// <summary>
        /// T53（P1-11）：目标被 <c>FileShare.None</c> 独占时，原子写的**受控**结论是
        /// 「抛 IOException」——<c>File.Replace</c> 与降级的 <c>File.Copy</c> 都过不去，
        /// 异常由 <c>WriteAllBytesAtomic</c> 删掉临时文件后原样上抛，调用方按「导出失败」处理。
        /// 这里把那条路钉死：既不吞掉（否则用户以为导出成功），也不留 .tmp 垃圾。
        /// </summary>
        private static void CaseAtomicFileLockedTarget()
        {
            string dir = NewTempDir();
            string path = Path.Combine(dir, "apps.json");
            File.WriteAllBytes(path, Encoding.UTF8.GetBytes("old"));

            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Throws<IOException>(
                    delegate { AtomicFile.WriteAllBytesAtomic(path, Encoding.UTF8.GetBytes("new")); },
                    "① 目标被 FileShare.None 打开 → 抛受控 IOException");
            }

            Equal(0, Directory.GetFiles(dir, "*.tmp").Length, "② 失败路径不留 .tmp 残留");

            // 独占解除后必须能正常写，且内容是新的
            AtomicFile.WriteAllBytesAtomic(path, Encoding.UTF8.GetBytes("new"));
            Equal("new", File.ReadAllText(path, Encoding.UTF8), "③ 解锁后可正常原子写");
            Equal(0, Directory.GetFiles(dir, "*.tmp").Length, "③ 成功路径也不留 .tmp");
        }

        // ══════════════ 目录扫描替身（不启动任何子进程） ══════════════

        private static PackageCatalog NewCatalog(string listOutput, RuntimeCache cache, AppLogger log)
        {
            // 四参 AppConfig：顺带验证 TTL 可选参数没有破坏既有调用点
            var config = new AppConfig(string.Empty, string.Empty, 180, 60);
            return new PackageCatalog(config, new FakeWingetRepository(listOutput), cache, log);
        }

        private static CatalogSnapshot Scan(PackageCatalog catalog)
        {
            return catalog.GetCatalogAsync(true, CancellationToken.None, "1.0.0").GetAwaiter().GetResult();
        }

        /// <summary>假仓储层：只回放固定的 <c>winget list</c> 输出，绝不启动子进程。</summary>
        private sealed class FakeWingetRepository : IWingetRepository
        {
            private readonly string _listOutput;

            public FakeWingetRepository(string listOutput)
            {
                _listOutput = listOutput ?? string.Empty;
            }

            /// <summary>实际发起过多少次 <c>show</c>（P1-7 的「每轮上限」按这个计数）。</summary>
            public int ShowCalls;

            public string WingetExe
            {
                get { return string.Empty; }
            }

            public Task<CommandResult> RunAsync(string[] args, int? timeoutSeconds, CancellationToken cancellationToken)
            {
                return Task.FromResult(new CommandResult(args, 0, string.Empty, string.Empty, 0));
            }

            public Task<string> VersionAsync(CancellationToken cancellationToken)
            {
                return Task.FromResult("1.0.0");
            }

            public Task<CommandResult> ListInstalledAsync(CancellationToken cancellationToken)
            {
                return Task.FromResult(new CommandResult(new[] { "list" }, 0, _listOutput, string.Empty, 0));
            }

            public Task<CommandResult> ShowMetadataAsync(string packageId, CancellationToken cancellationToken)
            {
                ShowCalls++;
                return Task.FromResult(new CommandResult(new[] { "show" }, 0, string.Empty, string.Empty, 0));
            }
        }

        /// <summary>
        /// 同步版本的 <see cref="IProgress{T}"/>：控制台自测里没有 SynchronizationContext，
        /// 直接用 <see cref="Progress{T}"/> 会把回调投到线程池，断言跑到回调前面就成了随机失败。
        /// </summary>
        private sealed class SyncProgress : IProgress<MetadataBatch>
        {
            private readonly List<MetadataBatch> _batches = new List<MetadataBatch>();

            public IList<MetadataBatch> Batches
            {
                get { return _batches; }
            }

            public void Report(MetadataBatch value)
            {
                if (value != null)
                {
                    _batches.Add(value);
                }
            }
        }

        private static Package FindPackage(CatalogSnapshot snapshot, string packageId)
        {
            if (snapshot == null || snapshot.Packages == null)
            {
                return null;
            }

            for (int i = 0; i < snapshot.Packages.Count; i++)
            {
                Package package = snapshot.Packages[i];
                if (package != null && string.Equals(package.PackageIdentifier, packageId, StringComparison.OrdinalIgnoreCase))
                {
                    return package;
                }
            }

            return null;
        }

        private static bool ContainsId(IList<string> ids, string packageId)
        {
            if (ids == null)
            {
                return false;
            }

            for (int i = 0; i < ids.Count; i++)
            {
                if (string.Equals(ids[i], packageId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string FindLogLine(IList<string> lines, string marker)
        {
            if (lines == null)
            {
                return null;
            }

            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i];
                if (line != null && line.IndexOf(marker, StringComparison.Ordinal) >= 0)
                {
                    return line;
                }
            }

            return null;
        }

        // ══════════════ 公共小工具 ══════════════

        /// <summary>
        /// 本轮审计修复的回归锁：JSON 解析器必须有嵌套上限。
        /// <para>
        /// 递归下降解析器遇到「几万层 <c>[</c>」的损坏文件会打爆线程栈，而
        /// <c>StackOverflowException</c> 在 .NET 里**不可捕获**——进程直接消失，
        /// 连 <c>AppDomain.UnhandledException</c> 都收不到，用户看到的是「双击没反应」。
        /// 加了上限之后，这类文件走正常的 BadRequestException 分支（上层回退空数据 + 记 Warn）。
        /// </para>
        /// </summary>
        private static void CaseJsonDepthLimit()
        {
            string atLimit = new string('[', JsonReader.MaxDepth) + new string(']', JsonReader.MaxDepth);
            True(JsonReader.Parse(atLimit) != null, "嵌套 " + JsonReader.MaxDepth + " 层（上限）正常解析");

            string overLimit = new string('[', JsonReader.MaxDepth + 1) + new string(']', JsonReader.MaxDepth + 1);
            Throws<BadRequestException>(delegate { JsonReader.Parse(overLimit); }, "嵌套 " + (JsonReader.MaxDepth + 1) + " 层 → BadRequestException");

            // 真正的威胁输入：未闭合的 10 万层。旧实现会在这里栈溢出直接杀进程
            string huge = new string('[', 100000);
            Throws<BadRequestException>(delegate { JsonReader.Parse(huge); }, "10 万层未闭合 → 抛异常而不是栈溢出");

            JsonValue ignored;
            True(!JsonReader.TryParse(overLimit, out ignored), "TryParse 对超深文件返回 false（调用方回退空数据）");

            // 对象与数组共用同一个深度计数
            var sb = new StringBuilder();
            for (int i = 0; i <= JsonReader.MaxDepth; i++)
            {
                sb.Append("{\"a\":");
            }

            sb.Append('1');
            for (int i = 0; i <= JsonReader.MaxDepth; i++)
            {
                sb.Append('}');
            }

            Throws<BadRequestException>(delegate { JsonReader.Parse(sb.ToString()); }, "对象嵌套超限同样被拒");

            // 深度计数必须还原：同一个文本连续解析两次都要给出同样的结论
            True(!JsonReader.TryParse(overLimit, out ignored), "第二次解析超深文本仍返回 false（深度计数已还原）");
        }

        /// <summary>
        /// 解码兜底必须能识别「解出来全是 U+FFFD」，也要能对付「解出来全是拉丁乱码」——
        /// 后者连 U+FFFD 都不给你。
        /// <para>
        /// 机器开了「Beta: 使用 UTF-8 提供全球语言支持」时，默认代码页是 65001，
        /// <c>Encoding.Default.GetString</c> 会把 GBK 字节解成一串替换字符且**不抛异常**；
        /// 旧实现看到「非空字符串」就 return，GBK 兜底永远轮不到，界面上就是一片「口口口」。
        /// </para>
        /// <para>
        /// **P1-12 改判**：早先这里还有一条「单字节代码页也先试严格 GBK」的锁（1252 上
        /// 要把 GBK 字节解成中文）。那条锁方向反了 —— 严格 GBK 对**成对**高位字节不抛异常，
        /// 于是本机的 cp1252 文本（<c>éé</c> = 0xE9 0xE9、"déjà" 里的一对）会被静默解成汉字，
        /// 是反方向的「成功乱码」。现在只在 65001 上让 GBK 抢在 ANSI 前面，
        /// 1252 等代码页一律先试 ANSI，本用例相应改成锁新契约（见下方「P1-12」注释块）。
        /// </para>
        /// </summary>
        private static void CaseDecodeReplacementGuard()
        {
            True(EncodedText.ContainsReplacementChar("a\uFFFDb"), "含 U+FFFD → 判定为解码失真");
            True(!EncodedText.ContainsReplacementChar("正常中文"), "正常中文 → 不算失真");
            True(!EncodedText.ContainsReplacementChar(string.Empty), "空串 → 不算失真");
            True(!EncodedText.ContainsReplacementChar(null), "null → 不算失真（不抛）");

            byte[] gbk = Encoding.GetEncoding(936).GetBytes("运行库 中文测试");
            // 显式传 936：本用例的结论依赖 ANSI 代码页，机器默认值在英文 Windows 上是 1252，
            // 那样断言会测到「另一条分支」（见下方 P1-12 段落）
            string decoded = EncodedText.Decode(gbk, Encoding.GetEncoding(936));
            Equal("运行库 中文测试", decoded, "GBK 字节解码结果正确（ANSI=936）");
            True(!EncodedText.ContainsReplacementChar(decoded), "GBK 解码结果不含替换字符");

            // ── P1-12：只有 65001 才让 GBK 抢在 ANSI 前面 ──
            // 1252 上「先 ANSI」是刻意的取舍：捡回本机西欧文本的正确性，
            // 代价是「从中文机器拷来的 GBK 文件」在本机显示为可预期的乱码。
            var cp1252 = Encoding.GetEncoding(1252);

            // ① 反向约束不能丢：因为 GBK 不再抢，cp1252 的西文必须原样解出来
            byte[] latin = cp1252.GetBytes("café résumé");
            Equal("café résumé", EncodedText.Decode(latin, cp1252), "cp1252 西欧文本不被 GBK 抢走");

            // ② 核心回归锁：0xE9 0xE9 是**合法的 GBK 双字节**，老实现会把它解成一个汉字，
            //    于是本机的 "éé" 变成乱码汉字 —— 这正是 P1-12 要消灭的「成功乱码」。
            byte[] pairedLatin = cp1252.GetBytes("éé");
            Equal("éé", EncodedText.Decode(pairedLatin, cp1252), "成对高位字节的西欧文本不被 GBK 抢走");

            // ③ 1252 上遇到 GBK 字节：不再猜，结果就等于按 1252 解（可预期的乱码）
            Equal(cp1252.GetString(gbk), EncodedText.Decode(gbk, cp1252), "ANSI=1252 按 ANSI 解码（不再猜 GBK）");

            // 65001（Beta: UTF-8 全球语言支持）仍然必须走 GBK 严格档，
            // 而不是靠 U+FFFD 守卫绕一圈
            Equal("运行库 中文测试", EncodedText.Decode(gbk, Encoding.UTF8), "ANSI=65001 时仍能解出 GBK 中文");
            // 936 路径必须保持原样（中文 Windows 的真实环境）
            Equal("运行库 中文测试", EncodedText.Decode(gbk, Encoding.GetEncoding(936)), "ANSI=936 路径不变");

            // UTF-8 与 BOM 两条老路径不能被这次改动带坏
            Equal("中文", EncodedText.Decode(Encoding.UTF8.GetBytes("\uFEFF中文")), "UTF-8 BOM 仍被剥掉");
            Equal(string.Empty, EncodedText.Decode(new byte[0]), "空字节数组 → 空串");
        }

        /// <summary>
        /// 本轮审计修复的回归锁：打包脚本不得整目录删除 <c>dist</c>。
        /// <para>
        /// 便携模式下 <c>dist\Data</c> 就是用户数据（勾选记录、判定缓存、日志），
        /// 旧脚本的 <c>rd /s /q "%DIST%"</c> 会在每次重打包时把它们静默删光。
        /// .bat 没法在自测进程里执行，只能用文本断言把「不许再出现整目录删除」钉住。
        /// </para>
        /// </summary>
        private static void CaseBuildScriptKeepsData()
        {
            string path = FindRepoFile("build-release.bat");
            True(path != null, "定位到 build-release.bat");
            if (path == null)
            {
                return;
            }

            string text = File.ReadAllText(path, Encoding.UTF8);
            True(text.IndexOf("rd /s /q \"%DIST%\"", StringComparison.OrdinalIgnoreCase) < 0,
                 "不再整目录删除 dist（否则会带走 dist\\Data）");
            True(text.IndexOf("del /q \"%DIST%\\WingetManager.exe\"", StringComparison.OrdinalIgnoreCase) >= 0,
                 "只删除旧的 exe");
            True(text.IndexOf("\"%DIST%\\*.pdb\"", StringComparison.OrdinalIgnoreCase) >= 0,
                 "顺手清理旧 pdb 残留");
        }

        /// <summary>
        /// T41：窗口按钮字形必须保持矢量（DataTemplate），不许回退到字体字符。
        /// <para>
        /// ⓘ ─ □ ✕ ❐ 这类字符在字体里大小、粗细、基线参差，❐ 还常缺字；
        /// 矢量描边才谈得上「精致」。本用例锁三件事：
        /// ① Styles.xaml 定义了全部四个字形资源（Info 随标题栏 ⓘ 一起移除）；
        /// ② 主窗口与三个对话框的按钮全部改用 ContentTemplate，XAML 里不再出现
        ///    <c>Content="□"</c> 这类字体字符写法；
        /// ③ 最大化/还原图标的切换走 FindResource("Glyph.Window.Restore"/"...Maximize")。
        /// </para>
        /// </summary>
        private static void CaseWindowGlyphsVectorized()
        {
            string root = FindRepoRoot();
            True(root != null, "定位到仓库根");
            if (root == null)
            {
                return;
            }

            string styles = File.ReadAllText(Path.Combine(root,
                "WingetManagerWpf", "Theme", "Styles.xaml"), Encoding.UTF8);
            foreach (string glyph in new[]
                     {
                         "Glyph.Window.Minimize", "Glyph.Window.Maximize",
                         "Glyph.Window.Restore", "Glyph.Window.Close"
                     })
            {
                True(styles.IndexOf("x:Key=\"" + glyph + "\"", StringComparison.Ordinal) >= 0,
                     "Styles.xaml 定义了 " + glyph);
            }

            string main = File.ReadAllText(Path.Combine(root,
                "WingetManagerWpf", "Views", "MainWindow.xaml"), Encoding.UTF8);
            True(main.IndexOf("Glyph.Window.Maximize", StringComparison.Ordinal) >= 0
                 && main.IndexOf("Glyph.Window.Close", StringComparison.Ordinal) >= 0,
                 "MainWindow.xaml 三个窗口按钮全部用矢量字形");
            True(main.IndexOf("Content=\"\u25A1\"", StringComparison.Ordinal) < 0
                 && main.IndexOf("Content=\"\u2715\"", StringComparison.Ordinal) < 0
                 && main.IndexOf("Content=\"\u24D8\"", StringComparison.Ordinal) < 0,
                 "MainWindow.xaml 不再用字体字符当窗口按钮（□ ✕ ⓘ）");

            string code = File.ReadAllText(Path.Combine(root,
                "WingetManagerWpf", "Views", "MainWindow.xaml.cs"), Encoding.UTF8);
            True(code.IndexOf("Glyph.Window.Restore", StringComparison.Ordinal) >= 0
                 && code.IndexOf("Glyph.Window.Maximize", StringComparison.Ordinal) >= 0,
                 "最大化/还原图标切换走矢量 DataTemplate（不再赋字符常量）");
            True(code.IndexOf("Content = \"\u2750\"", StringComparison.Ordinal) < 0,
                 "不再给 MaximizeButton 赋 ❐ 字符");

            foreach (string dialog in new[] { "AboutDialog.xaml", "ExportDialog.xaml", "WingetGuideDialog.xaml" })
            {
                string text = File.ReadAllText(Path.Combine(root, "WingetManagerWpf", "Views", dialog),
                    Encoding.UTF8);
                True(text.IndexOf("Glyph.Window.Close", StringComparison.Ordinal) >= 0,
                     dialog + " 的关闭按钮用矢量字形");
            }
        }

        /// <summary>
        /// 静态哨兵（本轮审计修复）：浮动选择条上的两个按钮必须真的接线，且「绕过 ViewModel
        /// 直接改勾选表」的两条路径（撤销 / 反选）必须显式提交。
        /// <para>
        /// 为什么这类问题只能靠源码断言兜住：MainWindow 需要 WPF 才能实例化，自测工程链接不了
        /// 它，而这两处断掉的后果都不会抛异常 —— 按钮点了没反应、勾选改了不落盘，只能靠人眼发现。
        /// </para>
        /// </summary>
        private static void CaseSelectionBarWiring()
        {
            string root = FindRepoRoot();
            True(root != null, "定位到仓库根");
            if (root == null)
            {
                return;
            }

            string views = Path.Combine(root, "WingetManagerWpf", "Views");
            string code = File.ReadAllText(Path.Combine(views, "MainWindow.xaml.cs"), Encoding.UTF8);
            string v3 = File.ReadAllText(Path.Combine(views, "MainWindow.V3.cs"), Encoding.UTF8);

            // ① 选择条按钮：有 Click 订阅，且指向的两个方法确实存在
            True(code.IndexOf("InvertButton.Click +=", StringComparison.Ordinal) >= 0,
                 "选择条「反选」按钮已订阅 Click");
            True(code.IndexOf("ClearSelectionButton.Click +=", StringComparison.Ordinal) >= 0,
                 "选择条「清空」按钮已订阅 Click");
            True(v3.IndexOf("private void ClearAllSelection()", StringComparison.Ordinal) >= 0,
                 "MainWindow.V3 提供 ClearAllSelection 实现");
            True(v3.IndexOf("private void InvertVisible()", StringComparison.Ordinal) >= 0,
                 "MainWindow.V3 提供 InvertVisible 实现");

            // ② 清空动作只有一个实现：⋯ 菜单也走同一个方法（不允许各写一遍）
            True(CountOf(v3, "ClearAllSelection()") >= 2,
                 "⋯ 菜单与选择条共用 ClearAllSelection（出现 ≥2 处）");

            // ③ 直接改勾选表之后必须提交：撤销 + 反选各一次
            True(CountOf(v3, "_vm.CommitSelectionChange()") >= 2,
                 "撤销/反选后都调用了 CommitSelectionChange（出现 ≥2 处）");
            True(v3.IndexOf("_vm.RefreshCounts();", StringComparison.Ordinal) < 0,
                 "MainWindow.V3 不再用只重算不落盘的 RefreshCounts 收尾");

            // ④ 按钮文案走 Strings，不再硬编码
            string strings = File.ReadAllText(Path.Combine(root, "WingetManagerWpf", "Core", "Strings.cs"),
                Encoding.UTF8);
            True(strings.IndexOf("ButtonClearSelection", StringComparison.Ordinal) >= 0,
                 "Strings 定义 ButtonClearSelection");
            True(code.IndexOf("ClearSelectionButton.Content = Strings.ButtonClearSelection", StringComparison.Ordinal) >= 0,
                 "「清空」按钮文案取自 Strings");

            // ⑤ 键盘入口与按钮/菜单共用同一实现。
            // Ctrl+A / Ctrl+Shift+A / Ctrl+I 曾经直接调 _vm.SetAll / _vm.Invert：结果是不弹撤销、
            // 不显示统一的 Toast、提示文案也不一样 —— 同一个动作两种行为，只有按快捷键的用户才会遇到。
            True(code.IndexOf("ClearAllSelection();", StringComparison.Ordinal) >= 0,
                 "Ctrl+Shift+A 走 ClearAllSelection");
            True(code.IndexOf("SelectAllVisible();", StringComparison.Ordinal) >= 0,
                 "Ctrl+A 走 SelectAllVisible");
            True(code.IndexOf("InvertVisible();", StringComparison.Ordinal) >= 0,
                 "Ctrl+I 走 InvertVisible");
            True(code.IndexOf("_vm.SetAll(", StringComparison.Ordinal) < 0,
                 "MainWindow.xaml.cs 不再绕开外壳直接调 _vm.SetAll");
            True(code.IndexOf("_vm.Invert()", StringComparison.Ordinal) < 0,
                 "MainWindow.xaml.cs 不再绕开外壳直接调 _vm.Invert");
        }

        /// <summary>
        /// 真机点「清空」时发现的文案错位：底栏播「已取消选中当前 82 项」，浮动条同时说
        /// 「已清空 54 项勾选」—— 两个数字当场打架。根因是批量操作按"视图里可勾选的行数"计数，
        /// 而不是"真正改了状态的行数"。重复点同一个动作也不该播一句 0 项的废话。
        /// </summary>
        private static void CaseBatchFlashCountsChanges()
        {
            var shell = new FakeShell();
            var vm = new MainViewModel(null, null, null, null, null, null, null, shell);
            var packages = new List<Package>
            {
                new Package { PackageIdentifier = "A.One", Name = "One", Reinstallable = true },
                new Package { PackageIdentifier = "B.Two", Name = "Two", Reinstallable = true },
                new Package { PackageIdentifier = "C.Dep", Name = "Dep", Reinstallable = true, IsDependency = true },
                new Package { PackageIdentifier = "ARP\\Nope", Name = "Nope", Reinstallable = false }
            };

            FieldInfo field = typeof(MainViewModel).GetField("_packages", BindingFlags.NonPublic | BindingFlags.Instance);
            True(field != null, "反射取到 _packages 字段");
            if (field == null)
            {
                return;
            }

            field.SetValue(vm, packages);

            vm.SetAll(true);
            Equal("已全选当前 3 项", shell.LastFlash,
                  "首次全选按实际改动的 3 项播报（不可重装的 ARP 项不计）");

            shell.Reset();
            vm.SetAll(true);
            True(shell.LastFlash == null, "重复全选无变化，保持静默（不播 0 项）");

            vm.SetAll(false);
            Equal("已取消选中当前 3 项", shell.LastFlash, "全不选按实际改动的 3 项播报");

            shell.Reset();
            vm.SetAll(false);
            True(shell.LastFlash == null, "重复全不选同样静默");
        }

        /// <summary>只记录最后一次 Flash 的假外壳：批量操作的文案断言只需要这一条能力。</summary>
        private sealed class FakeShell : IMainShell
        {
            /// <summary>最近一次 Flash 的原文；null = 这次操作没有播报。</summary>
            public string LastFlash;

            public void Reset()
            {
                LastFlash = null;
            }

            public void FocusSearch()
            {
            }

            public void Flash(string message)
            {
                LastFlash = message;
            }

            public void CopyToClipboard(string text)
            {
            }

            public void OpenExportDialog()
            {
            }

            public void ShowWingetGuide(string detail)
            {
            }

            public void ShowAbout()
            {
            }

            public void ScrollToGroup(string group)
            {
            }

            public void RequestBackgroundRelayout()
            {
            }
        }

        /// <summary>
        /// T69：C# 导出规则表 ↔ Python 重建脚本规则表必须逐条一致。
        /// <para>
        /// 背景：<c>WingetManagerWpf/Services/ExportProfiles.cs</c>（app 内导出）与
        /// <c>tools/rebuild_uninstallable_html.py</c>（重新生成待装清单的离线脚本）各存一份
        /// 「运行库 / 系统自带 / 驱动 / 服务助手 / msix 前缀 / 别名」关键词表。两边漂移的后果
        /// 不是崩溃，而是**同一个包在 app 里被排除、在重建出来的 HTML 里又出现**——这种不一致
        /// 只有人工比对才可能发现，所以在这里用反射读 C# 私有表、按文法解析 Python 侧，逐条锁死。
        /// </para>
        /// <para>
        /// 覆盖范围：6 张字符串表 + <c>NameAliases</c>。不覆盖 <c>SATELLITE_HOST_RULES</c>——
        /// 那张表由脚本自己的 <c>cs_satellite_rules()</c> 在每次运行时与 C# 源码比对（<c>--check</c> 同一条路），
        /// 再在 C# 侧解析三层嵌套元组只会得到一份更难维护的重复实现。
        /// </para>
        /// <para>
        /// 这里依赖源码文本，所以两处改法约束：Python 侧的表必须是
        /// <c>NAME = [...]</c> / <c>(...)</c> / <c>{...}</c> 一行开头的写法（现有格式就是这样），
        /// 注释里的引号会被跳过（只解析配对的括号区间内的字符串字面量）。
        /// </para>
        /// </summary>
        private static void CaseRuleTablesInSync()
        {
            string root = FindRepoRoot();
            True(root != null, "定位到仓库根");
            if (root == null)
            {
                return;
            }

            string pyPath = Path.Combine(root, "tools", "rebuild_uninstallable_html.py");
            True(File.Exists(pyPath), "定位到 tools/rebuild_uninstallable_html.py");
            if (!File.Exists(pyPath))
            {
                return;
            }

            string py = File.ReadAllText(pyPath, Encoding.UTF8);

            CompareHintTable(py, "RuntimeHints", "RUNTIME_HINTS", "运行库关键词");
            CompareHintTable(py, "BuiltinHints", "BUILTIN_HINTS", "系统自带关键词");
            CompareHintTable(py, "BuiltinMsixPrefixes", "BUILTIN_MSIX_PREFIXES", "系统自带 msix 前缀");
            CompareHintTable(py, "DriverHints", "DRIVER_HINTS", "驱动关键词");
            CompareHintTable(py, "SatelliteHints", "SATELLITE_HINTS", "服务/助手关键词");
            CompareHintTable(py, "GenericIdSegments", "GENERIC_SEGMENTS", "标识符无意义段");

            // 别名表：Python 侧是 {"k": "v", ...}，解析出来是 [k1,v1,k2,v2,...] 的扁平静态序列
            Dictionary<string, string> aliases = PrivateStringDictionary("NameAliases");
            True(aliases != null, "ExportProfiles.NameAliases 可读（反射）");
            List<string> pyAliases = PyStringSequence(py, "NAME_ALIASES");
            True(pyAliases != null, "NAME_ALIASES 在脚本里可解析");
            if (aliases != null && pyAliases != null)
            {
                Equal(aliases.Count, pyAliases.Count / 2, "别名表 key/value 成对且条数一致");
                for (int i = 0; i + 1 < pyAliases.Count; i += 2)
                {
                    string key = pyAliases[i];
                    string value = pyAliases[i + 1];
                    string actual;
                    bool hit = aliases.TryGetValue(key, out actual);
                    True(hit && string.Equals(actual, value, StringComparison.Ordinal),
                         "别名 " + key + " → " + value
                         + (hit ? "（C# 里是 " + actual + "）" : "（C# 里没有这个 key）"));
                }
            }
        }

        /// <summary>比对一张关键词表：C# 私有静态 string[] ↔ Python 侧的同名列表（逐条、按顺序）。</summary>
        private static void CompareHintTable(string pyText, string csField, string pyName, string label)
        {
            string[] cs = PrivateStringArray(csField);
            True(cs != null, "ExportProfiles." + csField + " 可读（反射）");
            if (cs == null)
            {
                return;
            }

            List<string> py = PyStringSequence(pyText, pyName);
            True(py != null, pyName + " 在脚本里可解析");
            if (py == null)
            {
                return;
            }

            Equal(cs.Length, py.Count, label + " 条数一致");

            int diff = -1;
            int count = Math.Min(cs.Length, py.Count);
            for (int i = 0; i < count; i++)
            {
                if (!string.Equals(cs[i], py[i], StringComparison.Ordinal))
                {
                    diff = i;
                    break;
                }
            }

            string detail = diff < 0
                ? string.Empty
                : "（第 " + diff + " 条 C#=[" + cs[diff] + "] PY=[" + py[diff] + "]）";
            True(diff < 0 && cs.Length == py.Count, label + " 逐条一致" + detail);
        }

        /// <summary>
        /// T70：导出初始路径必须真的读回「上次导出路径」，而不是每次都用默认导出目录。
        /// <para>
        /// 终审发现的缺口：<c>settings.ExportPath</c> 导出后写盘、启动时读进 <see cref="AppSettings"/>，
        /// 但**从来没被读过**——导出对话框永远拿 <c>AppPaths.DefaultExportPath()</c> 当初始值，
        /// 于是「记住上次路径」（PRD P0-F.2）名存实亡，注释里那句「下次打开默认用它」是假话。
        /// 这类断链不会抛异常、不会报错，只能靠源码断言兜住（同 T41 / T42 的理由）。
        /// </para>
        /// </summary>
        private static void CaseExportPathRemembered()
        {
            string root = FindRepoRoot();
            True(root != null, "定位到仓库根");
            if (root == null)
            {
                return;
            }

            string main = File.ReadAllText(Path.Combine(root,
                "WingetManagerWpf", "Views", "MainWindow.xaml.cs"), Encoding.UTF8);

            True(main.IndexOf("private string ResolveExportInitialPath()", StringComparison.Ordinal) >= 0,
                 "MainWindow 有 ResolveExportInitialPath（唯一入口）");
            True(main.IndexOf("_settings != null ? _settings.ExportPath : null", StringComparison.Ordinal) >= 0,
                 "该入口真的读 settings.ExportPath");
            True(main.IndexOf("string initialPath = ResolveExportInitialPath();", StringComparison.Ordinal) >= 0,
                 "导出对话框的初始值走记忆路径");
            True(main.IndexOf("_exportPathCache = ResolveExportInitialPath();", StringComparison.Ordinal) >= 0,
                 "页面快照的导出路径也走记忆路径");
            True(main.IndexOf("_exportPathCache = null;", StringComparison.Ordinal) >= 0,
                 "导出成功后清缓存（否则界面停在旧路径）");
            True(main.IndexOf("ExportPathPolicy.IsUsable(remembered)", StringComparison.Ordinal) >= 0,
                 "判据入口指向 ExportPathPolicy（唯一来源，可被 UiTest 按源码链接做行为断言）");

            string policy = File.ReadAllText(Path.Combine(root,
                "WingetManagerWpf", "Core", "ExportPathPolicy.cs"), Encoding.UTF8);
            True(policy.IndexOf("File.Exists(full)", StringComparison.Ordinal) >= 0,
                 "读取侧要求「那个文件确实还在」（挡住旧版本遗留的陈旧路径）");

            string dialog = File.ReadAllText(Path.Combine(root,
                "WingetManagerWpf", "Views", "ExportDialog.xaml.cs"), Encoding.UTF8);
            True(dialog.IndexOf("SafeFileExists(result.JsonPath)", StringComparison.Ordinal) >= 0,
                 "只有清单确实落盘才写回 ExportPath（不记一个不存在的文件）");
            True(dialog.IndexOf("_settings.ExportPath = result.JsonPath;", StringComparison.Ordinal) >= 0,
                 "写回动作本身仍在");
        }

        /// <summary>反射读 ExportProfiles 的私有静态 string[] 字段（找不到返回 null，由断言报错）。</summary>
        private static string[] PrivateStringArray(string fieldName)
        {
            FieldInfo info = typeof(ExportProfiles).GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Static);
            return info == null ? null : info.GetValue(null) as string[];
        }

        /// <summary>反射读 ExportProfiles 的私有静态 Dictionary&lt;string,string&gt; 字段。</summary>
        private static Dictionary<string, string> PrivateStringDictionary(string fieldName)
        {
            FieldInfo info = typeof(ExportProfiles).GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Static);
            return info == null ? null : info.GetValue(null) as Dictionary<string, string>;
        }

        /// <summary>
        /// 从 Python 源码里取出 <c>NAME = [...]</c> / <c>(...)</c> / <c>{...}</c> 区间内的
        /// 全部字符串字面量（按出现顺序，含义交给调用方解释）。
        /// <para>
        /// 为什么不用正则粗暴抓引号：区间内含中文注释，注释里的括号会提前截断区间；
        /// 这里显式跳过 <c>#</c> 到行尾的部分，并处理 <c>\\</c> / <c>\"</c> 两种转义
        /// （msix 前缀用 <c>"msix\\microsoft.windows"</c> 的写法，值里要还原成单反斜杠）。
        /// </para>
        /// </summary>
        private static List<string> PyStringSequence(string text, string name)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(name))
            {
                return null;
            }

            int at = text.IndexOf(name + " = ", StringComparison.Ordinal);
            if (at < 0)
            {
                return null;
            }

            int open = at + name.Length + 3;
            if (open >= text.Length)
            {
                return null;
            }

            char opener = text[open];
            char closer = opener == '[' ? ']' : (opener == '(' ? ')' : (opener == '{' ? '}' : '\0'));
            if (closer == '\0')
            {
                return null;
            }

            var values = new List<string>();
            int i = open + 1;
            while (i < text.Length)
            {
                char c = text[i];

                if (c == '#')
                {
                    while (i < text.Length && text[i] != '\n')
                    {
                        i++;
                    }

                    continue;
                }

                if (c == '"')
                {
                    var sb = new StringBuilder();
                    i++;
                    while (i < text.Length && text[i] != '"')
                    {
                        if (text[i] == '\\' && i + 1 < text.Length)
                        {
                            i++;
                            char esc = text[i];
                            if (esc == 'n')
                            {
                                sb.Append('\n');
                            }
                            else if (esc == 't')
                            {
                                sb.Append('\t');
                            }
                            else
                            {
                                sb.Append(esc);
                            }
                        }
                        else
                        {
                            sb.Append(text[i]);
                        }

                        i++;
                    }

                    i++; // 越过收尾引号
                    values.Add(sb.ToString());
                    continue;
                }

                if (c == closer)
                {
                    return values;
                }

                i++;
            }

            // 没找到收尾符号：区间没闭合，按「解析失败」处理（宁可比对不上也不要静默通过）
            return null;
        }

        /// <summary>子串出现次数（静态哨兵用来数「有几处调用」）。</summary>
        private static int CountOf(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle))
            {
                return 0;
            }

            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }

            return count;
        }

        /// <summary>从测试程序所在目录向上找仓库根（以 WingetManagerWpf.sln 为标记，最多 6 层）。</summary>
        private static string FindRepoRoot()
        {
            try
            {
                var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                for (int i = 0; i < 6 && dir != null; i++)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "WingetManagerWpf.sln")))
                    {
                        return dir.FullName;
                    }

                    dir = dir.Parent;
                }
            }
            catch (Exception)
            {
                // 定位失败按「找不到」处理，由断言给出结论
            }

            return null;
        }

        /// <summary>从测试程序所在目录向上找仓库根里的文件（最多 6 层）。</summary>
        private static string FindRepoFile(string fileName)
        {
            try
            {
                var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                for (int i = 0; i < 6 && dir != null; i++)
                {
                    string candidate = Path.Combine(dir.FullName, fileName);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }

                    dir = dir.Parent;
                }
            }
            catch (Exception)
            {
                // 定位失败按「找不到」处理，由断言给出结论
            }

            return null;
        }

        // ══════════════ S0 底座件用例（v7） ══════════════

        /// <summary>T54：ExportCoordinator 成功路径 —— 三产物全部提交，旧文件被覆盖。</summary>
        private static void CaseExportCoordinatorSuccess()
        {
            string dir = NewTempDir();
            string json = Path.Combine(dir, "apps.json");
            File.WriteAllBytes(json, Encoding.UTF8.GetBytes("OLD-JSON"));

            var artifacts = new List<ExportArtifact>
            {
                new ExportArtifact(json, Encoding.UTF8.GetBytes("NEW-JSON")),
                new ExportArtifact(Path.Combine(dir, "恢复-apps.bat"), Encoding.ASCII.GetBytes("NEW-BAT")),
                new ExportArtifact(Path.Combine(dir, "uninstallable.html"), Encoding.UTF8.GetBytes("NEW-HTML"))
            };

            var coordinator = new ExportCoordinator();
            ExportResult result = coordinator.WriteTransactional(artifacts);

            Equal(ExportOutcome.Succeeded, result.Outcome, "四态 = Succeeded");
            Equal(3, result.Files.Count, "Files = 3");
            Equal("NEW-JSON", File.ReadAllText(json), "旧文件被覆盖为新内容");
            Equal("NEW-BAT", File.ReadAllText(Path.Combine(dir, "恢复-apps.bat")), "bat 落盘");
            True(Directory.GetFiles(dir, "*.tmp").Length == 0, "无 .tmp 残留");
        }

        /// <summary>T55：commit 中途失败 → 已提交文件被写回导出前原字节（CommitFailedRolledBack）。</summary>
        private static void CaseExportCoordinatorRollback()
        {
            string dir = NewTempDir();
            string json = Path.Combine(dir, "apps.json");
            File.WriteAllBytes(json, Encoding.UTF8.GetBytes("ORIGINAL"));

            // 第二个目标指向一个「已存在的目录」：commit 在该文件上必然失败
            string blocked = Path.Combine(dir, "blocked");
            Directory.CreateDirectory(blocked);

            var artifacts = new List<ExportArtifact>
            {
                new ExportArtifact(json, Encoding.UTF8.GetBytes("NEW")),
                new ExportArtifact(blocked, Encoding.UTF8.GetBytes("NOPE"))
            };

            var coordinator = new ExportCoordinator();
            ExportResult result = coordinator.WriteTransactional(artifacts);

            Equal(ExportOutcome.CommitFailedRolledBack, result.Outcome, "四态 = CommitFailedRolledBack");
            Equal("ORIGINAL", File.ReadAllText(json), "已提交文件被写回导出前原字节");
            True(Directory.Exists(blocked), "失败目标仍是原目录、未被破坏");
            True(Directory.GetFiles(dir, "*.tmp").Length == 0, "无 .tmp 残留");
            Equal(0, result.Files.Count, "失败后 Files 清空");
        }

        /// <summary>
        /// T55b：commit 在「已存在且被独占打开」的目标上失败时，**失败的那个文件本身**也要进回滚。
        /// <para>
        /// 为什么单开一条：Commit 的兜底是 FallbackCopy（<c>File.Copy(tmp, target, true)</c>，
        /// 先截断再写），它在截断之后才失败（磁盘满 / IO 错误 / 目标中途变只读）时，那个目标
        /// 既不在 committed 里（committed 只在成功后自增），也不是「完全没动过」。
        /// 只回滚 <c>i &lt; committed</c> 会把它留在半截状态，却回报
        /// <see cref="ExportOutcome.CommitFailedRolledBack"/>（「已全部恢复」）——数据丢失 + 谎报。
        /// </para>
        /// <para>
        /// 制造方式：用 <c>FileShare.Read</c> 独占打开目标 —— prepare 阶段读旧字节、写临时文件都能过，
        /// commit 阶段写目标一律被拒（Replace 与 Copy 都要写）。断言终态是**如实的**
        /// <see cref="ExportOutcome.RollbackFailed"/>，且两个文件的旧内容都完好（没被截成 0 字节）。
        /// </para>
        /// </summary>
        private static void CaseExportCoordinatorFailingTargetRolledBack()
        {
            string dir = NewTempDir();
            string first = Path.Combine(dir, "apps.json");
            string locked = Path.Combine(dir, "恢复-apps.bat");
            File.WriteAllBytes(first, Encoding.UTF8.GetBytes("OLD-FIRST"));
            File.WriteAllBytes(locked, Encoding.UTF8.GetBytes("OLD-LOCKED"));

            var artifacts = new List<ExportArtifact>
            {
                new ExportArtifact(first, Encoding.UTF8.GetBytes("NEW-FIRST")),
                new ExportArtifact(locked, Encoding.UTF8.GetBytes("NEW-LOCKED"))
            };

            ExportResult result;
            using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                result = new ExportCoordinator().WriteTransactional(artifacts);
            }

            Equal(ExportOutcome.RollbackFailed, result.Outcome,
                "回不动时如实报 RollbackFailed（不再谎称已全部恢复）");
            Equal(1, result.RollbackFailures.Count, "失败清单里只有那个被独占的目标");
            True(result.RollbackFailures[0].IndexOf("恢复-apps.bat", StringComparison.Ordinal) >= 0,
                 "失败清单指出具体文件");
            Equal("OLD-FIRST", File.ReadAllText(first), "已提交的第一个文件被写回原字节");
            Equal("OLD-LOCKED", File.ReadAllText(locked), "失败目标没有被截断（旧内容完好）");
            True(File.Exists(locked + ".bak")
                 && File.ReadAllText(locked + ".bak") == "OLD-LOCKED",
                 "兜底覆盖确实走了 FallbackCopy（.bak 里是覆盖前的旧内容）");
            True(Directory.GetFiles(dir, "*.tmp").Length == 0, "无 .tmp 残留");
        }

        /// <summary>T56：prepare 阶段失败 → StagingFailed，目标一个都没动、无 .tmp 残留。</summary>
        private static void CaseExportCoordinatorStagingFailed()
        {
            string dir = NewTempDir();
            // 让第二个产物的「父目录」其实是一个文件 → 写临时文件必然失败
            string blocker = Path.Combine(dir, "notadir");
            File.WriteAllText(blocker, "x");

            string first = Path.Combine(dir, "a.json");
            string second = Path.Combine(blocker, "b.json"); // 父路径是文件

            var artifacts = new List<ExportArtifact>
            {
                new ExportArtifact(first, Encoding.UTF8.GetBytes("A")),
                new ExportArtifact(second, Encoding.UTF8.GetBytes("B"))
            };

            var coordinator = new ExportCoordinator();
            ExportResult result = coordinator.WriteTransactional(artifacts);

            Equal(ExportOutcome.StagingFailed, result.Outcome, "四态 = StagingFailed");
            True(!File.Exists(first), "准备阶段失败不应提交任何目标");
            True(Directory.GetFiles(dir, "*.tmp").Length == 0, "无 .tmp 残留");
        }

        /// <summary>T57：RuntimeCache.Clear() 清空条目并把空 schema 落盘。</summary>
        private static void CaseRuntimeCacheClear()
        {
            string dir = NewTempDir();
            string path = Path.Combine(dir, "metadata-cache.json");
            var cache = new RuntimeCache(path, null);
            cache.Put("a.b", true);
            cache.Put("c.d", false);

            Equal(2, cache.Count, "清理前 2 条");
            Equal(2, cache.Clear(), "Clear 返回清理条数");
            Equal(0, cache.Count, "清理后 0 条");

            var reloaded = new RuntimeCache(path, null);
            Equal(0, reloaded.Count, "重载后仍为空（空 entries 已落盘）");
        }

        /// <summary>T58：PackageRowModel 投影 + IsChecked 只在可重装行生效并通知。</summary>
        private static void CasePackageRowModel()
        {
            var pkg = new Package
            {
                PackageIdentifier = "Google.Chrome",
                Name = string.Empty,
                Version = "126.0",
                Source = "winget",
                Reinstallable = true
            };

            PackageRowModel row = PackageRowModel.From(pkg, true);
            Equal("google.chrome", row.Key, "Key 小写化（Package.Key 保证）");
            Equal("Google.Chrome", row.DisplayName, "Name 为空回落包 ID");
            True(row.IsChecked, "可重装行带出勾选态");
            Equal(Groups.Software, row.Group, "可重装非运行库 = 软件组");

            int changes = 0;
            ((INotifyPropertyChanged)row).PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == "IsChecked")
                {
                    changes++;
                }
            };

            row.IsChecked = false;
            True(changes == 1, "IsChecked 变更通知一次");
            row.IsChecked = false;
            True(changes == 1, "同值不再通知");

            var bad = new Package { PackageIdentifier = "ARP\\x", Reinstallable = false };
            PackageRowModel badRow = PackageRowModel.From(bad, true);
            True(!badRow.IsChecked, "不可重装行投影为未勾");
            badRow.IsChecked = true;
            True(!badRow.IsChecked, "不可重装行设置勾选被忽略");
        }

        /// <summary>T59：GroupHeaderModel 计数文案 + Expanded 通知。</summary>
        private static void CaseGroupHeaderModel()
        {
            var header = new GroupHeaderModel(Groups.Software, 12, 3, true);
            Equal("3/12", header.CountText, "可勾选组显示 已选/可选");
            True(header.Selectable, "软件组可勾选");

            int changes = 0;
            ((INotifyPropertyChanged)header).PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == "Expanded")
                {
                    changes++;
                }
            };

            header.Expanded = false;
            True(changes == 1, "Expanded 变更通知");
            header.Expanded = false;
            True(changes == 1, "同值不通知");

            header.UpdateCounts(5, 12);
            Equal("5/12", header.CountText, "UpdateCounts 刷新 CountText");

            var unsupported = new GroupHeaderModel(Groups.Unsupported, 7, 0, true);
            True(!unsupported.Selectable, "winget 不支持组不可勾选");
            Equal("7", unsupported.CountText, "不可勾选组只显示总数");
        }

        /// <summary>
        /// T63：S2 的 BuildRowModels 产出的可绑定模型树，必须与 Rebuild 的渲染集合同构：
        /// 同样的分组顺序、行数、折叠态、勾选态，且搜索过滤后逐行一致。
        /// </summary>
        private static void CaseBuildRowModels()
        {
            var presenter = new ListPresenter();
            var chrome = new Package { PackageIdentifier = "A.Chrome", Name = "Chrome", Version = "1.0", Reinstallable = true };
            var dep = new Package { PackageIdentifier = "B.VC", Name = "VC Redist", Reinstallable = true, IsDependency = true };
            var legacy = new Package { PackageIdentifier = "ARP\\Old", Name = "Old", Reinstallable = false };
            var packages = new List<Package> { chrome, dep, legacy };

            var checkedMap = new Dictionary<string, bool>(StringComparer.Ordinal);
            checkedMap["a.chrome"] = true;
            var expandedMap = new Dictionary<string, bool>(StringComparer.Ordinal);
            expandedMap[Groups.Dependency] = false;

            VisibilityQuery query = new VisibilityQuery("", null, PackageViewMode.All, checkedMap);
            IList<GroupRowModels> groups = presenter.BuildRowModels(packages, query, expandedMap);
            IList<GroupRender> sections = presenter.Rebuild(packages, query, expandedMap);

            Equal(sections.Count, groups.Count, "模型分组数 = 渲染分组数");
            for (int i = 0; i < sections.Count; i++)
            {
                Equal(sections[i].Title, groups[i].Header.Title, "第 " + i + " 组标题一致");
                Equal(sections[i].Rows.Count, groups[i].Rows.Count, "第 " + i + " 组行数一致");
                Equal(sections[i].Expanded, groups[i].Header.Expanded, "第 " + i + " 组折叠态一致");
                Equal(sections[i].SelectedCount, groups[i].Header.SelectedCount, "第 " + i + " 组已选计数一致");
                Equal(sections[i].SelectableCount, groups[i].Header.SelectableCount, "第 " + i + " 组可选计数一致");

                for (int j = 0; j < sections[i].Rows.Count; j++)
                {
                    Equal(sections[i].Rows[j].Key, groups[i].Rows[j].Key, "组内第 " + j + " 行是同一个包");
                    Equal(query.IsChecked(sections[i].Rows[j].Key), groups[i].Rows[j].IsChecked,
                          "组内第 " + j + " 行勾选态投影一致");
                }
            }

            // 不可重装行恒不勾（即便 checkedMap 误含它）
            var badChecked = new Dictionary<string, bool>(StringComparer.Ordinal);
            badChecked["arp\\old"] = true;
            IList<GroupRowModels> forced = presenter.BuildRowModels(
                packages, new VisibilityQuery("", null, PackageViewMode.All, badChecked), null);
            PackageRowModel legacyRow = null;
            foreach (GroupRowModels g in forced)
            {
                foreach (PackageRowModel r in g.Rows)
                {
                    if (r.Key == "arp\\old")
                    {
                        legacyRow = r;
                    }
                }
            }
            True(legacyRow != null, "不可重装行仍在模型树中");
            True(legacyRow != null && !legacyRow.IsChecked, "不可重装行恒投影为未勾");

            // 搜索过滤后行数收缩，模型树同步收缩（与 SearchQuery 一致）
            IList<SearchToken> tokens = SearchQuery.Tokenize("chrome");
            IList<GroupRowModels> searched = presenter.BuildRowModels(
                packages, new VisibilityQuery("", tokens, PackageViewMode.All, null), null);
            int searchedRows = 0;
            foreach (GroupRowModels g in searched)
            {
                searchedRows += g.Rows.Count;
            }
            Equal(1, searchedRows, "搜索 chrome 后模型树只剩 1 行");

            // 折叠态 → 组头 CountText 文案仍正确
            GroupRowModels depGroup = null;
            foreach (GroupRowModels g in groups)
            {
                if (g.Header.Title == Groups.Dependency)
                {
                    depGroup = g;
                }
            }
            True(depGroup != null && !depGroup.Header.Expanded, "模型组头折叠态传递");
            Equal("0/1", depGroup == null ? string.Empty : depGroup.Header.CountText, "模型组头计数文案");
        }

        /// <summary>T60：UndoService 单快照 —— 防御性拷贝、取走即失效。</summary>
        private static void CaseUndoService()
        {
            var service = new UndoService();
            True(!service.CanUndo, "初始无可撤销");

            var map = new Dictionary<string, bool>(StringComparer.Ordinal)
            {
                { "a", true },
                { "b", false }
            };
            service.Capture(map, "取消勾选 1 项");
            True(service.CanUndo, "捕获后可撤销");
            Equal("取消勾选 1 项", service.PendingMessage, "保留消息");

            // 防御性拷贝：捕获后再改原表，不影响快照
            map["a"] = false;
            map["c"] = true;

            IDictionary<string, bool> taken;
            string message;
            True(service.TryTake(out taken, out message), "取走快照成功");
            Equal(2, taken.Count, "快照是捕获时的 2 条");
            True(taken["a"], "快照保留捕获时 a=true（未被后续改动污染）");
            True(!taken.ContainsKey("c"), "快照不含捕获后新增的 c");
            True(!service.CanUndo, "取走后不可再撤销");
            True(!service.TryTake(out taken, out message), "再次取走失败");
        }

        /// <summary>T61：NavigationStack 默认主页 / push / pop / 参数 / Reset。</summary>
        private static void CaseNavigationStack()
        {
            var nav = new NavigationStack();
            Equal(NavigationDestination.Packages, nav.Current.Destination, "默认主页 = 软件清单");
            True(!nav.CanGoBack, "栈底不可返回");

            True(!nav.Navigate(new NavigationRequest(NavigationDestination.Packages)), "重复导航当前项返回 false");
            True(nav.Navigate(new NavigationRequest(NavigationDestination.Export)), "切到导出中心");
            Equal(NavigationDestination.Export, nav.Current.Destination, "当前 = 导出中心");
            True(nav.CanGoBack, "可返回");

            True(nav.Navigate(new NavigationRequest(NavigationDestination.Diagnostics, "log")), "带参数切到诊断");
            Equal("log", nav.Current.Parameter, "参数保留");

            True(nav.GoBack(), "返回上一页");
            Equal(NavigationDestination.Export, nav.Current.Destination, "回到导出中心");
            True(nav.GoBack(), "再返回");
            Equal(NavigationDestination.Packages, nav.Current.Destination, "回到清单主页");
            True(!nav.GoBack(), "栈底不可再返回");

            nav.Reset(new NavigationRequest(NavigationDestination.Overview));
            Equal(NavigationDestination.Overview, nav.Current.Destination, "Reset 后根为概览");
            True(!nav.CanGoBack, "Reset 清空历史");
        }

        /// <summary>T62：BusyGate 幂等置位，Changed 只在意值时触发。</summary>
        private static void CaseBusyGate()
        {
            var gate = new BusyGate();
            Equal(false, gate.IsBusy, "初始不忙");

            int changes = 0;
            gate.Changed += (s, e) => changes++;

            True(gate.SetBusy(true), "置忙返回 true");
            True(gate.IsBusy, "已忙");
            True(!gate.SetBusy(true), "重复置忙返回 false");
            True(changes == 1, "Changed 只触发一次");
            True(gate.SetBusy(false), "复位返回 true");
            True(changes == 2, "复位再触发一次");
        }

        private static string NewTempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "wpm-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
