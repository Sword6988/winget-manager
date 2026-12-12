using System.Collections.Generic;

namespace WingetManagerWpf.Models
{
    /// <summary>
    /// 落盘事务的四种终态（v7）。**只覆盖落盘阶段**（prepare / commit / rollback）；
    /// 「内容生成失败」（如文件名 GBK 编不进）不进这四态，沿用
    /// <see cref="ExportResult.RestoreScriptMissing"/> + <see cref="ExportResult.Warnings"/>，
    /// 因为那是已实装的业务规则（零回归）。
    /// </summary>
    public enum ExportOutcome
    {
        /// <summary>未执行事务（旧 <c>WriteAll</c> 路径不设置它，保持默认即此值）。</summary>
        NotAttempted = 0,

        /// <summary>所有产物全部提交成功。</summary>
        Succeeded = 1,

        /// <summary>准备阶段（写临时文件 / 读原字节快照）失败，目标文件一个都没动。</summary>
        StagingFailed = 2,

        /// <summary>提交阶段中途失败，已提交的文件全部成功恢复到了导出前状态。</summary>
        CommitFailedRolledBack = 3,

        /// <summary>回滚本身失败：部分文件可能已改变（最高严重级，需人工检查）。</summary>
        RollbackFailed = 4
    }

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
            RollbackFailures = new List<string>();
            Breakdown = new SourceBreakdown();
            JsonPath = string.Empty;
            FailureStage = string.Empty;
            FailureReason = string.Empty;
            OutputDirectory = string.Empty;
            Outcome = ExportOutcome.NotAttempted;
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

        /// <summary>
        /// 落盘事务终态。旧 <c>WriteAll</c> 路径不设置它（保持 <see cref="ExportOutcome.NotAttempted"/>），
        /// 因此既有行为零变化；新 <c>ExportCoordinator</c> 会写入四态之一。
        /// </summary>
        public ExportOutcome Outcome { get; set; }

        /// <summary>失败发生的阶段："prepare" / "commit" / "rollback"（成功时为空串）。</summary>
        public string FailureStage { get; set; }

        /// <summary>失败原因（给用户看的一句中文，UI 直接展示）。</summary>
        public string FailureReason { get; set; }

        /// <summary>
        /// 回滚自身失败的逐条说明（目标路径 + 原因）。仅当 <see cref="Outcome"/> 为
        /// <see cref="ExportOutcome.RollbackFailed"/> 时非空；UI 据此提示「部分文件可能已改变，请检查」。
        /// </summary>
        public IList<string> RollbackFailures { get; }

        /// <summary>导出目标所在目录（回滚失败时给「打开输出目录」用）。</summary>
        public string OutputDirectory { get; set; }
    }
}
