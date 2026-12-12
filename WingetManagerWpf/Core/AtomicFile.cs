using System;
using System.IO;
using System.Text;
using WingetManagerWpf.Core.Json;

namespace WingetManagerWpf.Core
{
    /// <summary>
    /// 原子写盘：先写同目录临时文件 → 刷到磁盘（Flush(true)）→ 覆盖目标。
    /// 为什么不能直接 File.WriteAllText：它先截断目标再写，写到一半崩溃/磁盘满，
    /// 用户手里就只剩半个 JSON（勾选全丢、清单打不开）。同目录临时文件 + Replace
    /// 是 NTFS 上「要么旧、要么新」的唯一保证；临时文件必须与目标同盘同目录，
    /// 否则 Replace 会退化成跨盘拷贝，原子性就没了。
    /// </summary>
    public static class AtomicFile
    {
        /// <summary>UTF-8 无 BOM（JSON / 日志 / txt 用）。</summary>
        public static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        /// <summary>UTF-8 带 BOM（utf-8-sig）。核心产物不再用它（清单已改 HTML 无 BOM），保留给需要 BOM 的场景。</summary>
        public static readonly Encoding Utf8Bom = new UTF8Encoding(true);

        /// <summary>
        /// 原子写文本。**不做换行转换**：StreamWriter 的默认行为会原样保留
        /// <c>\r\n</c>（我们没有用 WriteLine，也没有用会改写换行的重载），
        /// .bat 依赖的 CRLF 因此能保住。
        /// </summary>
        public static void WriteTextAtomic(string path, string text, Encoding encoding)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new BadRequestException("写入路径为空。");
            }

