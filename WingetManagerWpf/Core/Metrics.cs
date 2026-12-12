namespace WingetManagerWpf.Core
{
    /// <summary>
    /// 布局常量的唯一来源。XAML 里用 {x:Static core:Metrics.RowHeight} 引用，
    /// 代码里直接读 —— **禁止**在别处再写 46 / 52 / 1240 这类数字，
    /// 否则改行高会出现「列表行改了、吸顶头没改」的对不齐。
    /// 单位：尺寸是设备无关像素（96 DPI 下的 1/96 英寸），时间是毫秒。
    /// </summary>
    public static class Metrics
    {
        // ── 行 / 分组 ──
        /// <summary>列表行固定高度（v5：48→50，两行文字 + 上下各 8px 呼吸）。</summary>
        public const double RowHeight = 50;
        /// <summary>分组头高度（v5：36→40，标题与计数胶囊需要更大呼吸）。</summary>
        public const double GroupHeaderHeight = 40;
        /// <summary>吸顶分组头高度（与分组头一致，便于复用同一控件）。</summary>
        public const double StickyBarHeight = 40;
        /// <summary>吸顶头下方的渐变阴影高度。</summary>
        public const double StickyShadow = 4;

        // ── 窗口 / 布局 ──
        public const double TitleBarHeight = 48;
        /// <summary>命令条高度（v3 合并「工具条 + 分组胶囊行」后的单行）。</summary>
        public const double CommandBarHeight = 56;
        /// <summary>状态条高度（v5：32→34，11.5px 文字不再贴边）。</summary>
        public const double StatusBarHeight = 34;
        /// <summary>浮动选择条高度。</summary>
        public const double SelectionBarHeight = 48;
        /// <summary>选择条浮在列表上时要补的底部留白，否则末行永远被压住。</summary>
        public const double ListBottomPad = 64;
        /// <summary>日志抽屉高度（v6 起日志移出界面，主窗口不再使用；保留供独立日志窗口复用）。</summary>
        public const double LogDrawerHeight = 240;
        public const double BottomBarHeight = 58;
        public const double WindowWidth = 1240;
        public const double WindowHeight = 880;
        public const double MinWidth = 960;
        public const double MinHeight = 600;
        /// <summary>页面左右内边距（v3 固定 16，不再随窗宽换挡）。</summary>
        public const double PagePadding = 16;
        /// <summary>WindowChrome 的缩放边缘厚度。</summary>
        public const double ResizeEdge = 7;
        /// <summary>窄窗阈值：小于此宽度隐藏标签列与版本列。</summary>
        public const double NarrowWidth = 1080;

        // ── 布局三档（v7）：只压缩不隐藏，任何一档都能点到全部入口 ──
        /// <summary>≥ 此宽度为 Wide（默认窗宽 1240）。</summary>
        public const double LayoutWide = 1240;

        /// <summary>≥ 此宽度为 Medium；低于此值进 Compact（导航收成图标）。</summary>
        public const double LayoutMedium = 1040;

        // ── 统计卡 / 勾选框 / 版本列 ──
        public const double StatCardWidth = 104;
        public const double StatCardHeight = 70;
        public const double CheckBoxSize = 20;
        /// <summary>不可勾选行的占位宽度（20 + 11），保证名称列不错位。</summary>
        public const double CheckBoxPlaceholder = 31;
        public const double PillHeight = 20;
        public const double VersionColumnWidth = 104;

        // ── 旧版设置兼容字段（日志面板几何，界面上已无对应控件） ──
        // 日志面板已移除，但 SettingsStore / AppSettings 仍用这三个值夹取并读回
        // 旧版 settings.json 里的日志高度，删掉会破坏旧数据兼容。
        public const double LogMin = 90;
        public const double LogMax = 420;
        public const double LogDefault = 150;

        // ── 圆角 ──
        public const double CornerCard = 16;
        public const double CornerInner = 12;

        // ── 节流 / 轮询（毫秒） ──
        public const int DebounceSearchMs = 130;
        public const int DebounceSaveMs = 300;
        public const int FlashMs = 2200;
        public const int EnrichBatch = 5;
        public const int MutexRetryMax = 2;
        public const int MutexBackoffMs = 400;
        public const int PollMs = 200;
        public const int ScanTickMs = 100;
        public const int FirstScanDelayMs = 80;

        // ── 取消 / 收尾等待（毫秒） ──
        /// <summary>
        /// 取消扫描后等待「后台 winget 进程确实退出」的上限。
        /// <para>
        /// 推导：杀进程的兜底链路是 ①轮询标志 <see cref="PollMs"/>=200 ②<see cref="ProcessRunner"/>
        /// 先 <c>Kill()</c> 再等它自然退出（宽限 800ms）③等不到才起 <c>taskkill /F /T</c> 并等
        /// 1500ms ④余量 100ms 吸收调度抖动 → 200 + 800 + 1500 + 100 = 2600。
        /// </para>
        /// <para>
        /// 用法：窗口关闭 / 立刻重扫时**最多**等这么久，等不到就放弃等待。
        /// 进程此刻已被 Kill，残留概率极低；绝不能因为「要等干净」而把 UI 无限期挂住。
        /// </para>
        /// </summary>
        public const int ScanShutdownWaitMs = 2600;

        // ── 元数据核查（毫秒） ──
        /// <summary>
        /// 富化期间列表重建的合并窗口：一批改判到达后先攒这么久再重建一次列表，
        /// 避免连续几批把虚拟化列表打断成幻灯片。
        /// </summary>
        public const int EnrichCoalesceMs = 400;

        /// <summary>
        /// 两次 <c>winget show</c> 之间的呼吸间隔（**可取消**）。
        /// winget 有全局互斥：串行紧贴着起进程会让「用户在界面上点扫描」的请求排队打架，
        /// 200ms 足够让出互斥量，又不至于把 60 个包的核查拖到分钟级。
        /// </summary>
        public const int EnrichGapMs = 200;
    }
}
