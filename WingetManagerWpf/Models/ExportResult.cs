using System.Collections.Generic;

namespace WingetManagerWpf.Models
{
    /// <summary>按来源统计可重装包（winget / msstore），用于导出后的提示。</summary>
    public sealed class SourceBreakdown
    {
        public SourceBreakdown()
        {
        }

        public SourceBreakdown(int winget, int msStore)
        {
            Winget = winget;
            MsStore = msStore;
        }

        public int Winget { get; set; }

        public int MsStore { get; set; }

        /// <summary>= 可重装勾选包数。</summary>
        public int Total
        {
            get { return Winget + MsStore; }
        }
    }

    /// <summary>
    /// 导出结果。<see cref="Files"/> 按实际写入顺序排列：json → bat（可选）→ txt（可选）。
    /// </summary>
    public sealed class ExportResult
    {
        public ExportResult()
        {
            Files = new List<string>();
            Warnings = new List<string>();
            Breakdown = new SourceBreakdown();
            JsonPath = string.Empty;
        }

        public IList<string> Files { get; set; }

        /// <summary>
        /// 非致命失败的说明（每条一句中文，UI 直接逐条展示）。
        /// <para>
        /// 为什么必须有它：派生文件（恢复脚本 / 待装页面）生成失败时清单本身是好的，
        /// 不能整次导出失败（否则用户连清单都没了）；但**也不能静默** ——
        /// 用户以为「双击 bat 就能一键恢复」，结果目录里根本没有 bat。
        /// 所以失败只记日志 + 往这里塞一条，由导出对话框原样显示。
        /// </para>
        /// </summary>
        public IList<string> Warnings { get; }

        /// <summary>
        /// 恢复脚本（<c>恢复-*.bat</c>）没生成。调用方据此**不要**再提示「双击 bat 一键恢复」，
        /// 并应把 <see cref="Warnings"/> 里的原因显示出来。
        /// <para>
        /// 与 <see cref="Warnings"/> 的分工：这里只回答「缺没缺」，具体原因在 Warnings 里
        /// （一次导出可能同时缺 bat 和 html，两份原因都要能显示）。
        /// </para>
        /// </summary>
        public bool RestoreScriptMissing { get; set; }

        /// <summary>勾选并写进清单的软件包数。</summary>
        public int PackageCount { get; set; }

        /// <summary>「无法自动重装清单」里的条目数（0 表示没生成该文件）。</summary>
        public int UninstallableCount { get; set; }

        public SourceBreakdown Breakdown { get; set; }

        /// <summary>apps.json 的完整路径（写入 settings 供下次默认值用）。</summary>
        public string JsonPath { get; set; }
    }
}
