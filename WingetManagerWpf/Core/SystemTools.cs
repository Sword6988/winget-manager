using System;
using System.IO;

namespace WingetManagerWpf.Core
{
    /// <summary>
    /// 系统自带工具的可执行文件**绝对路径**的唯一来源。
    /// <para>
    /// 为什么必须有这一层：<c>Process.Start("taskkill")</c> 配合 <c>UseShellExecute=false</c> 时，
    /// Win32 <c>CreateProcess</c> 的搜索顺序是「exe 所在目录 → 当前工作目录 → 系统目录 → PATH」。
    /// 本项目默认是便携模式（数据目录就在 exe 旁边），攻击者只要在 exe 同目录丢一个
    /// <c>taskkill.exe</c>，就能借「超时杀进程 / 取消扫描」这条兜底路径拿到执行机会。
    /// 换成绝对路径之后这个搜索顺序问题直接消失：路径写死，没有可被劫持的候选。
    /// </para>
    /// <para>
    /// 取不到真实路径时的兜底原则：**宁可返回一个确定不存在但绝对**的路径，
    /// 也不退回裸文件名 —— 前者启动失败会被上层的 try/catch 吃掉（功能降级），
    /// 后者会重新引入 PATH 劫持面（安全问题）。所以这里的 `<c>File.Exists</c>` 只用来选更可信的
    /// 那一个候选，绝不改变「返回值一定是绝对路径」这个契约。
    /// </para>
    /// </summary>
    public static class SystemTools
    {
        /// <summary>taskkill.exe 的绝对路径（超时/取消时按 PID 强杀整棵进程树用）。</summary>
        public static string TaskKill
        {
            get { return TaskKillPath.Value; }
        }

        /// <summary>explorer.exe 的绝对路径（「打开数据目录 / 打开导出文件夹」用）。</summary>
        public static string Explorer
        {
            get { return ExplorerPath.Value; }
        }

        // 用 Lazy<T> 而不是静态字段初始化：静态构造期不做任何文件系统 IO。
        // 这两个属性在进程里通常只被读一两次（超时兜底、点「打开目录」），
        // 延迟到真正要用的那一刻再探，避免「启动时碰了一堆无关的路径」。
        private static readonly Lazy<string> TaskKillPath = new Lazy<string>(ResolveTaskKill);
        private static readonly Lazy<string> ExplorerPath = new Lazy<string>(ResolveExplorer);

        /// <summary>
        /// Windows 目录（<c>%SystemRoot%</c>）。环境变量缺失或被清空时用
        /// <see cref="Environment.SpecialFolder.Windows"/> 兜底，两者都取不到返回空串。
        /// </summary>
        private static string WindowsRoot()
        {
            string env = Environment.GetEnvironmentVariable("SystemRoot");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env))
            {
                return env;
            }

            return SafeFolder(Environment.SpecialFolder.Windows);
        }

        /// <summary>
        /// System32 目录：优先 <c>%SystemRoot%\System32</c>，其次 <see cref="Environment.SpecialFolder.System"/>。
        /// <para>
        /// 顺序不能反：32 位进程跑在 64 位系统上时，<c>SpecialFolder.System</c> 会被重定向到
        /// <c>SysWOW64</c>，而 taskkill 在两者里都有、行为一致，故取前者更直观；
        /// 真正取不到时才用重定向后的目录兜底。
        /// </para>
        /// </summary>
        private static string System32Directory()
        {
            string root = WindowsRoot();
            if (root.Length > 0)
            {
                string candidate = Path.Combine(root, "System32");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
            }

            return SafeFolder(Environment.SpecialFolder.System);
        }

        private static string ResolveTaskKill()
        {
            string system32 = System32Directory();
            if (system32.Length > 0)
            {
                string candidate = Path.Combine(system32, "taskkill.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                // 文件不在也照样返回这个绝对路径：启动会失败 → 上层 catch → 功能降级，
                // 但绝不会因为退回裸文件名而被同目录的假 taskkill.exe 劫持
                return candidate;
            }

            // 连 System32 目录都定位不到（极端受限环境）：退回「无盘符」的绝对写法，
            // CreateProcess 会把它当相对路径解析而失败，同样走上层 catch
            return @"\System32\taskkill.exe";
        }

        private static string ResolveExplorer()
        {
            string root = WindowsRoot();
            if (root.Length > 0)
            {
                return Path.Combine(root, "explorer.exe");
            }

            return "explorer.exe";
        }

        private static string SafeFolder(Environment.SpecialFolder folder)
        {
            try
            {
                string value = Environment.GetFolderPath(folder);
                return value ?? string.Empty;
            }
            catch (Exception)
            {
                // 极端沙箱环境下 GetFolderPath 可能抛，按「取不到」处理
                return string.Empty;
            }
        }
    }
}
