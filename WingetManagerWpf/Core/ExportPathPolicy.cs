using System;
using System.IO;

namespace WingetManagerWpf.Core
{
    /// <summary>
    /// 「上次导出路径」可用性判据。抽成独立类型而不是留在 <c>MainWindow</c> 里，
    /// 是因为它只碰文件系统、不碰 WPF —— 放进 <c>Core</c> 才能被 <c>tests/UiTest</c>
    /// 按源码链接直接断言行为，而不是靠 grep 源码字符串。
    /// <para>
    /// 这条判据出过事：2.19.0 第一次「真读回上次导出路径」时只校验了「所在目录存在」，
    /// 于是更早版本遗留在 <c>settings.json</c> 里的 <c>D:\apps.json</c>（当时是硬编码默认值）
    /// 被当成有效记忆，升级后首跑的三个产物直接写进了 D 盘根目录。
    /// 只靠源码断言（「代码里有 File.Exists 这行」）抓不住这类语义缺口，所以补了行为断言。
    /// </para>
    /// </summary>
    public static class ExportPathPolicy
    {
        /// <summary>
        /// 该路径能否作为导出对话框的初始值：能解析成绝对路径、所在目录存在，
        /// 且**那个文件确实还在**。
        /// <para>
        /// 要求文件存在而不是只要求目录存在，依据是写回时机：<c>ExportPath</c> 只在导出
        /// <b>成功落盘</b>后才写回（写回侧有 <c>SafeFileExists</c> 守卫），所以记下来的路径
        /// 本应总有对应文件。文件不存在只有两种来由 —— 用户自己删了，或这个值来自更早的
        /// 版本（≤2.18.4 只写不读，任何路径都可能被记进去）。两种都不该拿它当初始位置。
        /// </para>
        /// <para>
        /// 收紧后陈旧值自然失效并回落到 <c>&lt;exe&gt;\Export</c>；用户下次导出成功写回的
        /// 值必然带着文件，记忆照常生效，不需要额外的配置迁移。
        /// </para>
        /// </summary>
        /// <param name="path">候选路径（可能为 null/空/相对路径/含非法字符）。</param>
        /// <returns>可用返回 true；任何异常一律 false。</returns>
        public static bool IsUsable(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            try
            {
                string full = Path.GetFullPath(path);
                string dir = Path.GetDirectoryName(full);
                return !string.IsNullOrEmpty(dir) && Directory.Exists(dir) && File.Exists(full);
            }
            catch (Exception)
            {
                // 含非法字符 / 路径过长 / 盘符已不存在：一律按不可用处理
                return false;
            }
        }
    }
}
