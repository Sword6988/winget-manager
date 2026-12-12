using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace WingetManagerWpf.Core
{
    /// <summary>
    /// 导出产物模板加载器。模板文件放在 <c>Templates/</c> 目录、以嵌入资源打进 exe
    /// （csproj 里 <c>EmbeddedResource</c> + 显式 <c>LogicalName</c>，名字就是文件名本身）。
    /// <para>
    /// 为什么要模板而不是 C# 字符串拼接：模板是真正可读可编辑的文件（HTML/CSS/JS 有高亮、
    /// 能格式化），改文案/样式不用碰生成逻辑。加载时做两件确定化的事，保证产物与旧拼接版一致：
    /// </para>
    /// <list type="bullet">
    /// <item>换行统一成 CRLF（模板源文件无论以 LF 还是 CRLF 存进 git，产物都一样）；</item>
    /// <item>结尾保证恰好一个 CRLF（bat 的「结尾 CRLF」与 HTML 的「</html> 后 CRLF」断言都靠它）。</item>
    /// </list>
    /// </summary>
    public static class Templates
    {
        private static readonly Dictionary<string, string> Cache = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly object Gate = new object();

        /// <summary>按逻辑名取模板（如 <c>restore-bat.tmpl</c>），首次读取后缓存。</summary>
        public static string Get(string name)
        {
            lock (Gate)
            {
                string cached;
                if (Cache.TryGetValue(name, out cached))
                {
                    return cached;
                }

                string text = Load(name);
                Cache[name] = text;
                return text;
            }
        }

        /// <summary>
        /// 单遍占位符填充：<c>{{KEY}}</c> → 值。**单遍**很重要——值里若碰巧含
        /// <c>{{...}}</c>，不会被二次替换（逐个 string.Replace 会把用户数据再扫一遍，语义就变了）。
        /// <para>
        /// **未命中的占位符一律报错**（<see cref="BadRequestException"/>），不再原样回写。
        /// 原样回写的老行为会把 <c>{{JSON_NAME}}</c> 这种字符串留在产物里：对 bat 来说那是
        /// 一行语法错误，用户双击后看到一闪而过的黑框、什么也没发生；对 HTML 来说页面上
        /// 直接印着两个大括号。这类「产物看起来正常、其实跑不了」的失败最难排查，
        /// 必须在生成的那一刻就拦住。模板名与键名都进异常消息，方便一眼定位是模板改了还是代码漏传。
        /// </para>
        /// </summary>
        public static string Fill(string template, IDictionary<string, string> values)
        {
            // 旧签名没有模板名，统一记成 "template"：既有调用点无需改动，
            // 新调用点请用带 templateName 的重载以获得可定位的错误消息
            return Fill(template, "template", values);
        }

        /// <summary>
        /// 带模板名的单遍填充（语义同上一重载，失败消息里带上 <paramref name="templateName"/>）。
        /// </summary>
        public static string Fill(string template, string templateName, IDictionary<string, string> values)
        {
            string text = template ?? string.Empty;
            var sb = new StringBuilder(text.Length + 64);
            var missing = new List<string>(4);
            int i = 0;
            while (i < text.Length)
            {
                int open = text.IndexOf("{{", i, StringComparison.Ordinal);
                if (open < 0)
                {
                    sb.Append(text, i, text.Length - i);
                    break;
                }

                int close = text.IndexOf("}}", open + 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    // 「{{」之后没有闭合：剩下的整段都是普通文本（不是占位符），原样带过
                    sb.Append(text, i, text.Length - i);
                    break;
                }

                sb.Append(text, i, open - i);
                string key = text.Substring(open + 2, close - open - 2);
                string value;
                // 键存在但值为 null 也算「未命中」：Append(null) 会静默产出空串，
                // 于是占位符整段消失，同样生成一个内容残缺的产物
                if (values != null && values.TryGetValue(key, out value) && value != null)
                {
                    sb.Append(value);
                }
                else
                {
                    if (!missing.Contains(key))
                    {
                        missing.Add(key);
                    }
                }

                i = close + 2;
            }

            if (missing.Count > 0)
            {
                string keys = string.Join(", ", missing.ToArray());
                throw new BadRequestException(
                    "模板 " + (templateName ?? string.Empty) + " 未提供占位符取值：" + keys,
                    Strings.ExportTemplateMissingKeys(templateName, keys));
            }

            return sb.ToString();
        }

        private static string Load(string name)
        {
            Assembly assembly = typeof(Templates).Assembly;
            using (Stream stream = assembly.GetManifestResourceStream(name))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException("缺少嵌入模板：" + name);
                }

                // UTF-8 无 BOM 读入（BOM 若存在也由 StreamReader 自动剥掉）
                using (var reader = new StreamReader(stream, new UTF8Encoding(false)))
                {
                    return Normalize(reader.ReadToEnd());
                }
            }
        }

        /// <summary>换行统一 CRLF；结尾补齐一个 CRLF。</summary>
        private static string Normalize(string text)
        {
            text = text.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");
            if (!text.EndsWith("\r\n", StringComparison.Ordinal))
            {
                text += "\r\n";
            }

            return text;
        }
    }
}
