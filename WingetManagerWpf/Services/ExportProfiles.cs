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
    /// 与「无法自动重装清单」txt（逐行移植 <c>_ref/services/profiles.py</c>）。
    /// <para>
    /// 三种产物的编码**故意不同**（最容易被「统一成 UTF-8」的善意重构毁掉）：
    /// <list type="bullet">
    /// <item><c>apps.json</c>：UTF-8 **无 BOM** + 2 空格缩进 + 尾随换行；</item>
    /// <item><c>恢复-*.bat</c>：**GBK + CRLF**（cmd 代码页 936，UTF-8 会乱码）；</item>
    /// <item><c>无法自动重装清单-*.html</c>：**UTF-8 无 BOM**（<c>meta charset</c> 声明编码）+ CRLF。</item>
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
            var apps = new List<Package>();
            var deps = new List<Package>();
            if (packages != null)
            {
                foreach (Package package in packages)
                {
                    if (package == null || package.Reinstallable)
                    {
                        continue;
                    }

                    // 运行库单独一节：重装时最该跳过的就是这些（别的软件会自动带上）
                    if (package.IsDependency)
                    {
                        deps.Add(package);
                    }
                    else
                    {
                        apps.Add(package);
                    }
                }
            }

            apps.Sort(CompareUninstallable);
            deps.Sort(CompareUninstallable);

            int total = apps.Count + deps.Count;
            string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm", Inv);

            if (total == 0)
            {
                // 空清单走独立模板：没有统计卡/导航/脚本，页面本来就没什么可交互的
                return Templates.Fill(
                    Templates.Get(TemplateUninstallableEmpty),
                    TemplateUninstallableEmpty,
                    new Dictionary<string, string> { { "STAMP", HtmlText(stamp) } });
            }

            // 同名多条 = 同一软件的不同架构包（x64 / x86 是两个独立安装单位，
            // 32 位程序要 x86 runtime，两个都装才算装好）。但它们在页面上名字与版本
            // 一字不差，用户只会觉得「怎么重复了两遍」，不知道该勾一个还是两个。
            // 只给重名项标架构：全标会让另外 40 项多出一层没有信息量的后缀。
            var nameHits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            CountNames(apps, nameHits);
            CountNames(deps, nameHits);
            var duplicated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, int> pair in nameHits)
            {
                if (pair.Value > 1)
                {
                    duplicated.Add(pair.Key);
                }
            }

            var sections = new StringBuilder(8 * 1024);
            AppendHtmlSection(sections, "普通软件", apps, "标「无独立安装包」的，装的时候直接写进了系统，没有安装包可留 —— 到对应软件官网下最新版重装即可。", duplicated);
            AppendHtmlSection(sections, "系统组件 / 运行库", deps, "一般由别的软件自动装进来，多数不用单独装；缺了对应软件会提示找不到 DLL。", duplicated);

            return Templates.Fill(
                Templates.Get(TemplateUninstallable),
                TemplateUninstallable,
                new Dictionary<string, string>
                {
                    { "TOTAL", total.ToString(Inv) },
                    { "STAMP", HtmlText(stamp) },
                    { "SECTIONS", sections.ToString() }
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
        /// 三产物落盘：apps.json → 恢复-&lt;stem&gt;.bat → 无法自动重装清单-&lt;stem&gt;.html。
        /// <para>
        /// 失败策略：清单（json）失败向上抛（那是主产物，掩盖它等于骗用户「已经导出了」）；
        /// bat / html 失败**不中断**（少一个辅助文件也比整次导出白做要好），但**绝不静默** ——
        /// <list type="bullet">
        /// <item>bat 失败：<see cref="ExportResult.RestoreScriptMissing"/> = true
        /// + 往 <see cref="ExportResult.Warnings"/> 加一条（调用方据此不再提示「双击 bat 一键恢复」）；</item>
        /// <item>html 失败：只加 warning，不算 missing（清单与 bat 都还在，只是待装页面没了）；</item>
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

            // 3) 无法自动重装清单（单文件 HTML，UTF-8 无 BOM；集合为空时跳过）
            var others = new List<Package>();
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null && !all[i].Reinstallable)
                {
                    others.Add(all[i]);
                }
            }

            if (others.Count > 0)
            {
                try
                {
                    string html = BuildUninstallableHtml(others);
                    string htmlPath = Path.Combine(directory, "无法自动重装清单-" + stem + ".html");
                    AtomicFile.WriteTextAtomic(htmlPath, html, AtomicFile.Utf8NoBom);
                    result.Files.Add(htmlPath);
                    result.UninstallableCount = others.Count;
                }
                catch (Exception ex)
                {
                    // html 缺失不影响「一键恢复」，所以只提示不标记 missing ——
                    // 但要如实说清楚「这份待装页面没了」，别让用户以为是自己没找到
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
}