            Encoding enc = encoding ?? Utf8NoBom;
            string fullPath = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(dir))
            {
                throw new BadRequestException("写入路径没有所在目录：" + path);
            }

            Directory.CreateDirectory(dir);
            string tmp = Path.Combine(dir, Path.GetFileName(fullPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");

            try
            {
                var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                try
                {
                    var writer = new StreamWriter(stream, enc);
                    try
                    {
                        writer.Write(text ?? string.Empty);
                        writer.Flush();
                        // 关键：把内核缓冲也刷到盘上，否则断电后临时文件可能是空的
                        stream.Flush(true);
                    }
                    finally
                    {
                        writer.Dispose();
                    }
                }
                finally
                {
                    stream.Dispose();
                }

                Replace(tmp, fullPath);
            }
            catch (Exception)
            {
                TryDelete(tmp);
                throw;
            }
        }

        /// <summary>原子写二进制（GBK 编码的 bat 走这条路）。</summary>
        public static void WriteAllBytesAtomic(string path, byte[] bytes)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new BadRequestException("写入路径为空。");
            }

            byte[] payload = bytes ?? new byte[0];
            string fullPath = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(dir))
            {
                throw new BadRequestException("写入路径没有所在目录：" + path);
            }

            Directory.CreateDirectory(dir);
            string tmp = Path.Combine(dir, Path.GetFileName(fullPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");

            try
            {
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

                Replace(tmp, fullPath);
            }
            catch (Exception)
            {
                TryDelete(tmp);
                throw;
            }
        }

        /// <summary>
        /// 原子写 JSON：UTF-8 **无 BOM** + 2 空格缩进 + 尾随换行（与原版
        /// <c>json.dumps(indent=2) + "\n"</c> 逐字节等价）。
        /// </summary>
        public static void WriteJsonAtomic(string path, JsonValue payload)
        {
            string text = JsonWriter.Serialize(payload ?? JsonValue.Null) + "\n";

            // 显式用 UTF8Encoding(false)：Encoding.UTF8 带 BOM，会毁掉与原版的互通
            WriteTextAtomic(path, text, Utf8NoBom);
        }

        /// <summary>临时文件「过期」的界限（小时）。超过这个年龄的 <c>*.tmp</c> 视为垃圾。</summary>
        private const int StaleTempHours = 24;

        private static void Replace(string tmp, string target)
        {
            if (!File.Exists(target))
            {
                File.Move(tmp, target);
                return;
            }

            try
            {
                // Replace 保留目标的 ACL，并保证「读者要么看到旧文件、要么看到新文件」
                File.Replace(tmp, target, null);
            }
            catch (IOException)
            {
                // 目标被占用 / 跨卷等情况：退化为「覆盖拷贝 + 删临时文件」，
                // 牺牲一点点原子性也不能让导出直接失败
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

        /// <summary>
        /// 原子性已经保不住时的最后一步：先把**旧内容**备份成 <c>.bak</c>，再覆盖。
        /// <para>
        /// 为什么备份的是旧内容：能走到这里，说明 <c>File.Replace</c> 已经失败（目标被占用 /
        /// 跨卷 / 文件系统不支持），而下面的 <c>File.Copy(tmp, target, true)</c> 是**就地截断 + 写** ——
        /// 中途断电、磁盘满、进程被杀都会留下半个文件。那个瞬间用户需要的是一份「上一版能用」的数据，
        /// 所以 <c>.bak</c> 里必须是覆盖前的目标内容，不是新内容的副本：新内容的完整一份就是
        /// tmp 本身（覆盖失败时会随 catch 一起删掉，指望它反而落空）。多读一遍旧文件是值得的代价。
        /// </para>
        /// <para>
        /// <c>.bak</c> 这一步失败不往上抛：备份失败最常见的两种原因是「目标被独占」和
        /// 「目录不可写」，而这两种情况下紧跟的主覆盖会抛出**同一个根因**的异常，
        /// 交给调用方的 catch 处理即可 —— 这里再抛一种只会把「导出失败」的原因搅混。
        /// 反过来说：备份失败**不**意味着要放弃覆盖，主覆盖成功仍然是更好的结果。
        /// </para>
        /// </summary>
        private static void FallbackCopy(string tmp, string target)
        {
            try
            {
                string backup = target + ".bak";
                // 注意顺序：源是 target（旧内容），目标是 .bak
                File.Copy(target, backup, true);
            }
            catch (Exception)
            {
                // 见方法注释：备份失败不额外抛，主覆盖失败会自己报出来
            }

            File.Copy(tmp, target, true);
            TryDelete(tmp);
        }

        /// <summary>
        /// 清理某个目录里**过期的**原子写临时文件（<c>*.tmp</c>，最后写入时间早于 24 小时）。
        /// <para>
        /// 为什么会有残留：进程在「临时文件写完、还没 Replace」的窗口里被杀（任务管理器结束任务、
        /// 断电、崩溃），<c>catch</c> 里的 <see cref="TryDelete"/> 根本没机会执行。
        /// 单个文件很小（几 KB），但天天导出就会在导出目录里堆一片 <c>apps.json.xxxx.tmp</c>。
        /// </para>
        /// <para>
        /// 只用 24 小时作判据、不看文件名：正在写的临时文件名带 GUID，写盘窗口是毫秒级，
        /// 不会有一个「活着的」临时文件年龄超过一天；反过来，按文件名模式猜容易误删。
        /// 异常一律吞掉 —— 清理是纯卫生工作，不能因为它让程序起不来。
        /// </para>
        /// </summary>
        /// <returns>实际删除的文件数（0 表示目录不存在 / 没有过期残留）。</returns>
        public static int CleanStaleTemp(string directory)
        {
            if (string.IsNullOrEmpty(directory))
            {
                return 0;
            }

            int removed = 0;
            try
            {
                if (!Directory.Exists(directory))
                {
                    return 0;
                }

                string[] files = Directory.GetFiles(directory, "*.tmp");
                DateTime cutoff = DateTime.UtcNow.AddHours(-StaleTempHours);
                for (int i = 0; i < files.Length; i++)
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(files[i]) >= cutoff)
                        {
                            continue;
                        }

                        File.Delete(files[i]);
                        removed++;
                    }
                    catch (Exception)
                    {
                        // 单个文件删不掉（被占用 / 只读）不影响其余
                    }
                }
            }
            catch (Exception)
            {
                // 目录不可枚举（权限 / 路径过长）：当作没有残留
            }

            return removed;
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
                // 临时文件删不掉不影响正确性（下次同目录会留下一个 .tmp 垃圾但能继续跑）
            }
        }
    }
}
