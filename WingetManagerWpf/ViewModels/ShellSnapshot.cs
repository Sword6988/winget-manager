using System;

namespace WingetManagerWpf.ViewModels
{
    /// <summary>
    /// 页面渲染需要的「只读快照」。
    /// <para>
    /// 页面不持有 <see cref="MainViewModel"/>：它只该知道自己要显示的数值与文案，
    /// 不该能反过来调业务方法。外壳在导航时（以及计数变化时）生成一份快照递给页面，
    /// 页面 <c>Update</c> 一次就完成渲染。这样页面与 ViewModel 的耦合面收在一个
    /// 纯数据类上，控制台自测也能直接构造快照断言文案。
    /// </para>
    /// </summary>
    public sealed class ShellSnapshot
    {
        /// <summary>已安装总数。</summary>
        public int TotalCount { get; set; }

        /// <summary>可自动重装数（清单里能匹配到 winget 包）。</summary>
        public int ReinstallableCount { get; set; }

        /// <summary>软件组数量。</summary>
        public int SoftwareCount { get; set; }

        /// <summary>运行库组数量。</summary>
        public int DependencyCount { get; set; }

        /// <summary>不支持自动重装的数量。</summary>
        public int UnsupportedCount { get; set; }

        /// <summary>当前勾选数。</summary>
        public int SelectedCount { get; set; }

        /// <summary>元数据缓存条目数（设置页「清理缓存」用）。</summary>
        public int CacheCount { get; set; }

        /// <summary>winget 版本；空表示未探测到。</summary>
        public string WingetVersion { get; set; }

        /// <summary>winget 可执行文件路径；空表示未找到。</summary>
        public string WingetExe { get; set; }

        /// <summary>探测失败时的原因（<see cref="WingetExe"/> 为空时才有意义）。</summary>
        public string WingetError { get; set; }

        /// <summary>数据目录（勾选 / 缓存 / 设置都在这）。</summary>
        public string DataDir { get; set; }

        /// <summary>默认导出目录。</summary>
        public string ExportDir { get; set; }

        /// <summary>默认导出文件完整路径（apps.json）。</summary>
        public string ExportPath { get; set; }

        /// <summary>日志文件路径。</summary>
        public string LogPath { get; set; }

        /// <summary>状态条当前文案（「就绪 · 181 项」这类）。</summary>
        public string StatusText { get; set; }

        /// <summary>标题栏副标题（上次扫描用时 / 序号）。</summary>
        public string SubTitle { get; set; }

        /// <summary>是否扫描中（决定「扫描」按钮文案与可用性）。</summary>
        public bool IsScanning { get; set; }

        /// <summary>当前**生效**的主题（不是设置里待生效的那个）。</summary>
        public AppTheme Theme { get; set; }

        /// <summary>是否找到了 winget。</summary>
        public bool HasWinget
        {
            get { return !string.IsNullOrEmpty(WingetExe); }
        }

        /// <summary>「扫描」按钮文案：扫描中变成「取消扫描」。</summary>
        public string ScanButtonText
        {
            get { return IsScanning ? "取消扫描" : "立即扫描"; }
        }

        /// <summary>概览页顶部的一句话结论，避免用户自己算。</summary>
        public string OverviewHint
        {
            get
            {
                if (!HasWinget)
                {
                    return "没有检测到 winget，暂时无法扫描。可以先看「设置与诊断」里的修复引导。";
                }

                if (TotalCount == 0)
                {
                    return "还没有扫描结果。点「立即扫描」读取这台机器上已安装的软件。";
                }

                return "已识别 " + TotalCount + " 项，其中 " + ReinstallableCount
                       + " 项可以自动重装；勾选后到「导出中心」生成恢复包。";
            }
        }
    }
}
