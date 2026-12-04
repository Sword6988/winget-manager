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
        /// 未知占位符原样保留，方便发现模板与代码的键名不一致。
        /// </summary>
        public static string Fill(string template, IDictionary<string, string> values)
        {
            var sb = new StringBuilder(template.Length + 64);
            int i = 0;
            while (i < template.Length)
            {
                int open = template.IndexOf("{{", i, StringComparison.Ordinal);
                if (open < 0)
                {
                    sb.Append(template, i, template.Length - i);
                    break;
                }

                int close = template.IndexOf("}}", open + 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    sb.Append(template, i, template.Length - i);
                    break;
                }

                sb.Append(template, i, open - i);
                string key = template.Substring(open + 2, close - open - 2);
                string value;
                if (values != null && values.TryGetValue(key, out value))
                {
                    sb.Append(value);
                }
                else
                {
                    sb.Append("{{").Append(key).Append("}}");
                }

                i = close + 2;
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
