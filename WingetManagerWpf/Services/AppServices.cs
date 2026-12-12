using System;
using WingetManagerWpf.Core;
using WingetManagerWpf.Models;

namespace WingetManagerWpf.Services
{
    /// <summary>
    /// 应用级服务容器（组合根）。原先散落在 <c>MainWindow</c> 构造函数里的
    /// <c>new SettingsStore(...)</c> / <c>new WingetRepository(...)</c> 全部收在这里，
    /// 窗口只做「拿去用」，不再自己造依赖。
    /// <para>
    /// 为什么搬出来：视图构造函数一旦兼任组合根，任何想复用业务栈的入口（页面、自测、
    /// 将来的第二个窗口）都得先造一个 Window；而 Window 一出现就无法在控制台工程里链接源码。
    /// 这里只依赖 Core / Models / Services，**不含任何 System.Windows 引用**，
    /// 因此仍可被 <c>tests/SelfTest</c> 的通配链接直接编译。
    /// </para>
    /// <para>
    /// 依赖顺序与旧实现一致，不可颠倒：配置 → 日志 → 存储（读 settings）→ 仓储 → 缓存
    /// → 目录 → 扫描。<see cref="RuntimeCache"/> 的有效期来自配置的
    /// <see cref="AppConfig.MetadataTtlDays"/>（WPM_META_TTL_DAYS，默认 90 天，0 = 永不过期）。
    /// </para>
    /// </summary>
    public sealed class AppServices
    {
        private AppServices(AppConfig config, AppLogger log)
        {
            Config = config ?? AppConfig.CreateDefault();
            Log = log;

            SettingsStore = new SettingsStore(AppPaths.SettingsFile, log);
            Settings = SettingsStore.Load();

            SelectionStore = new SelectionStore(AppPaths.SelectionFile, log);
            Repository = new WingetRepository(Config, log);
            Cache = new RuntimeCache(AppPaths.MetadataCacheFile, log, Config.MetadataTtlDays);
            Catalog = new PackageCatalog(Config, Repository, Cache, log);
            Scan = new ScanService(Catalog, Repository, log);
        }

        /// <summary>启动配置（winget 路径 / 超时 / 各类 TTL）。</summary>
        public AppConfig Config { get; private set; }

        /// <summary>全局日志实例；UI 与 ViewModel 共用同一份，避免多份 AppLogger 争抢同一文件。</summary>
        public AppLogger Log { get; private set; }

        /// <summary>设置存储（窗口几何、上次导出目录、主题、布局档位）。</summary>
        public SettingsStore SettingsStore { get; private set; }

        /// <summary>已加载的设置快照。</summary>
        public AppSettings Settings { get; private set; }

        /// <summary>勾选持久化。</summary>
        public SelectionStore SelectionStore { get; private set; }

        /// <summary>winget 命令层。</summary>
        public IWingetRepository Repository { get; private set; }

        /// <summary>元数据判定缓存（TTL 由配置决定）。</summary>
        public RuntimeCache Cache { get; private set; }

        /// <summary>包目录（内置清单 + 元数据补全）。</summary>
        public PackageCatalog Catalog { get; private set; }

        /// <summary>扫描编排。</summary>
        public ScanService Scan { get; private set; }

        /// <summary>
        /// 建一套服务。构造过程中的异常（配置损坏已在 <c>App</c> 里兜过）由调用方处理：
        /// 组合根失败属于致命错误，应当记日志后退出，而不是留一个半初始化窗口。
        /// </summary>
        public static AppServices Create(AppConfig config, AppLogger log)
        {
            return new AppServices(config, log);
        }
    }
}
