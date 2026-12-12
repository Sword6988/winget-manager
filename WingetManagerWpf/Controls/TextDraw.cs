using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace WingetManagerWpf.Controls
{
    /// <summary>
    /// 自绘文字的统一构造器。
    /// <para>
    /// <c>FormattedText</c> 的构造函数有 6 参数与 7 参数两版：6 参数那版已被标记
    /// <c>Obsolete</c>，而且它按 <c>PixelsPerDip = 1.0</c> 量字 —— 在 125% / 150% 缩放下
    /// 量出来的宽高偏小，胶囊会被裁掉半截、统计卡的两行文字会挤在一起。
    /// 这个坑在仓库里踩过一次（高 DPI 裁字），修法是改用 7 参数重载并显式传 DPI。
    /// 三处自绘控件（CountPill / GradientText / StatCard）各写一遍构造代码，
    /// 就意味着「哪天有人补新控件时又抄了旧重载」的概率不为零，所以统一到这里：
    /// **PixelsPerDip 是必填参数**，想退回旧重载得过不了签名检查。
    /// </para>
    /// </summary>
    internal static class TextDraw
    {
        /// <summary>
        /// 造一段自绘文字。
        /// </summary>
        /// <param name="text">文字内容（null 按空串处理）。</param>
        /// <param name="family">字族（通常取 <c>FontFamily.Ui</c> 令牌）。</param>
        /// <param name="size">字号（DIP）。</param>
        /// <param name="weight">字重。</param>
        /// <param name="brush">初始前景画刷。</param>
        /// <param name="maxWidth">裁剪宽度：&gt; 0 时单行 + 省略号；&lt;= 0 表示不限。</param>
        /// <param name="pixelsPerDip">当前 DPI 缩放比，**必须**传真实值（见类注释）。</param>
        public static FormattedText Build(string text, FontFamily family, double size, FontWeight weight,
                                          Brush brush, double maxWidth, double pixelsPerDip)
        {
            FontFamily resolvedFamily = family ?? new FontFamily("Microsoft YaHei UI");
            double resolvedSize = size > 0 ? size : 12;
            double resolvedDip = pixelsPerDip > 0 ? pixelsPerDip : 1.0;

            var typeface = new Typeface(resolvedFamily, FontStyles.Normal, weight, FontStretches.Normal);
            var formatted = new FormattedText(
                string.IsNullOrEmpty(text) ? string.Empty : text,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                typeface,
                resolvedSize,
                brush ?? Brushes.Gray,
                // 7 参数重载：显式带 PixelsPerDip（.NET 4.6.2+ 才有，本项目目标 4.8）
                resolvedDip);

            if (maxWidth > 0)
            {
                formatted.MaxTextWidth = maxWidth;
                formatted.MaxLineCount = 1;
                formatted.Trimming = TextTrimming.CharacterEllipsis;
            }

            return formatted;
        }

        /// <summary>不限宽度的简写（标题、胶囊这类「宽度由内容决定」的文字）。</summary>
        public static FormattedText Build(string text, FontFamily family, double size, FontWeight weight,
                                          Brush brush, double pixelsPerDip)
        {
            return Build(text, family, size, weight, brush, 0, pixelsPerDip);
        }
    }
}
