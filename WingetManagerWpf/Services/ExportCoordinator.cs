using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using WingetManagerWpf.Core;
using WingetManagerWpf.Models;

namespace WingetManagerWpf.Services
{
    /// <summary>
    /// 一个待落盘产物：目标路径 + 已编码字节（json 文本 / GBK bat 字节 / UTF-8 html 文本都先编码好）。
    /// <para>
    /// 只描述「写什么、写到哪」，不关心怎么生成 —— 生成逻辑仍在
    /// <see cref="ExportProfiles"/>，由调用方（S4 的导出页）把结果转成 <see cref="ExportArtifact"/>。
    /// </para>
    /// </summary>
    public sealed class ExportArtifact
    {
        public ExportArtifact(string targetPath, byte[] content)
        {
            TargetPath = targetPath ?? string.Empty;
            Content = content ?? new byte[0];
        }

        /// <summary>目标绝对/相对路径。</summary>
        public string TargetPath { get; private set; }

        /// <summary>已编码的完整内容（写盘不再做任何编码转换）。</summary>
        public byte[] Content { get; private set; }
    }

    /// <summary>
    /// 多产物落盘事务（prepare → commit → rollback），**WPF-free**。
    /// <para>
    /// 与 <see cref="AtomicFile"/> 的分工：AtomicFile 保证**单文件**「要么旧、要么新」；
    /// 本类保证**一组文件**要么全部提交、要么恢复成导出前状态 —— 因为 json / bat / html
    /// 是一个整体，写一半失败让用户拿到「新 json + 旧 bat」比整体回退更糟。
    /// </para>
    /// <para>
    /// 回滚语义精确为「恢复到导出前状态」：导出前存在 → 写回原字节；导出前不存在 → 删除本次新建；
    /// 连**正在提交的那一个**（commit 抛异常时的下标）也要回滚，因为它可能已经被就地截断。
    /// 写回 / 删除后**回读校验**通过才算回滚成功，否则升级为
    /// <see cref="ExportOutcome.RollbackFailed"/>（最高严重级，UI 提示「部分文件可能已改变，请检查」）。
    /// </para>
    /// <para>
    /// 本类只做「落盘事务」，**内容生成失败**（如文件名 GBK 编不进）不在这里处理 ——
    /// 那条仍由 <see cref="ExportProfiles.WriteAll"/> 用 <see cref="ExportResult.RestoreScriptMissing"/>
    /// + <see cref="ExportResult.Warnings"/> 表达（零回归）。
    /// </para>
    /// </summary>
    public sealed class ExportCoordinator
    {
        /// <summary>
        /// 执行事务并返回携带四态与失败现场的 <see cref="ExportResult"/>。
        /// <para>空产物集合属于调用方编程错误，直接抛 <see cref="BadRequestException"/>。</para>
        /// </summary>
        public ExportResult WriteTransactional(IList<ExportArtifact> artifacts)
        {
            if (artifacts == null || artifacts.Count == 0)
            {
                throw new BadRequestException("没有可导出的产物。");
            }

            var result = new ExportResult();
            result.Outcome = ExportOutcome.NotAttempted;

            for (int i = 0; i < artifacts.Count; i++)
            {
                if (artifacts[i] == null || string.IsNullOrEmpty(artifacts[i].TargetPath))
                {
                    throw new BadRequestException("导出目标路径为空。");
                }
            }

            string directory = Path.GetDirectoryName(Path.GetFullPath(artifacts[0].TargetPath));
            result.OutputDirectory = directory ?? string.Empty;

            if (!string.IsNullOrEmpty(directory))
            {
                try
                {
                    Directory.CreateDirectory(directory);
                }
                catch (Exception ex)
                {
                    result.Outcome = ExportOutcome.StagingFailed;
                    result.FailureStage = "prepare";
                    result.FailureReason = FailureReason(ex);
                    return result;
                }

                // 顺手收拾上次崩溃留下的 *.tmp（导出目录是唯一能确定的位置）
                int cleaned = AtomicFile.CleanStaleTemp(directory);
                if (cleaned > 0)
                {
                    result.Warnings.Add("已清理导出目录里 "
                                        + cleaned.ToString(CultureInfo.InvariantCulture)
                                        + " 个上次未写完的临时文件。");
                }
            }

            var staged = new List<StagedFile>(artifacts.Count);

            // ── prepare：先全部写临时文件，并记录「导出前快照」 ──
            try
            {
                for (int i = 0; i < artifacts.Count; i++)
                {
                    ExportArtifact artifact = artifacts[i];
                    string target = Path.GetFullPath(artifact.TargetPath);
                    string dir = Path.GetDirectoryName(target);
                    if (string.IsNullOrEmpty(dir))
                    {
                        throw new BadRequestException("导出目标没有所在目录：" + artifact.TargetPath);
                    }

                    bool existed = File.Exists(target);
                    byte[] original = existed ? File.ReadAllBytes(target) : null;

                    // 三产物通常同目录，但允许调用方把某个产物放到别处；逐产物确保目录存在，
                    // 否则 WriteTemp 会因目录缺失而在「准备阶段」失败（那也算 StagingFailed，但没必要）。
                    Directory.CreateDirectory(dir);

                    string tmp = Path.Combine(dir,
                        Path.GetFileName(target) + "." + Guid.NewGuid().ToString("N") + ".tmp");
                    WriteTemp(tmp, artifact.Content);

                    staged.Add(new StagedFile
                    {
                        Target = target,
                        Temp = tmp,
                        Existed = existed,
                        OriginalBytes = original
                    });
                }
            }
            catch (Exception ex)
            {
                CleanupTemp(staged);
                result.Outcome = ExportOutcome.StagingFailed;
                result.FailureStage = "prepare";
                result.FailureReason = FailureReason(ex);
                return result;
            }

            // ── commit：逐个 Replace ──
            int committed = 0;
            try
            {
                for (int i = 0; i < staged.Count; i++)
                {
                    Commit(staged[i].Temp, staged[i].Target);
                    committed++;
                    result.Files.Add(staged[i].Target);
                }
            }
            catch (Exception ex)
            {
                // commit 中途失败：回滚「已提交的」+「正在提交的那一个」（下标 i == committed），
                // 并清掉所有临时文件。
                //
                // 为什么必须带上 i == committed：Commit 内部的 FallbackCopy 是「就地截断 + 写」
                // （File.Copy 到已存在的目标会先截断），如果它在截断之后才失败（磁盘满 / IO 错误 /
                // 目标中途被设成只读），那个目标的原内容已经没了。它既不在 committed 里
                // （committed 只在成功后自增），也不是「完全没动过」，只回滚 i &lt; committed
                // 就会把它留在半截状态，还回报 CommitFailedRolledBack（「已全部恢复」）——
                // 数据丢失 + 谎报，这是本类最不能出的错。
                //
                // Restore 的两种判据（导出前存在 → 写回原字节；不存在 → 删除）对「没被改动过」
                // 的目标是无害空操作，所以多回滚一个的代价只是一次回读，换掉「半截文件」的风险。
                // 真回不动（例如目标仍被占用）会返回失败说明，outcome 如实升级成 RollbackFailed。
                var rollbackFailures = new List<string>();
                for (int i = 0; i < staged.Count; i++)
                {
                    StagedFile file = staged[i];

                    // 已提交的那些临时文件早被 Move/Replace 吃掉，这里是空操作；
                    // 失败的那一个可能还留着临时文件，先清掉再回滚（Restore 自己也会建临时文件）
                    TryDelete(file.Temp);

                    if (i <= committed)
                    {
                        string fail = Restore(file);
                        if (fail != null)
                        {
                            rollbackFailures.Add(fail);
                        }
                    }
                }

                result.Files.Clear();

                if (rollbackFailures.Count == 0)
                {
                    result.Outcome = ExportOutcome.CommitFailedRolledBack;
                    result.FailureStage = "commit";
                    result.FailureReason = FailureReason(ex);
                }
                else
                {
                    result.Outcome = ExportOutcome.RollbackFailed;
                    result.FailureStage = "rollback";
                    result.FailureReason = FailureReason(ex);
                    for (int i = 0; i < rollbackFailures.Count; i++)
                    {
                        result.RollbackFailures.Add(rollbackFailures[i]);
                    }
                }

                return result;
            }

            result.Outcome = ExportOutcome.Succeeded;
            return result;
        }

