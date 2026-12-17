using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using WingetManagerWpf.Core;
using WingetManagerWpf.Core.Json;
using WingetManagerWpf.Models;

namespace WingetManagerWpf.Services
{
    /// <summary>
    /// 清单生成：把勾选的软件包转成 winget 官方 import 格式，并生成「双击即恢复」的 bat
    /// 与「无法自动重装清单」txt。
    /// <para>
    /// 三种产物的编码**故意不同**（最容易被「统一成 UTF-8」的善意重构毁掉）：
    /// <list type="bullet">
    /// <item><c>apps.json</c>：UTF-8 **无 BOM** + 2 空格缩进 + 尾随换行；</item>
    /// <item><c>恢复-*.bat</c>：**GBK + CRLF**（cmd 代码页 936，UTF-8 会乱码）；</item>
    /// <item><c>无法自动重装清单-*.txt</c>：**UTF-8 带 BOM + CRLF**
    /// （Windows 记事本双击打开中文不乱码）。</item>
    /// </list>
    /// </para>
    /// </summary>
    public static class ExportProfiles
    {
        /// <summary>winget import 的 profile schema 2.0 地址（官方常量，别改）。</summary>
        public const string SchemaUrl = "https://aka.ms/winget-packages.schema.2.0.json";

        /// <summary>
        /// 必须**最后导入**的包：Clash Verge（<c>ClashVergeRev.ClashVergeRev</c>）。
        /// <para>
        /// 两个约束都围绕同一个事实——它装好/升级后会接管系统代理：
        /// </para>
        /// <list type="bullet">
        /// <item><b>导入顺序</b>：<c>winget import</c> 严格按 JSON 数组顺序逐个安装，把它放前面
        /// 会让后续所有包的下载都走它的代理栈，代理没起来就全盘失败；</item>
        /// <item><b>升级排除</b>：恢复脚本第一步 <c>winget upgrade --all</c> 里必须跳过它，
        /// 否则升级过程中代理瞬断，后面的 <c>winget import</c> 一样挂（实现见
        /// <c>Templates/restore-bat.tmpl</c>：<c>winget upgrade</c> 没有 <c>--exclude</c>，
        /// 只能用阻断性包钉做临时排除）。</item>
        /// </list>
        /// </summary>
        public const string DeferredImportId = "ClashVergeRev.ClashVergeRev";

        /// <summary>日志级别标记（与 UI 的 LogTag 字符串对齐）。</summary>
        public const string LogInfo = "info";
        public const string LogDone = "done";
        public const string LogFail = "fail";
        public const string LogSkip = "skip";

        /// <summary>winget 的 import schema 要求 WinGetVersion 数字开头，故用正则提取。</summary>
        private static readonly Regex VersionRegex = new Regex(
            @"^v?(\d+(?:\.\d+){1,3}(?:[-+][0-9A-Za-z.\-]+)?)", RegexOptions.CultureInvariant);

        /// <summary>
        /// 三张嵌入模板的逻辑名（= 文件名，见 csproj 的 <c>LogicalName</c>）。
        /// 写成常量而不是散落的字符串字面量：名字同时也用作 <see cref="Templates.Fill"/>
        /// 的「模板名」参数，模板改名/摘错时错误消息能直接指出是哪一张。
        /// </summary>
        private const string TemplateRestoreBat = "restore-bat.tmpl";
        private const string TemplateUninstallable = "uninstallable.html.tmpl";
        private const string TemplateUninstallableEmpty = "uninstallable-empty.html.tmpl";

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>
        /// HTML 清单的样式与脚本不再写在 C# 里——整体搬到嵌入模板
        /// <c>Templates/uninstallable.html.tmpl</c>（样式内联在 <c>&lt;style&gt;</c>、
        /// 脚本内联在 <c>&lt;script&gt;</c>），改文案/样式直接编辑模板文件。
        /// 原设计约束不变：不引用任何外部字体/图片/脚本 —— 新装的系统往往还没联网；
        /// localStorage 等浏览器差异照旧由脚本内的 try/catch 兜底。
        /// </summary>
        /// <summary>把 winget 版本号规范成 import schema 能接受的形式；不匹配回落 "1.0.0"。</summary>
        public static string NormalizeWingetVersion(string raw)
        {
            string text = (raw ?? string.Empty).Trim();
            Match match = VersionRegex.Match(text);
            return match.Success ? match.Groups[1].Value : "1.0.0";
        }

