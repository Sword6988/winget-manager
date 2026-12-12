using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace WingetManagerWpf.Core
{
    /// <summary>
    /// 文件日志：<c>%LOCALAPPDATA%\WingetManager\logs\app.log</c>，512KB×2 轮转。
    /// 格式 <c>yyyy-MM-dd HH:mm:ss [INFO|WARNING|ERROR] message</c>（与原版 python
    /// logging 一致，便于两侧日志对照排查）。
    /// <para>
    /// 数据目录不可写时**降级为内存日志而不是抛异常**：日志写不出来绝不能导致
    /// 程序起不来或功能不可用（易错点 19）。
    /// </para>
    /// <para>
    /// <see cref="LogEmitted"/> 事件供 UI 日志面板复用同一份内容 —— 界面日志与文件日志
    /// 同源，避免出现「界面有这行、文件里没有」的排查困境。
    /// 注意：事件可能在后台线程触发，UI 侧必须自己 Dispatcher 回主线程。
    /// </para>
    /// </summary>
    public sealed class AppLogger : IDisposable
    {
        private const long MaxBytes = 512 * 1024;
        private const int MemoryCap = 2000;

        /// <summary>日志文件编码：UTF-8 **无 BOM**（尾部读取与外部工具都按 UTF-8 处理）。</summary>
        private static readonly Encoding LogEncoding = new UTF8Encoding(false);

        private readonly object _sync = new object();
        private readonly List<string> _memory = new List<string>();
        private readonly string _filePath;
        private long _currentLength = -1;
        private bool _fileDisabled;
        private bool _disposed;

        // 常开的追加句柄 + 常开的写入器（AutoFlush=false）。
        // 为什么不再「每行开一次 FileStream + Flush(true)」：那是每写一行就一次真实磁盘
        // fsync（毫秒级），扫描期间一批几十行日志会把 UI 线程拖成幻灯片。
        // 现在 Info 只进缓冲，Warn/Error 与 Flush/Dispose 才落盘 —— 出错信息一定在盘上，
        // 过程性信息最多丢最后几行（而且同一份内容还在内存缓冲里，界面日志不受影响）。
        private FileStream _stream;
        private StreamWriter _writer;

        private AppLogger(string filePath)
        {
            _filePath = filePath;
        }

        /// <summary>事件参数：(时间, 级别, 文本)。级别为 Info/Success/Warn/Error。</summary>
        public event Action<DateTime, string, string> LogEmitted;

        /// <summary>实际日志文件路径；不可写时为 null（此时只有内存日志）。</summary>
        public string FilePath
        {
            get
            {
                lock (_sync)
                {
                    return _fileDisabled ? null : _filePath;
                }
            }
        }

        /// <summary>创建全局日志实例（唯一入口，UI 与后台共用）。</summary>
        public static AppLogger Create()
        {
            AppPaths.EnsureDataDir();
            string path = AppPaths.DataDirWritable ? AppPaths.LogFile : null;
            return new AppLogger(path);
        }

        /// <summary>创建一个「只进内存」的实例，供自测与数据目录不可写时使用。</summary>
        public static AppLogger CreateInMemory()
        {
            return new AppLogger(null);
        }

        public void Info(string message)
        {
            Write("INFO", "Info", message, null, false);
        }

        public void Success(string message)
        {
            // 文件里没有 SUCCESS 级别（python 也没有），UI 侧靠 tag 上色
            Write("INFO", "Success", message, null, false);
        }

        public void Warn(string message)
        {
            Write("WARNING", "Warn", message, null, true);
        }

        public void Error(string message, Exception ex)
        {
            Write("ERROR", "Error", message, ex, true);
        }

        public void Error(string message)
        {
            Write("ERROR", "Error", message, null, true);
        }

        /// <summary>异常专用入口（与原版 <c>logger.exception</c> 等价：带堆栈）。</summary>
        public void Exception(string message, Exception ex)
        {
            Write("ERROR", "Error", message, ex, true);
        }

        /// <summary>
        /// 把缓冲区刷到磁盘（含内核缓冲，真实 fsync）。程序退出、切到日志窗口、
        /// 收集诊断信息之前调用 —— 平时 Info 级别的行可能还在缓冲区里。
        /// </summary>
        public void Flush()
        {
            lock (_sync)
            {
                if (_disposed || _fileDisabled || _filePath == null)
                {
                    return;
                }

                try
                {
                    FlushToDisk();
                }
                catch (Exception)
                {
                    // 刷盘失败不改变已有结论：随后的写入会走降级分支
                }
            }
        }

        /// <summary>取日志尾部若干行（诊断信息用）。优先读文件，读不到用内存缓存。</summary>
        public IList<string> Tail(int maxLines)
        {
            if (maxLines <= 0)
            {
                return new string[0];
            }

            var result = new List<string>();
            lock (_sync)
            {
                if (!_fileDisabled && _filePath != null)
                {
                    try
                    {
                        if (File.Exists(_filePath))
                        {
                            // 先把缓冲区刷出去，否则刚打的几行读不到
                            try
                            {
                                FlushToDisk();
                            }
                            catch (Exception)
                            {
                                // 刷不动也照样读（至少能拿到已落盘的部分）
                            }

                            // 必须 FileShare.ReadWrite：日志句柄常开且持有写权限，
                            // 用 File.ReadAllLines（只允许读）会直接 sharing violation
                            string[] lines = ReadAllLines(_filePath);
                            int start = Math.Max(0, lines.Length - maxLines);
                            for (int i = start; i < lines.Length; i++)
                            {
                                result.Add(lines[i]);
                            }

                            return result;
                        }
                    }
                    catch (Exception)
                    {
                        // 读日志失败就退回内存缓存，不要让「关于框」跟着崩
                    }
                }

                int memStart = Math.Max(0, _memory.Count - maxLines);
                for (int i = memStart; i < _memory.Count; i++)
                {
                    result.Add(_memory[i]);
                }
            }

            return result;
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                // 退出前必须把缓冲区落地：这里丢掉的行，事后没人能还原
                try
                {
                    FlushToDisk();
                }
                catch (Exception)
                {
                    // 盘满 / 文件被独占：日志写不出来不能反过来阻塞退出
                }

                CloseWriter();
                _disposed = true;
            }
        }

        private void Write(string level, string tag, string message, Exception ex, bool flushToDisk)
        {
            string text = message ?? string.Empty;
            DateTime now = DateTime.Now;
            var sb = new StringBuilder(160);
            sb.Append(now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            sb.Append(" [").Append(level).Append("] ").Append(text);
            if (ex != null)
            {
                sb.Append(Environment.NewLine).Append(ex);
            }

            string line = sb.ToString();

            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                AppendToFile(line, flushToDisk);
            }

            Action<DateTime, string, string> handler = LogEmitted;
            if (handler != null)
            {
                try
                {
                    handler(now, tag, text);
                }
                catch (Exception)
                {
                    // 订阅方（UI）抛异常不能反过来打死打日志的调用点
                }
            }
        }

        /// <summary>追加一行。<paramref name="flushToDisk"/> 只对 Warn/Error 为 true（见类注释）。</summary>
        private void AppendToFile(string line, bool flushToDisk)
        {
            if (_fileDisabled || _filePath == null)
            {
                RememberInMemory(line);
                return;
            }

            try
            {
                EnsureWriter();

                // 长度按 UTF-8 字节算（_currentLength 以字节为单位，和中文字符数不是一回事）
                int size = LogEncoding.GetByteCount(line) + 2; // +2 = CRLF
                if (_currentLength + size > MaxBytes)
                {
                    Rotate();
                    // 轮转成功 → 换到新文件；失败 → 回到原文件继续追加。
                    // 两种情况都得重新拿句柄（Rotate 里已经关掉了）
                    EnsureWriter();
                }

                _writer.Write(line);
                _writer.Write("\r\n");
                _currentLength += size;

                if (flushToDisk)
                {
                    FlushToDisk();
                }
            }
            catch (Exception)
            {
                // 磁盘满 / 无权限 / 文件被独占：静默降级为内存日志（只做一次）
                _fileDisabled = true;
                CloseWriter();
                RememberInMemory(line);
            }
        }

        /// <summary>
        /// 确保常开的追加句柄与写入器就绪（幂等）。<c>AutoFlush=false</c>：
        /// 逐行落盘才是老实现的主要开销，见字段注释。
        /// </summary>
        private void EnsureWriter()
        {
            if (_writer != null)
            {
                return;
            }

            string dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            // FileShare.ReadWrite：允许记事本/别的排查工具同时打开，不会把写入挡住
            var stream = new FileStream(_filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            // leaveOpen 显式传 false：不依赖「这个构造重载默认会关流」这个隐含契约，
            // CloseWriter 只 Dispose writer 就能连 FileStream 一起关掉，行为写在参数里
            var writer = new StreamWriter(stream, LogEncoding, 1024, false);
            writer.AutoFlush = false;

            _stream = stream;
            _writer = writer;

            // 首次打开时对齐真实文件长度；轮转成功后这里是新文件的 0 长度；
            // 轮转失败重开原文件时 _currentLength 已经是对的（>= 0），不会被覆盖
            if (_currentLength < 0)
            {
                _currentLength = stream.Length;
            }
        }

        /// <summary>把缓冲区刷到磁盘（先刷 StreamWriter，再对 FileStream 做真实 fsync）。</summary>
        private void FlushToDisk()
        {
            StreamWriter writer = _writer;
            FileStream stream = _stream;
            if (writer == null || stream == null)
            {
                return;
            }

            writer.Flush();
            stream.Flush(true);
        }

        /// <summary>关掉并丢弃当前句柄（不抛异常）。轮转与降级时用。</summary>
        private void CloseWriter()
        {
            StreamWriter writer = _writer;
            _writer = null;
            _stream = null;
            if (writer == null)
            {
                return;
            }

            try
            {
                // leaveOpen=false 的构造重载会顺带关掉 FileStream
                writer.Dispose();
            }
            catch (Exception)
            {
                // 关不掉也只能算了：字段已清空，下次会重新开
            }
        }

        /// <summary>
        /// 轮转：<c>app.log</c> → <c>app.log.1</c>（最多留一份）。
        /// <para>
        /// 必须先关句柄再 <c>File.Move</c>：Windows 上移动一个仍被本进程打开的文件会
        /// sharing violation，于是轮转就永远失败、日志无界增长。
        /// </para>
        /// </summary>
        private void Rotate()
        {
            try
            {
                FlushToDisk();
            }
            catch (Exception)
            {
                // 刷不动也要继续，不然轮转永远卡住
            }

            CloseWriter();

            try
            {
                string archive = _filePath + ".1";
                if (File.Exists(archive))
                {
                    File.Delete(archive);
                }

                if (File.Exists(_filePath))
                {
                    File.Move(_filePath, archive);
                }

                _currentLength = 0;
            }
            catch (Exception)
            {
                // 轮转失败（旧归档被别的进程按住）→ 继续往原文件追加，宁可文件变大也别丢日志。
                // **绝不**把 _currentLength 归零：归零就等于「再攒满 512KB 才重试一次」，
                // 而每次重试都失败，文件于是无界增长。保持原值 = 下次写入继续尝试轮转。
            }
        }

        /// <summary>按 FileShare.ReadWrite 读全部行（与常开的写句柄兼容）。</summary>
        private static string[] ReadAllLines(string path)
        {
            var lines = new List<string>();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(stream, LogEncoding))
            {
                string line;
                // 逐行读而不是一次 ReadToEnd：日志最多 512KB，逐行读内存占用更可控，
                // 也不会因为末尾没有换行而多出一个空行
                while ((line = reader.ReadLine()) != null)
                {
                    lines.Add(line);
                }
            }

            return lines.ToArray();
        }

        private void RememberInMemory(string line)
        {
            _memory.Add(line.Replace("\r\n", " ⏎ "));
            while (_memory.Count > MemoryCap)
            {
                _memory.RemoveAt(0);
            }
        }
    }
}