        /// <summary>把内容写到同目录临时文件并 fsync（不 Replace，提交时再统一替换）。</summary>
        private static void WriteTemp(string tmp, byte[] content)
        {
            byte[] payload = content ?? new byte[0];
            var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                stream.Write(payload, 0, payload.Length);
                stream.Flush(true);
            }
            finally
            {
                stream.Dispose();
            }
        }

        /// <summary>单文件提交：优先 <see cref="File.Replace(string,string,string)"/>，退化覆盖拷贝。
        /// 与 <see cref="AtomicFile"/> 内部策略一致，但保留在本类以便「承诺只在提交阶段做替换」。</summary>
        private static void Commit(string tmp, string target)
        {
            if (!File.Exists(target))
            {
                File.Move(tmp, target);
                return;
            }

            try
            {
                File.Replace(tmp, target, null);
            }
            catch (IOException)
            {
                FallbackCopy(tmp, target);
            }
            catch (UnauthorizedAccessException)
            {
                FallbackCopy(tmp, target);
            }
            catch (PlatformNotSupportedException)
            {
                FallbackCopy(tmp, target);
            }
        }

        /// <summary>Replace 不可用时的兜底：先备份旧内容，再就地覆盖。</summary>
        private static void FallbackCopy(string tmp, string target)
        {
            try
            {
                File.Copy(target, target + ".bak", true);
            }
            catch (Exception)
            {
                // 备份失败不额外抛：主覆盖会自己报出同一个根因
            }

            File.Copy(tmp, target, true);
            TryDelete(tmp);
        }