        /// <summary>
        /// winget import schema 2.0 的 JSON 文本（UTF-8 无 BOM、2 空格缩进、键序固定：
        /// <c>$schema</c> → <c>CreationDate</c> → <c>Sources</c> → <c>WinGetVersion</c>）。
        /// <para>
        /// Sources 按源名的**字典序**排列：原版用 <c>sorted(dict.items())</c>，
        /// 而 <c>"msstore" &lt; "winget"</c>，所以 **msstore 在前**（不是 winget 在前，别按直觉改）。
        /// </para>
        /// Packages 只写 <c>PackageIdentifier</c>：写死 <c>Version</c> 会在该版本从源下架后
        /// 让 <c>--ignore-unavailable</c> 之外的情况直接失败（见架构文档 §5-1）。
        /// </summary>
        public static string BuildManifest(IEnumerable<Package> selected, string wingetVersion)
        {
            var bySource = new Dictionary<string, List<Package>>(StringComparer.Ordinal);
            if (selected != null)
            {
                foreach (Package package in selected)
                {
                    if (package == null || !package.Reinstallable)
                    {
                        continue;
                    }

                    string source = IsKnownSource(package.Source) ? package.Source : "winget";
                    List<Package> bucket;
                    if (!bySource.TryGetValue(source, out bucket))
                    {
                        bucket = new List<Package>();
                        bySource[source] = bucket;
                    }

                    bucket.Add(package);
                }
            }

            JsonValue root = JsonValue.NewObject();
            root.Set("$schema", JsonValue.From(SchemaUrl));
            // 毫秒精度 + 时区偏移，与原版 isoformat(timespec="milliseconds") 等价
            root.Set("CreationDate", JsonValue.From(DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", Inv)));

            var sourceNames = new List<string>(bySource.Keys);
            sourceNames.Sort(StringComparer.Ordinal);

            JsonValue sources = JsonValue.NewArray();
            for (int i = 0; i < sourceNames.Count; i++)
            {
                string sourceName = sourceNames[i];
                JsonValue entry = JsonValue.NewObject();

                JsonValue packages = JsonValue.NewArray();
                List<Package> items = OrderForImport(bySource[sourceName]);
                for (int p = 0; p < items.Count; p++)
                {
                    JsonValue item = JsonValue.NewObject();
                    item.Set("PackageIdentifier", JsonValue.From(items[p].PackageIdentifier));
                    packages.Add(item);
                }

                entry.Set("Packages", packages);
                entry.Set("SourceDetails", BuildSourceDetails(sourceName));
                sources.Add(entry);
            }

            root.Set("Sources", sources);
            root.Set("WinGetVersion", JsonValue.From(NormalizeWingetVersion(wingetVersion)));

            // 与 WriteJsonAtomic 一致：序列化后补一个尾随换行
            return JsonWriter.Serialize(root) + "\n";
        }

        /// <summary>
        /// 调整**单个 source 内**的导入顺序：<see cref="DeferredImportId"/> 挪到该组末尾。
        /// <para>
        /// 为什么只在组内挪：<c>winget import</c> 先按 <c>Sources</c> 的先后、再按每组
        /// <c>Packages</c> 的先后安装。跨组搬会让包落到 SourceDetails 不匹配的组里，
        /// 那是真的会装错源的。而 <c>"msstore" &lt; "winget"</c>（字典序），winget 组本来就在最后，
        /// 所以「组内末尾」等价于「整份清单最后导入」。
        /// </para>
        /// <para>
        /// 稳定分区：非目标包保持调用方给的相对顺序，不做二次排序（顺序本身没有语义，
        /// 但打乱会让产物 diff 变得难读）。
        /// </para>
        /// </summary>
        private static List<Package> OrderForImport(List<Package> items)
        {
            var ordered = new List<Package>(items.Count);
            var deferred = new List<Package>();

            for (int i = 0; i < items.Count; i++)
            {
                Package package = items[i];
                if (package != null
                    && string.Equals(package.PackageIdentifier ?? string.Empty, DeferredImportId,
                                     StringComparison.OrdinalIgnoreCase))
                {
                    deferred.Add(package);
                }
                else
                {
                    ordered.Add(package);
                }
            }

            ordered.AddRange(deferred);
            return ordered;
        }

        /// <summary>按来源统计可重装包（winget / msstore），用于导出后的提示。</summary>
        public static Models.SourceBreakdown SourceBreakdown(IEnumerable<Package> selected)
        {
            // 类型与方法是同名（方法名是架构文档定的），这里用 Models. 前缀避免「同名解析」歧义
            var breakdown = new Models.SourceBreakdown();
            if (selected == null)
            {
                return breakdown;
            }

            foreach (Package package in selected)
            {
                if (package == null || !package.Reinstallable)
                {
                    continue;
                }

                if (IsKnownSource(package.Source) && string.Equals(package.Source, "msstore", StringComparison.Ordinal))
                {
                    breakdown.MsStore++;
                }
                else
                {
                    breakdown.Winget++;
                }
            }

            return breakdown;
        }

        /// <summary>
        /// 生成「双击即恢复」的批处理，返回 **GBK 字节**（调用方直接写盘）。
        /// <para>
        /// 安全要点：清单名是用户可控的，直接拼进 cmd 会被 <c>&amp;</c>、<c>|</c>、
        /// <c>%VAR%</c> 解释成命令。这里只取 basename 防目录穿越，<c>%</c> 双写防变量展开。
        /// </para>
        /// GBK 编不进去（emoji 等）时抛 <see cref="BadRequestException"/>，文案与原版一致。
        /// </summary>
        public static byte[] BuildRestoreBat(string jsonFileName, int count, int msStoreCount)
        {
            string name = Path.GetFileName(jsonFileName ?? string.Empty);
            if (name.Length == 0)
            {
                name = "apps.json";
            }

            name = name.Replace("%", "%%");
            string text = RenderRestoreBat(name, count, msStoreCount);

            Encoding gbk;
            try
            {
                // 必须用 ExceptionFallback：默认的替换回退会把 emoji 静默改成 '?'，
                // 生成一个「看起来正常、实际跑不了」的脚本
                gbk = Encoding.GetEncoding(936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            }
            catch (Exception ex)
            {
                throw new BadRequestException("当前系统不支持 GBK(936) 编码：" + ex.Message, Strings.ExportGbkUnsupported);
            }

            try
            {
                return gbk.GetBytes(text);
            }
            catch (EncoderFallbackException)
            {
                // 只有文件名里含 emoji 之类 GBK 表示不了的字符才会走到这里
                throw new BadRequestException("清单文件名无法用 GBK 编码: " + name, Strings.ExportGbkUnsupported);
            }
        }

        /// <summary>
        /// 「无法自动重装清单」：**单文件 HTML**（调用方以 UTF-8 无 BOM 写盘，<c>meta charset</c> 声明编码）。
        /// 范围是**全部非可重装包**（不是勾选项）—— 勾选项里不可能有不可重装包。
        /// <para>
        /// 为什么不是 txt：这份东西的用途只有一个 —— 重装系统后照着它把软件一个个装回来。
        /// 纯文本能写的只有「名称 + 版本」，没法告诉用户「还剩几个没装」「哪些其实不用装」，
        /// 更不能一键跳到下载页。HTML 把这些都变成现成的：进度条、可勾选的待办、按用途分节、
        /// 每项一个「搜官网」按钮、以及打印样式（想手写勾也可以直接打印）。
        /// </para>
        /// <para>
        /// 三条硬约束：
        /// <list type="bullet">
        /// <item>**单文件、零外部资源**（CSS/JS 全内联、图标用字符）—— 重装后的新机器常常没网，
        /// 也不能指望它装了什么字体；</item>
        /// <item>**勾选状态存 localStorage**，随包 ID 记住，重复导出/重开页面都不会丢；
        /// 存不进去（file:// 下个别浏览器限制）也不报错，勾选照样当次可用；</item>
        /// <item>**所有用户数据必须转义**：软件名里出现 <c>&amp;</c>、<c>&lt;</c> 是常事，
        /// 不转义会把页面结构冲坏（见 <see cref="HtmlText"/>）。</item>
        /// </list>
        /// </para>
        /// </summary>
        public static string BuildUninstallableHtml(IEnumerable<Package> packages)
        {
            return BuildUninstallableHtml(packages, null);
        }

        /// <summary>
        /// 带「winget 清单」的版本：<paramref name="allPackages"/> 里可重装的那些用于判定重复识别
        /// —— 同一个软件在清单里已经能自动装回来，就不必再让用户手动装一次。
        /// </summary>
        public static string BuildUninstallableHtml(IEnumerable<Package> packages, IEnumerable<Package> allPackages)
        {
            return RenderUninstallableHtml(SplitUninstallable(packages, allPackages));
        }

        /// <summary>
        /// 生成「无法自动重装软件清单」的纯文本（UTF-8 带 BOM + CRLF，给 Windows 记事本双击看）。
        /// <para>
        /// 设计原则：**一项都不丢，只分区展示**。全部非可重装包（<c>!Reinstallable</c>）都会
        /// 出现在文件里；<see cref="SplitUninstallable"/> 的分类结果只用来决定「排在哪」：
        /// <list type="bullet">
        /// <item>第一区「建议手动安装」：<see cref="UninstallableSelection.Keep"/>，
        /// 连续编号，是重装时真正要照着装的；</item>
        /// <item>第二区「大概率不用手动装」：<see cref="UninstallableSelection.Hidden"/>，
        /// 按运行库 / 系统自带 / 驱动 / 清单已含 / 附属组件分小组，每组带一句原因说明。
        /// 它们只是被移到后面供核对，**不是被删掉**。</item>
        /// </list>
        /// </para>
        /// 包键（<c>ARP\...</c> / <c>msix\...</c> 系统内部路径）不写进文件 —— 对人无意义，
        /// 只会把清单撑乱（与 HTML 版一致）。
        /// </summary>
        public static string BuildUninstallableTxt(IEnumerable<Package> packages)
        {
            UninstallableSelection selection = SplitUninstallable(packages, packages);
            List<Package> keep = selection.Keep;
            keep.Sort(CompareUninstallable);

            string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm", Inv);
            int totalCount = keep.Count + selection.Hidden.Count;

            var sb = new StringBuilder(8 * 1024);
            sb.Append("无法自动重装软件清单\r\n");
            sb.Append("导出时间：").Append(stamp).Append("\r\n");
            sb.Append("共 ").Append(totalCount.ToString(Inv)).Append(" 项：建议手动安装 ")
              .Append(keep.Count.ToString(Inv)).Append(" 项 · 大概率不用手动装 ")
              .Append(selection.Hidden.Count.ToString(Inv)).Append(" 项\r\n");
            sb.Append("以下软件在 winget / msstore 源中没有可用安装记录（未做任何筛选，全部列出）。\r\n");

            // ── 第一区：建议手动安装 ──
            sb.Append("\r\n");
            sb.Append("════════════════════════════════════════\r\n");
            sb.Append("【建议手动安装】").Append(keep.Count.ToString(Inv)).Append(" 项\r\n");
            sb.Append("════════════════════════════════════════\r\n");

            int index = 0;
            if (keep.Count == 0)
            {
                sb.Append("（没有建议手动安装的项）\r\n");
            }

            for (int i = 0; i < keep.Count; i++)
            {
                index++;
                sb.Append(index.ToString(Inv)).Append(". ");
                AppendTxtItem(sb, keep[i], true);
                sb.Append("\r\n");
            }

            // ── 第二区：大概率不用手动装（按原因分小组，只排序不删除） ──
            if (selection.Hidden.Count > 0)
            {
                sb.Append("\r\n");
                sb.Append("════════════════════════════════════════\r\n");
                sb.Append("【大概率不用手动装】").Append(selection.Hidden.Count.ToString(Inv)).Append(" 项");
                string summary = DescribeReasons(selection, true);
                if (summary.Length > 0)
                {
                    sb.Append("：").Append(summary);
                }
                sb.Append("\r\n");
                sb.Append("这些项通常不需要单独安装，列出来仅供核对、防止误判；确认确实需要再装。\r\n");
                sb.Append("════════════════════════════════════════\r\n");

                ExcludeReason[] order =
                {
                    ExcludeReason.Dependency, ExcludeReason.Builtin, ExcludeReason.Driver,
                    ExcludeReason.Duplicate, ExcludeReason.Satellite
                };

                for (int r = 0; r < order.Length; r++)
                {
                    ExcludeReason reason = order[r];
                    int count = selection.CountOf(reason);
                    if (count == 0)
                    {
                        continue;
                    }

                    sb.Append("\r\n── ").Append(ReasonText(reason)).Append("（").Append(count.ToString(Inv))
                      .Append(" 项：").Append(ReasonHint(reason)).Append("）──\r\n");

                    for (int i = 0; i < selection.Hidden.Count; i++)
                    {
                        if (selection.Hidden[i].Reason != reason)
                        {
                            continue;
                        }

                        index++;
                        sb.Append(index.ToString(Inv)).Append(". ");
                        AppendTxtItem(sb, selection.Hidden[i].Package, false);
                        sb.Append("\r\n");
                    }
                }
            }

            return sb.ToString();
        }

        /// <summary>TXT 的一行条目：名称 [+ 版本] [+ 类型标签]（仅「建议手动安装」区带标签）。</summary>
        private static void AppendTxtItem(StringBuilder sb, Package package, bool withTag)
        {
            sb.Append(DisplayName(package));
            if (!string.IsNullOrEmpty(package.Version))
            {
                sb.Append("  v").Append(package.Version);
            }

            if (withTag)
            {
                string tag = UninstallableTag(package);
                if (!string.IsNullOrEmpty(tag))
                {
                    sb.Append("  [").Append(tag).Append("]");
                }
            }
        }

        /// <summary>
        /// 页面渲染本体。与 <see cref="SplitUninstallable"/> 分开，是为了让 <see cref="WriteAll"/>
        /// 一次拆分就同时拿到「页面」和「正文条数」，不必为了报数把排除规则再跑一遍。
        /// </summary>
        private static string RenderUninstallableHtml(UninstallableSelection selection)
        {
            List<Package> apps = selection.Keep;
            apps.Sort(CompareUninstallable);

            int total = apps.Count;
            string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm", Inv);

            if (total == 0)
            {
                // 空清单走独立模板：空页没有统计卡/导航/脚本，页面本来就没什么可交互的。
                // 但「全被过滤掉」和「本来就没有」是两件事，页面上要说清是哪一种 ——
                // 否则一台只有运行库的机器会看到「全部都能自动重装」，那是假话。
                string note = selection.Hidden.Count == 0
                    ? string.Empty
                    : "其中 " + selection.Hidden.Count.ToString(Inv) + " 项无法自动重装，但都属于"
                      + DescribeReasons(selection, false) + "，已自动隐藏。";
                return Templates.Fill(
                    Templates.Get(TemplateUninstallableEmpty),
                    TemplateUninstallableEmpty,
                    new Dictionary<string, string>
                    {
                        { "STAMP", HtmlText(stamp) },
                        { "HIDDEN_NOTE", HtmlText(note) }
                    });
            }

            // 同名多条 = 同一软件的不同架构包（x64 / x86 是两个独立安装单位，
            // 32 位程序要 x86 runtime，两个都装才算装好）。但它们在页面上名字与版本
            // 一字不差，用户只会觉得「怎么重复了两遍」，不知道该勾一个还是两个。
            // 只给重名项标架构：全标会让其余项多出一层没有信息量的后缀。
            var nameHits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            CountNames(apps, nameHits);
            var duplicated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, int> pair in nameHits)
            {
                if (pair.Value > 1)
                {
                    duplicated.Add(pair.Key);
                }
            }

            var sections = new StringBuilder(8 * 1024);
            AppendHtmlSection(sections, "需要手动重装", apps,
                "标「无独立安装包」的，装的时候直接写进了系统，没有安装包可留 —— 到对应软件官网下最新版重装即可。",
                duplicated);

            return Templates.Fill(
                Templates.Get(TemplateUninstallable),
                TemplateUninstallable,
                new Dictionary<string, string>
                {
                    { "TOTAL", total.ToString(Inv) },
                    { "STAMP", HtmlText(stamp) },
                    { "SECTIONS", sections.ToString() },
                    { "EXCLUDED", BuildExcludedBlock(selection) }
                });
        }

        /// <summary>
        /// 写一节：标题（带计数）→ 一句说明 → 条目列表。空节整节省略。
        /// <paramref name="duplicated"/> 里的名字会在末尾追加架构标记（见 <see cref="ArchOf"/>）。
        /// </summary>
        private static void AppendHtmlSection(StringBuilder sb, string title, List<Package> items, string hint, HashSet<string> duplicated)
        {
            if (items.Count == 0)
            {
                return;
            }

            sb.Append("<section>\r\n<h2>").Append(HtmlText(title)).Append(" <em>")
              .Append(items.Count.ToString(Inv)).Append("</em></h2>\r\n");
            if (!string.IsNullOrEmpty(hint))
            {
                sb.Append("<p class=\"hint\">").Append(HtmlText(hint)).Append("</p>\r\n");
            }

            sb.Append("<ul>\r\n");

            for (int i = 0; i < items.Count; i++)
            {
                Package package = items[i];
                string name = DisplayName(package);
                string tag = UninstallableTag(package);
                string note = ExplainUninstallableNote(package);

                // data-name 用于搜索：只放名称与版本。包 ID 是内部路径（ARP\.../msix\...），
                // 写进来对搜索没帮助，反而会把几十个字符的路径塞进页面；它只留在 data-key 里当存储键。
                string haystack = (name + " " + (package.Version ?? string.Empty)).ToLowerInvariant();

                sb.Append("<li class=\"item\" data-name=\"").Append(HtmlText(haystack)).Append("\">\r\n");
                sb.Append("  <input type=\"checkbox\" data-key=\"").Append(HtmlText(package.Key)).Append("\" aria-label=\"")
                  .Append(HtmlText(name)).Append("\">\r\n");
                sb.Append("  <div class=\"body\">\r\n    <span class=\"nm\">").Append(HtmlText(name)).Append("</span>");

                // 只有重名项才标架构；title 里把「为什么要区分」一次说清
                string arch = duplicated != null && duplicated.Contains(name) ? ArchOf(package) : null;
                if (!string.IsNullOrEmpty(arch))
                {
                    sb.Append("<span class=\"arch\" title=\"同名的 ").Append(HtmlText(arch))
                      .Append(" 与其它架构是两个独立包，都要装\">").Append(HtmlText(arch)).Append("</span>");
                }

                if (!string.IsNullOrEmpty(package.Version))
                {
                    sb.Append("<span class=\"ver\">v").Append(HtmlText(package.Version)).Append("</span>");
                }

                if (!string.IsNullOrEmpty(tag))
                {
                    sb.Append("<span class=\"tag").Append(tag == "无独立安装包" ? string.Empty : " warn")
                      .Append("\">").Append(HtmlText(tag)).Append("</span>");
                }

                sb.Append("\r\n");
                if (!string.IsNullOrEmpty(note))
                {
                    sb.Append("    <p class=\"note\">").Append(HtmlText(note)).Append("</p>\r\n");
                }

                // 搜官网：用必应而不是 Google —— 国内可直连，且「软件名 + 官网」的命中率足够高
                sb.Append("  </div>\r\n  <a class=\"go\" target=\"_blank\" rel=\"noopener noreferrer\" href=\"")
                  .Append(HtmlText("https://www.bing.com/search?q=" +
                                   Uri.EscapeDataString(name + " 官网 下载")))
                  .Append("\">搜官网</a>\r\n");
                sb.Append("</li>\r\n");
            }

            sb.Append("</ul>\r\n</section>\r\n");
        }

        /// <summary>按显示名累计出现次数，供「重名才标架构」判定。</summary>
        private static void CountNames(List<Package> items, Dictionary<string, int> hits)
        {
            for (int i = 0; i < items.Count; i++)
            {
                string name = DisplayName(items[i]);
                int seen;
                hits.TryGetValue(name, out seen);
                hits[name] = seen + 1;
            }
        }

        /// <summary>条目显示名：优先 <c>Name</c>，没有则退回包标识（极少数 ARP 项缺名称）。</summary>
        private static string DisplayName(Package package)
        {
            return string.IsNullOrEmpty(package.Name)
                ? package.PackageIdentifier ?? string.Empty
                : package.Name;
        }

        /// <summary>
        /// 从包键推断架构，覆盖两种键格式：
        /// <c>arp\machine\x64\{GUID}</c> 用反斜杠分段，<c>msix\family_ver_x64__publisher</c> 用双下划线。
        /// 只认这两个位置，免得误伤名字里恰好含 "x64" 的包。
        /// 取不到（neutral 包、或格式未识别）返回 <c>null</c>，调用方据此不标。
        /// </summary>
        private static string ArchOf(Package package)
        {
            string key = package.Key ?? string.Empty;
            if (key.IndexOf("_x64__", StringComparison.OrdinalIgnoreCase) >= 0
                || key.IndexOf(@"\x64\", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "x64";
            }

            if (key.IndexOf("_x86__", StringComparison.OrdinalIgnoreCase) >= 0
                || key.IndexOf(@"\x86\", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "x86";
            }

            return null;
        }

        /// <summary>
        /// 短标签（一眼看出这条为什么装不上），返回 <c>null</c> 表示不标。
        /// 与 <see cref="ExplainUninstallableNote"/> 的分工：标签只回答「哪一类」，
        /// 说明只回答「那我该怎么办」；默认情况（注册表登记）用标签就够了，不再多写一行。
        /// </summary>
        private static string UninstallableTag(Package package)
        {
            switch (package.IdKind)
            {
                case IdKind.Msix:
                    return "商店应用";

                case IdKind.Registry:
                    return "无独立安装包";

                default:
                    return "源不可用";
            }
        }

        /// <summary>
        /// 该项的补充说明，**只写与标签之外还需要解释的部分**，返回 <c>null</c> 表示不用写。
        /// <para>
        /// 绝大多数不可重装包都是「装的时候直接写进系统注册表、根本没有独立安装包」，
        /// 这件事在节说明里讲一次就够 —— 每项再重复一遍，12 项就有 11 行完全相同的文字，
        /// 反而把真正需要留意的那几项（商店应用、源下架）淹掉了。
        /// </para>
        /// <para>
        /// 包 ID 只在 <see cref="IdKind.Winget"/> 时给出：那种条目本来就是 winget 包，
        /// 源下架后按 ID 去 winget 仓库还能查到官方下载页；而 <c>ARP\...</c>/<c>msix\...</c>
        /// 是系统内部路径，几十个字符长且对人毫无意义，写上去只会把清单撑乱。
        /// </para>
        /// </summary>
        private static string ExplainUninstallableNote(Package package)
        {
            switch (package.IdKind)
            {
                case IdKind.Msix:
                    return "到「Microsoft Store → 库」里重新获取";

                case IdKind.Registry:
                    // 默认情况，节说明已覆盖，不再逐项重复
                    return null;

                default:
                    if (string.IsNullOrEmpty(package.PackageIdentifier))
                    {
                        return null;
                    }

                    return "可按 ID 搜官方下载页：" + package.PackageIdentifier;
            }
        }

        /// <summary>
        /// HTML 文本/属性转义。<c>&amp;</c> 必须第一个换（否则会把后面换出来的实体再转一遍），
        /// 单引号也要转 —— 属性值用双引号包着，但历史经验是漏一个就够坏一次页面。
        /// </summary>
        private static string HtmlText(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return string.Empty;
            }

            return raw.Replace("&", "&amp;")
                      .Replace("<", "&lt;")
                      .Replace(">", "&gt;")
                      .Replace("\"", "&quot;")
                      .Replace("'", "&#39;");
        }

        /// <summary>
        /// 三产物落盘：apps.json → 恢复-&lt;stem&gt;.bat → 无法自动重装清单-&lt;stem&gt;.txt。
        /// <para>
        /// 失败策略：清单（json）失败向上抛（那是主产物，掩盖它等于骗用户「已经导出了」）；
        /// bat / txt 失败**不中断**（少一个辅助文件也比整次导出白做要好），但**绝不静默** ——
        /// <list type="bullet">
        /// <item>bat 失败：<see cref="ExportResult.RestoreScriptMissing"/> = true
        /// + 往 <see cref="ExportResult.Warnings"/> 加一条（调用方据此不再提示「双击 bat 一键恢复」）；</item>
        /// <item>txt 失败：只加 warning，不算 missing（清单与 bat 都还在，只是待装清单没了）；</item>
        /// <item>两条路径都照旧写日志，日志与界面提示同源。</item>
        /// </list>
        /// </para>
        /// <paramref name="log"/> 回调签名 <c>(level, text)</c>，level 取
        /// <see cref="LogInfo"/>/<see cref="LogFail"/>/<see cref="LogDone"/>/<see cref="LogSkip"/>。
        /// 标题行与文件清单由调用方（导出对话框）负责打，这里只报失败。
        /// </summary>
        public static ExportResult WriteAll(string destJsonPath, IList<Package> selected, IList<Package> allPackages,
                                            string wingetVersion, Action<string, string> log)
        {
            if (string.IsNullOrEmpty(destJsonPath))
            {
                throw new BadRequestException("导出路径为空。");
            }

            var selectedList = selected == null ? new List<Package>() : new List<Package>(selected);
            var all = allPackages == null ? new List<Package>() : new List<Package>(allPackages);

            var result = new ExportResult();
            result.JsonPath = destJsonPath;
            result.PackageCount = selectedList.Count;
            result.Breakdown = SourceBreakdown(selectedList);

            // 目标目录不存在就先建（默认导出目录在 DefaultExportPath 里已建过；
            // 这里兜底「更改」里手输了一个还不存在的目录的情况）。已存在时是空操作。
            string destDirectory = Path.GetDirectoryName(Path.GetFullPath(destJsonPath));
            if (!string.IsNullOrEmpty(destDirectory))
            {
                Directory.CreateDirectory(destDirectory);

                // 顺手收拾上次崩溃留下的原子写临时文件（*.tmp，超过 24h 的）。
                // 为什么必须在这里做：AtomicFile 的临时文件建在**目标所在目录**，而目标是
                // 用户「更改…」里手选的，启动时根本枚举不到（那时还不知道用户要导到哪里），
                // 所以导出这一刻是唯一能收的位置。
                // 放在「建完目录、写任何产物之前」：先清干净再落盘，产出的文件列表里不会混进垃圾。
                int cleaned = AtomicFile.CleanStaleTemp(destDirectory);
                if (cleaned > 0)
                {
                    Report(log, LogInfo, "已清理导出目录里 " + cleaned.ToString(Inv)
                                         + " 个上次未写完的临时文件。");
                }
            }

            // 1) apps.json（主产物：失败必须让用户知道）
            string manifest = BuildManifest(selectedList, wingetVersion);
            AtomicFile.WriteTextAtomic(destJsonPath, manifest, AtomicFile.Utf8NoBom);
            result.Files.Add(destJsonPath);

            string stem = Path.GetFileNameWithoutExtension(destJsonPath);
            string directory = Path.GetDirectoryName(Path.GetFullPath(destJsonPath));
            if (string.IsNullOrEmpty(directory))
            {
                directory = ".";
            }

            // 2) 恢复脚本（GBK + CRLF）
            try
            {
                byte[] batBytes = BuildRestoreBat(destJsonPath, result.Breakdown.Total, result.Breakdown.MsStore);
                string batPath = Path.Combine(directory, "恢复-" + stem + ".bat");
                AtomicFile.WriteAllBytesAtomic(batPath, batBytes);
                result.Files.Add(batPath);
            }
            catch (Exception ex)
            {
                // 三重反馈缺一不可：日志给排查、Warnings 给界面逐条展示、
                // RestoreScriptMissing 让调用方知道「不能再吹双击一键恢复」
                result.RestoreScriptMissing = true;
                Report(log, LogFail, Strings.LogRestoreScriptFailedPrefix + ex.Message);
                result.Warnings.Add(Strings.ExportRestoreScriptMissing + "：" + FailureReason(ex));
            }

            // 3) 无法自动重装清单（纯文本 TXT，UTF-8 带 BOM + CRLF；一项都没有时跳过）
            // 不筛选：all 里所有非可重装包全部列出（运行库 / 系统自带 / 驱动 / 清单已含 / 附属组件
            // 一概保留），用户要的是「winget 装不上的都有谁」的完整名单。
            int uninstallableCount = CountUninstallable(all);
            if (uninstallableCount > 0)
            {
                try
                {
                    string txt = BuildUninstallableTxt(all);
                    string txtPath = Path.Combine(directory, "无法自动重装清单-" + stem + ".txt");
                    AtomicFile.WriteTextAtomic(txtPath, txt, AtomicFile.Utf8Bom);
                    result.Files.Add(txtPath);
                    result.UninstallableCount = uninstallableCount;
                }
                catch (Exception ex)
                {
                    // txt 缺失不影响「一键恢复」，所以只提示不标记 missing ——
                    // 但要如实说清楚「这份待装清单没了」，别让用户以为是自己没找到
                    Report(log, LogFail, Strings.LogUninstallListFailedPrefix + ex.Message);
                    result.Warnings.Add(Strings.ExportUninstallListMissing + "：" + FailureReason(ex));
                }
            }

            return result;
        }

        /// <summary>
        /// 取「给人看的那一句」失败原因：<see cref="AppException.UserMessage"/> 优先
        /// （例如「文件名里有 emoji…，请改用中文后重试」这种可操作的提示），
        /// 其余异常退回 <see cref="Exception.Message"/>。
        /// </summary>
        private static string FailureReason(Exception ex)
        {
            var app = ex as AppException;
            if (app != null && !string.IsNullOrEmpty(app.UserMessage))
            {
                return app.UserMessage;
            }

            return ex == null ? string.Empty : (ex.Message ?? string.Empty);
        }

        /// <summary>
        /// <see cref="AppLogger"/> 版本的重载（架构文档 §3.3 的签名），内部转成 level 回调。
        /// </summary>
        public static ExportResult WriteAll(string destJsonPath, IList<Package> selected, IList<Package> allPackages,
                                            string wingetVersion, AppLogger logger)
        {
            Action<string, string> sink = null;
            if (logger != null)
            {
                sink = (level, text) =>
                {
                    if (string.Equals(level, LogFail, StringComparison.Ordinal))
                    {
                        logger.Error(text);
                    }
                    else if (string.Equals(level, LogSkip, StringComparison.Ordinal))
                    {
                        logger.Warn(text);
                    }
                    else
                    {
                        logger.Info(text);
                    }
                };
            }

            return WriteAll(destJsonPath, selected, allPackages, wingetVersion, sink);
        }

        private static void Report(Action<string, string> log, string level, string text)
        {
            if (log == null)
            {
                return;
            }

            try
            {
                log(level, text);
            }
            catch (Exception)
            {
                // 日志回调异常不能打断导出
            }
        }

        private static bool IsKnownSource(string source)
        {
            return string.Equals(source, "winget", StringComparison.Ordinal)
                   || string.Equals(source, "msstore", StringComparison.Ordinal);
        }

        private static JsonValue BuildSourceDetails(string sourceName)
        {
            JsonValue details = JsonValue.NewObject();
            if (string.Equals(sourceName, "msstore", StringComparison.Ordinal))
            {
                details.Set("Argument", JsonValue.From("https://storeedgefd.dsx.mp.microsoft.com/v9.0"));
                details.Set("Identifier", JsonValue.From("StoreEdgeFD"));
                details.Set("Name", JsonValue.From("msstore"));
                details.Set("Type", JsonValue.From("Microsoft.Rest"));
                return details;
            }

            details.Set("Argument", JsonValue.From("https://cdn.winget.microsoft.com/cache"));
            details.Set("Identifier", JsonValue.From("Microsoft.Winget.Source_8wekyb3d8bbwe"));
            details.Set("Name", JsonValue.From("winget"));
            details.Set("Type", JsonValue.From("Microsoft.PreIndexed.Package"));
            return details;
        }

        /// <summary>按成品清单名渲染批处理文本（name 已做 basename 与 % 转义）。</summary>
        /// <summary>
        /// 脚本骨架在嵌入模板 <c>Templates/restore-bat.tmpl</c>（改文案/命令直接编辑模板）。
        /// 四个占位符：<c>{{JSON_NAME}}</c>（已转义过 % 的清单名，出现两处）、
        /// <c>{{COUNT}}</c>、<c>{{MS_TIP}}</c>（msstore&gt;0 时整行提示，否则 echo. 占位）、
        /// <c>{{DEFERRED_ID}}</c>（必须最后导入 / 升级时排除的包 ID，出现多处，
        /// 值来自 <see cref="DeferredImportId"/>，模板里不要写死以免两处漂移）。
        /// 填充走 Core/Templates.Fill 的**单遍**替换，用户可控的清单名不会被二次扫描。
        /// </summary>
        private static string RenderRestoreBat(string name, int count, int msStoreCount)
        {
            string msTip = msStoreCount > 0
                ? "echo   其中 " + msStoreCount.ToString(Inv) + " 个来自微软商店 msstore，"
                  + "可能要求先登录商店账号"
                : "echo.";

            return Templates.Fill(Templates.Get(TemplateRestoreBat), TemplateRestoreBat,
                new Dictionary<string, string>
                {
                    { "JSON_NAME", name },
                    { "COUNT", count.ToString(Inv) },
                    { "MS_TIP", msTip },
                    { "DEFERRED_ID", DeferredImportId }
                });
        }

        // ── 自动排除：运行库 / 系统自带 / 驱动 / 清单已含 / 附加产物 ───────────
        //
        // 这份页面的用途是「重装系统后照着把软件装回来」，不是装机清单的全集。五类内容不该占位置：
        //   运行库   装软件时自己就带回来（缺了对应软件会提示找不到 DLL）；
        //   系统自带 随 Windows 回来，或从商店「库」里重新获取；
        //   驱动     由厂商工具 / Windows Update 补，照清单手装反而容易装错版本；
        //   清单已含 恢复脚本本来就会装，这里再列一遍等于让人装两遍；
        //   附加产物 主程序回来时自己就跟着回来，主程序也在清单里就不必单列。
        //
        // 判定原则：只排除「明显成立」的。少排一项的代价是多看一眼，误排一项的代价是重装后漏装，
        // 后者不可接受。所以关键词表刻意写窄（不写 "graphics" 这种会误伤绘图软件的词），
        // 重复识别也不做「厂商名相同就是同一个软件」的推断（否则任何含 Microsoft 的名字
        // 都会命中 Microsoft.Edge）。被排除的项并没有丢：页面里有个可展开的列表逐条标着原因。
        private static readonly string[] RuntimeHints =
        {
            "redistributable", "vcredist", "runtime", "framework package", ".net native",
            "handwriting", "directx", "运行库", "visual c++",
            // 火绒等安全软件装完留下的右键菜单扩展（HRContextMenu / *ContextMenu）：
            // 宿主软件回来时它自己就跟着回来，没有独立安装包。只按**显示名**匹配，
            // 所以像 PixPin（包键含 pixpincontextmenu 但显示名是 PixPin）这类正常应用不会命中。
            // 有意不收中文「右键菜单」：右键菜单管理/增强工具本身是正常软件，收进来会误杀。
            "hrcontextmenu", "contextmenu"
        };

        private static readonly string[] BuiltinHints =
        {
            "microsoft edge", "game bar", "windows package manager", "winget source",
            "windows 计算器", "windows 记事本", "windows 照片", "windows 画图",
            "截图工具", "snipping tool", "screensketch"
        };

        /// <summary>
        /// 随系统走的 msix 家族前缀。家族名（发布者 + 产品）稳定，显示名随系统语言变，
        /// 所以按包键前缀判：Windows 记事本/计算器、截图工具、App Installer 源包，
        /// 以及随系统更新的 WebP 编解码扩展（<c>microsoft.webpimageextension</c>）。
        /// <para>
        /// 必须**逐条列明产品前缀**，绝不能放宽到 <c>msix\microsoft.</c> —— 与
        /// <see cref="KnownNames"/> 厂商段是同一个教训：Office、Visual Studio 也是
        /// Microsoft 发布的，宽匹配会把真正要手装的软件一起藏掉。
        /// </para>
        /// </summary>
        private static readonly string[] BuiltinMsixPrefixes =
        {
            @"msix\microsoft.windows",
            @"msix\microsoft.winget.",
            @"msix\microsoft.screensketch",
            @"msix\microsoft.webpimageextension"
        };

        private static readonly string[] DriverHints =
        {
            "driver", "驱动", "realtek", "nvidia", "radeon", "amd software", "amd install manager",
            "amd chipset", "management engine", "chipset", "audio control",
            "graphics command center", "graphics driver"
        };

        /// <summary>
        /// 服务/助手类条目（Mozilla Maintenance Service、某软件的 Helper）自身没有独立产品名，
        /// 只有配上「厂商段」才有意义 —— 见 <see cref="KnownNames.Matches"/> 的弱匹配分支。
        /// </summary>
        private static readonly string[] SatelliteHints =
        {
            "service", "服务", "helper", "辅助", "update", "更新", "maintenance"
        };

        /// <summary>
        /// 一条「附加产物归主」规则：附加产物特征（精确）+ 主程序家族关键词。
        /// 两边同时命中才排除；宿主不在时保守保留，避免误杀孤立组件。
        /// </summary>
        private sealed class SatelliteHostRule
        {
            public SatelliteHostRule(string label, string[] satelliteFeatures, string[] hostFeatures)
            {
                Label = label;
                SatelliteFeatures = satelliteFeatures;
                HostFeatures = hostFeatures;
            }

            /// <summary>规则名，只用于注释/排查，不参与判定。</summary>
            public string Label { get; private set; }

            /// <summary>附加产物的精确特征（显示名或包键里的一段）。</summary>
            public string[] SatelliteFeatures { get; private set; }

            /// <summary>主程序家族关键词（显示在名字或包键里即算宿主）。</summary>
            public string[] HostFeatures { get; private set; }
        }

        /// <summary>
        /// 附加产物 → 主程序家族的显式规则表。
        /// <para>
        /// **必须与 <c>tools/rebuild_uninstallable_html.py</c> 顶部的
        /// <c>SATELLITE_HOST_RULES</c> 逐条一致**（两边都要同步，脚本的
        /// <c>--check</c> 会程序化比对）。只收逐条列明的产品特征：
        /// 附加产物特征绝不用裸 <c>office</c> / <c>vs</c> 这种宽词，否则主程序自己也会被判附加产物。
        /// </para>
        /// </summary>
        private static readonly SatelliteHostRule[] SatelliteHostRules =
        {
            // Office 家族：主程序是 Microsoft 365 企业应用版（键含 o365proplusretail），
            // 以下三项是它带回来、不必单列的附加产物：
            //   Microsoft.Office.ActionsServer        → 特征 microsoft.office.actionsserver
            //   OfficePushNotificationsUtility        → 特征 officepushnotification（含复数 s 也能命中）
            //   Local AI Manager for Microsoft 365    → 特征 aimgr（键 msix\aimgr_... 独有）
            // 宿主侧不用裸 office：仅名字含 office 的无关模板库不能充当宿主（§19.2）。
            new SatelliteHostRule("Office 附加产物",
                new[] { "microsoft.office.actionsserver", "officepushnotification", "aimgr" },
                new[] { "o365proplusretail", "microsoft 365" }),

            // Visual Studio 家族：主程序是 VS 生成工具 2022（键含 37f690cd）或 VS Installer，
            // 以下是随它回来的编辑器字体包；特征只写 vs_coreeditorfonts，不用裸的 vs。
            // 宿主侧同样不放宽到裸 vs：名字里带 vs 的无关包不是宿主（§19.2 拿不准就不排）。
            new SatelliteHostRule("Visual Studio 附加产物",
                new[] { "vs_coreeditorfonts" },
                new[] { "visual studio", "37f690cd" })
        };

        /// <summary>标识符里这些段没有识别价值（.EXE 是渠道后缀、Universal 是发行形态），不进匹配集合。</summary>
        private static readonly string[] GenericIdSegments =
        {
            "universal", "stable", "exe", "cli", "app", "beta", "community", "desktop",
            "client", "plus", "preview", "nightly"
        };

        /// <summary>
        /// 别名 → 规范名，**只用于 Duplicate 判定**。
        /// <para>
        /// 微信的共享目标 MSIX 家族叫 <c>Weixin</c> / <c>weixinshare</c>，清单里叫
        /// <c>WeChat</c> —— 拼音与英文没有任何共同 token，<see cref="NormalizeName"/>
        /// 之后也命中不了。这里只收**逐条列明**的别名，不做拼音/模糊推断：否则读音相近的
        /// 无关软件也可能被判成「清单已含」，那等于误杀（重装后漏装）。
        /// key / value 都必须是 <see cref="NormalizeName"/> 之后的形式（汉字算字母，会保留）。
        /// </para>
        /// <para>
        /// 夸克网盘同理：注册表显示名是中文「夸克网盘」，winget 清单里是
        /// <c>Alibaba.QuarkCloudDrive</c>，两者没有任何共同 token。注意整标识符归一化后是
        /// <c>alibabaquarkclouddrive</c>（点号被去掉、两段直接拼接），所以规范 key 取这个值；
        /// 中文名与末段 <c>QuarkCloudDrive</c> 都显式映射到它，保证整标识符与显示名落到同一个 key。
        /// </para>
        /// </summary>
        private static readonly Dictionary<string, string> NameAliases =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "weixin", "wechat" },
                { "weixinshare", "wechat" },
                { "wechat", "wechat" },
                { "微信", "wechat" },
                // 夸克网盘 = Alibaba.QuarkCloudDrive（显式条目，不做模糊推断）：
                // NormalizeName("夸克网盘") = "夸克网盘" → "alibabaquarkclouddrive"；
                // NormalizeName("Alibaba.QuarkCloudDrive") = "alibabaquarkclouddrive"（点号去掉），
                // 两者归一后完全相同 → Matches 命中 → Duplicate（清单已含）。
                { "夸克网盘", "alibabaquarkclouddrive" },
                { "quarkclouddrive", "alibabaquarkclouddrive" }
            };

        private static string CanonicalName(string normalized)
        {
            if (string.IsNullOrEmpty(normalized))
            {
                return string.Empty;
            }

            string canonical;
            return NameAliases.TryGetValue(normalized, out canonical) ? canonical : normalized;
        }

        /// <summary>统计非可重装包数量（TXT 清单的条数，不做任何筛选）。</summary>
        private static int CountUninstallable(IEnumerable<Package> packages)
        {
            int count = 0;
            if (packages != null)
            {
                foreach (Package package in packages)
                {
                    if (package != null && !package.Reinstallable)
                    {
                        count++;
                    }
                }
            }
            return count;
        }

        /// <summary>
        /// 把非可重装包拆成「该列在页面上的」与「自动排除的（带原因）」。
        /// <paramref name="allPackages"/> 传本次扫描的全部包：其中可重装的那些用来判定重复识别，
        /// 全部包（含不可重装的主程序）还提供「附加产物归主」的宿主验证。
        /// </summary>
        public static UninstallableSelection SplitUninstallable(IEnumerable<Package> packages, IEnumerable<Package> allPackages)
        {
            var selection = new UninstallableSelection();
            var known = new KnownNames();
            var all = new List<Package>();
            if (allPackages != null)
            {
                foreach (Package package in allPackages)
                {
                    all.Add(package);
                    known.Add(package);
                }
            }

            if (packages == null)
            {
                return selection;
            }

            foreach (Package package in packages)
            {
                if (package == null || package.Reinstallable)
                {
                    continue;
                }

                ExcludeReason reason = Classify(package, known, all);
                if (reason == ExcludeReason.None)
                {
                    selection.Keep.Add(package);
                }
                else
                {
                    selection.Hidden.Add(new ExcludedPackage(package, reason));
                }
            }

            selection.Hidden.Sort(CompareExcluded);
            return selection;
        }

        private static ExcludeReason Classify(Package package, KnownNames known, IEnumerable<Package> allPackages)
        {
            string name = DisplayName(package);

            // 顺序即优先级：一个包同时像运行库又像系统组件时，报「运行库」更贴近用户的理解
            if (package.IsDependency || HitKeyword(name, RuntimeHints) != null)
            {
                return ExcludeReason.Dependency;
            }

            if (IsBuiltinFamily(package) || HitKeyword(name, BuiltinHints) != null)
            {
                return ExcludeReason.Builtin;
            }

            if (HitKeyword(name, DriverHints) != null)
            {
                return ExcludeReason.Driver;
            }

            if (known.Matches(name))
            {
                return ExcludeReason.Duplicate;
            }

            // 放在 Duplicate 之后：已在可重装清单里的附加产物（LocalSend Helper 等）
            // 仍报「清单已含」，不被新规则改写归类。
            if (IsSatelliteOfHost(package, allPackages))
            {
                return ExcludeReason.Satellite;
            }

            return ExcludeReason.None;
        }

        /// <summary>
        /// 「附加产物归主」判定：包 X 命中某条规则的**精确特征**，且同批里存在**另一个**包 Y
        /// 命中同一规则的主程序家族关键词（按包键区分，排除 X 自己）时才成立；Y 自身命中
        /// 任一附加产物特征时也不能当宿主（禁止孤立组件互相当宿主）。
        /// <para>
        /// 宿主不存在就保守返回 false —— 孤立组件宁可多留一行，也不能误杀成「随主程序回来」，
        /// 否则用户重装后会漏装。规则表见 <see cref="SatelliteHostRules"/>。
        /// </para>
        /// </summary>
        private static bool IsSatelliteOfHost(Package package, IEnumerable<Package> allPackages)
        {
            if (package == null || allPackages == null)
            {
                return false;
            }

            string selfHay = PackageHaystack(package);
            if (selfHay.Length == 0)
            {
                return false;
            }

            string selfKey = package.Key ?? string.Empty;
            for (int r = 0; r < SatelliteHostRules.Length; r++)
            {
                SatelliteHostRule rule = SatelliteHostRules[r];
                if (HitKeyword(selfHay, rule.SatelliteFeatures) == null)
                {
                    continue;
                }

                foreach (Package candidate in allPackages)
                {
                    if (candidate == null)
                    {
                        continue;
                    }

                    string candidateKey = candidate.Key ?? string.Empty;
                    if (selfKey.Length > 0 && string.Equals(candidateKey, selfKey, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string candidateHay = PackageHaystack(candidate);
                    // 附加产物不能给另一个附加产物当宿主：否则删掉真实主程序后，
                    // 几个孤立组件会互相当宿主继续被藏掉（重装时漏装）。
                    if (HasAnySatelliteFeature(candidateHay))
                    {
                        continue;
                    }

                    if (HitKeyword(candidateHay, rule.HostFeatures) != null)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>是否命中任一条规则的附加产物特征（用于禁止附加产物互相当宿主）。</summary>
        private static bool HasAnySatelliteFeature(string haystack)
        {
            for (int r = 0; r < SatelliteHostRules.Length; r++)
            {
                if (HitKeyword(haystack, SatelliteHostRules[r].SatelliteFeatures) != null)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>附加产物判定的匹配面：显示名 + 包键（内部路径），统一小写。</summary>
        private static string PackageHaystack(Package package)
        {
            if (package == null)
            {
                return string.Empty;
            }

            return (DisplayName(package) + " " + (package.Key ?? string.Empty)).ToLowerInvariant();
        }

        /// <summary>
        /// 家族前缀命中即判「系统自带」，具体前缀表见 <see cref="BuiltinMsixPrefixes"/>。
        /// </summary>
        private static bool IsBuiltinFamily(Package package)
        {
            string key = package.Key ?? string.Empty;
            for (int i = 0; i < BuiltinMsixPrefixes.Length; i++)
            {
                if (key.StartsWith(BuiltinMsixPrefixes[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string HitKeyword(string name, string[] hints)
        {
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            string low = name.ToLowerInvariant();
            for (int i = 0; i < hints.Length; i++)
            {
                if (low.IndexOf(hints[i], StringComparison.Ordinal) >= 0)
                {
                    return hints[i];
                }
            }

            return null;
        }

        /// <summary>只保留字母与数字并转小写：全角/半角、空格、点号、括号的差异不该影响「是不是同一个软件」。</summary>
        private static string NormalizeName(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsLetterOrDigit(c))
                {
                    sb.Append(char.ToLowerInvariant(c));
                }
            }

            return sb.ToString();
        }

        private static int CompareExcluded(ExcludedPackage left, ExcludedPackage right)
        {
            int byReason = ((int)left.Reason).CompareTo((int)right.Reason);
            if (byReason != 0)
            {
                return byReason;
            }

            return CompareUninstallable(left.Package, right.Package);
        }

        /// <summary>「运行库 9 · 系统自带 7」这种带计数的原因串（只列非零项）。</summary>
        public static string DescribeReasons(UninstallableSelection selection, bool withCounts)
        {
            var parts = new List<string>(5);
            ExcludeReason[] order =
            {
                ExcludeReason.Dependency, ExcludeReason.Builtin, ExcludeReason.Driver,
                ExcludeReason.Duplicate, ExcludeReason.Satellite
            };
            for (int i = 0; i < order.Length; i++)
            {
                int count = selection.CountOf(order[i]);
                if (count == 0)
                {
                    continue;
                }

                parts.Add(withCounts
                    ? ReasonText(order[i]) + " " + count.ToString(Inv)
                    : ReasonText(order[i]));
            }

            return string.Join(withCounts ? " · " : "、", parts.ToArray());
        }

        /// <summary>被排除项的展示文本（页面上的分类标签、空清单提示都取自这里，保证只有一处口径）。</summary>
        public static string ReasonText(ExcludeReason reason)
        {
            switch (reason)
            {
                case ExcludeReason.Dependency:
                    return "运行库";
                case ExcludeReason.Builtin:
                    return "系统自带";
                case ExcludeReason.Driver:
                    return "驱动";
                case ExcludeReason.Duplicate:
                    return "清单已含";
                case ExcludeReason.Satellite:
                    return "附属组件";
                default:
                    return string.Empty;
            }
        }

        /// <summary>原因的一句话解释（TXT 清单分组标题里给用户看，回答「为什么这项大概率不用装」）。</summary>
        private static string ReasonHint(ExcludeReason reason)
        {
            switch (reason)
            {
                case ExcludeReason.Dependency:
                    return "装软件时一般会自动带回来";
                case ExcludeReason.Builtin:
                    return "随 Windows 自带，或可在微软商店「库」里重新获取";
                case ExcludeReason.Driver:
                    return "交给厂商工具或 Windows Update 补更稳妥";
                case ExcludeReason.Duplicate:
                    return "恢复脚本 / apps.json 已经包含，会自动装回来";
                case ExcludeReason.Satellite:
                    return "主程序装好后通常会一并装好";
                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// 被排除项的折叠块。**不静默丢弃**：条数、分类计数、每条的名字与原因都还在页面上，
        /// 用户觉得「这项不该被藏」时能一眼找到，也能据此反馈规则误判。
        /// </summary>
        private static string BuildExcludedBlock(UninstallableSelection selection)
        {
            if (selection.Hidden.Count == 0)
            {
                return string.Empty;
            }

            var sb = new StringBuilder(2 * 1024);
            sb.Append("<details class=\"excluded\">\r\n<summary>已自动隐藏 ")
              .Append(selection.Hidden.Count.ToString(Inv)).Append(" 项（")
              .Append(DescribeReasons(selection, true)).Append("），点击展开</summary>\r\n<ul>\r\n");

            for (int i = 0; i < selection.Hidden.Count; i++)
            {
                ExcludedPackage item = selection.Hidden[i];
                sb.Append("<li><span class=\"ex-nm\">").Append(HtmlText(DisplayName(item.Package)))
                  .Append("</span><span class=\"tag\">").Append(ReasonText(item.Reason))
                  .Append("</span></li>\r\n");
            }

            sb.Append("</ul>\r\n</details>");
            return sb.ToString();
        }

        /// <summary>
        /// 已知软件名索引（来自本次扫描里**可重装**的那些包）。
        /// <para>
        /// 强集合放「名字、整个标识符、标识符里除厂商段以外的各段」；
        /// 厂商段（第一段：Microsoft / Google / Thunder）只进弱集合，且必须配上服务类词才生效 ——
        /// 否则任何含 "Microsoft" 的名字都会被判成「清单已含」，把 Office、Visual Studio
        /// 这类真正要手装的软件全藏掉（这条在真实数据上验证过，是必须的分界）。
        /// </para>
        /// <para>
        /// 名字/标识符/各段与探针都先过 <see cref="CanonicalName"/> 别名归一：
        /// 只认 <see cref="NameAliases"/> 里明列的条目（weixin → wechat 等），
        /// 不按拼音猜测，保持与「厂商段弱匹配」同等的保守边界。
        /// </para>
        /// </summary>
        private sealed class KnownNames
        {
            private readonly HashSet<string> _strong = new HashSet<string>(StringComparer.Ordinal);
            private readonly HashSet<string> _vendors = new HashSet<string>(StringComparer.Ordinal);

            public void Add(Package package)
            {
                if (package == null || !package.Reinstallable)
                {
                    return;
                }

                // 别名归一化只在 Duplicate 判定里生效：Weixin ↔ WeChat、夸克网盘 ↔
                // Alibaba.QuarkCloudDrive 这类中英文别名先落到同一个规范名，再进强集合与探针。
                string name = CanonicalName(NormalizeName(package.Name));
                if (name.Length >= 4)
                {
                    _strong.Add(name);
                }

                string id = package.PackageIdentifier ?? string.Empty;
                string whole = CanonicalName(NormalizeName(id));
                if (whole.Length >= 6)
                {
                    _strong.Add(whole);
                }

                string[] segments = id.Split(new[] { '.', '-', '_', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < segments.Length; i++)
                {
                    string segment = CanonicalName(NormalizeName(segments[i]));
                    if (segment.Length < 4 || Array.IndexOf(GenericIdSegments, segment) >= 0)
                    {
                        continue;
                    }

                    if (i == 0)
                    {
                        _vendors.Add(segment);
                    }
                    else
                    {
                        _strong.Add(segment);
                    }
                }
            }

            public bool Matches(string name)
            {
                string probe = CanonicalName(NormalizeName(name));
                if (probe.Length < 4)
                {
                    return false;
                }

                foreach (string known in _strong)
                {
                    if (known.Length < 4)
                    {
                        continue;
                    }

                    if (string.Equals(probe, known, StringComparison.Ordinal))
                    {
                        return true;
                    }

                    // 互相包含：LocalSend MSIX Helper ⊃ LocalSend、ThunderExt1 ⊃ Thunder
                    if (probe.Length >= 5 && probe.IndexOf(known, StringComparison.Ordinal) >= 0)
                    {
                        return true;
                    }

                    if (known.Length >= 5 && known.IndexOf(probe, StringComparison.Ordinal) >= 0)
                    {
                        return true;
                    }
                }

                // 弱匹配：只带厂商名的服务/助手（Mozilla Maintenance Service ← Mozilla.Firefox）
                if (HitKeyword(name, SatelliteHints) != null)
                {
                    foreach (string vendor in _vendors)
                    {
                        if (vendor.Length >= 5 && probe.IndexOf(vendor, StringComparison.Ordinal) >= 0)
                        {
                            return true;
                        }
                    }
                }

                return false;
            }
        }

        private static int CompareUninstallable(Package left, Package right)
        {
            int byName = string.CompareOrdinal((left.Name ?? string.Empty).ToLowerInvariant(),
                                               (right.Name ?? string.Empty).ToLowerInvariant());
            if (byName != 0)
            {
                return byName;
            }

            return string.CompareOrdinal((left.PackageIdentifier ?? string.Empty).ToLowerInvariant(),
                                         (right.PackageIdentifier ?? string.Empty).ToLowerInvariant());
        }
    }
    /// <summary>「无法自动重装清单」里被自动排除的原因（页面按这几类分别计数）。</summary>
    public enum ExcludeReason
    {
        /// <summary>不该被排除。</summary>
        None = 0,

        /// <summary>运行库 / 运行组件：装软件时自己会带回来。</summary>
        Dependency = 1,

        /// <summary>系统自带：随 Windows 回来，或从商店「库」重新获取。</summary>
        Builtin = 2,

        /// <summary>驱动：由厂商工具或 Windows Update 补。</summary>
        Driver = 3,

        /// <summary>winget 清单里已经有同一个软件，恢复脚本会装。</summary>
        Duplicate = 4,

        /// <summary>随主程序一起回来的附加产物；主程序在清单里时就不必单列。</summary>
        Satellite = 5
    }

    /// <summary>一条被排除的包 + 排除原因。</summary>
    public sealed class ExcludedPackage
    {
        public ExcludedPackage(Package package, ExcludeReason reason)
        {
            Package = package;
            Reason = reason;
        }

        public Package Package { get; private set; }

        public ExcludeReason Reason { get; private set; }
    }

    /// <summary>
    /// 「无法自动重装清单」的拆分结果：<see cref="Keep"/> 是页面正文，
    /// <see cref="Hidden"/> 是自动排除的（带原因，页面里折叠展示，不静默丢弃）。
    /// </summary>
    public sealed class UninstallableSelection
    {
        public UninstallableSelection()
        {
            Keep = new List<Package>();
            Hidden = new List<ExcludedPackage>();
        }

        public List<Package> Keep { get; private set; }

        public List<ExcludedPackage> Hidden { get; private set; }

        public int CountOf(ExcludeReason reason)
        {
            int count = 0;
            for (int i = 0; i < Hidden.Count; i++)
            {
                if (Hidden[i].Reason == reason)
                {
                    count++;
                }
            }

            return count;
        }
    }
}