        /// <summary>
        /// 把单个目标恢复到导出前状态。返回 null 表示成功；否则返回「目标 + 原因」的失败说明。
        /// 写回 / 删除后都做**回读校验**，校验不过即视为回滚失败。
        /// </summary>
        private static string Restore(StagedFile file)
        {
            try
            {
                if (file.Existed)
                {
                    AtomicFile.WriteAllBytesAtomic(file.Target, file.OriginalBytes);
                    if (!BytesEqual(File.ReadAllBytes(file.Target), file.OriginalBytes))
                    {
                        return file.Target + "：写回后回读内容与导出前不一致";
                    }
                }
                else
                {
                    if (File.Exists(file.Target))
                    {
                        File.Delete(file.Target);
                    }

                    if (File.Exists(file.Target))
                    {
                        return file.Target + "：删除本次新建文件失败";
                    }
                }

                return null;
            }
            catch (Exception ex)
            {
                return file.Target + "：" + FailureReason(ex);
            }
        }

        private static bool BytesEqual(byte[] left, byte[] right)
        {
            if (ReferenceEquals(left, right))
            {
                return true;
            }

            if (left == null || right == null || left.Length != right.Length)
            {
                return false;
            }

            for (int i = 0; i < left.Length; i++)
            {
                if (left[i] != right[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static void CleanupTemp(IList<StagedFile> staged)
        {
            if (staged == null)
            {
                return;
            }

            for (int i = 0; i < staged.Count; i++)
            {
                TryDelete(staged[i].Temp);
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
                // 临时文件删不掉不影响正确性
            }
        }

        private static string FailureReason(Exception ex)
        {
            var app = ex as AppException;
            if (app != null && !string.IsNullOrEmpty(app.UserMessage))
            {
                return app.UserMessage;
            }

            return ex == null ? string.Empty : (ex.Message ?? string.Empty);
        }

        private sealed class StagedFile
        {
            public string Target;
            public string Temp;
            public bool Existed;
            public byte[] OriginalBytes;
        }
    }
}
