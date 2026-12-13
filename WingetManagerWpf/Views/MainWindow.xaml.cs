using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WingetManagerWpf.Controls;
using WingetManagerWpf.Core;
using WingetManagerWpf.Models;
using WingetManagerWpf.Services;
using WingetManagerWpf.ViewModels;
using WingetManagerWpf.Views.Pages;

namespace WingetManagerWpf.Views
{
    /// <summary>
    /// 主窗口：组合根 + 外壳。持有全部服务实例与 ViewModel，负责把「数据折叠结果」
    /// 渲染成行控件，并实现 <see cref="IMainShell"/> 里那些必须碰 WPF 的动作。
    /// <para>
    /// 这里的代码只做四件事：布局与外观、事件转译、Dispatcher 调度、系统对话框。
    /// 任何业务判断（能不能导出、算多少项、写什么文案）都在 ViewModel 里。
    /// </para>
    /// </summary>
    public partial class MainWindow : Window, IMainShell
    {
        private readonly AppConfig _config;
        private readonly AppLogger _log;
        private readonly AppSettings _settings;
        private readonly SettingsStore _settingsStore;
        private readonly SelectionStore _selectionStore;
        private readonly IWingetRepository _repo;
        private readonly PackageCatalog _catalog;
        private readonly RuntimeCache _cache;
        private readonly ScanService _scan;
        private readonly MainViewModel _vm;
        private readonly ListPresenter _presenter = new ListPresenter();

        /// <summary>
        /// 本窗口使用的服务集合。页面与对话框从这里取依赖，不再各自 <c>new</c> 一套，
        /// 保证「一个进程一份日志 / 一份缓存 / 一份勾选」。
        /// </summary>
        public AppServices Services { get; private set; }

        // ── 计时器 ──
        private readonly DispatcherTimer _scanTimer;
        private readonly DispatcherTimer _flashTimer;
        private readonly DispatcherTimer _searchTimer;

        // ── 列表状态 ──
        private readonly Dictionary<string, PackageRowControl> _rowByKey =
            new Dictionary<string, PackageRowControl>(StringComparer.Ordinal);

        private readonly List<PackageRowControl> _flatRows = new List<PackageRowControl>();

        /// <summary>
        /// 行控件池：按包键复用，重建时不再重新膨胀 BAML。
        /// <para>
        /// 依据是 2026-12-13 真机插桩（110 行重建 96–123ms 分三段计时）：<c>new PackageRowControl()</c>
        /// 的 BAML 膨胀占 69–73ms（约七成），渲染绑定 14–21ms，挂树只有 3ms。
        /// 所以只复用实例、每轮重刷 RowModel，就能把七成成本砍掉；没必要为此上虚拟化。
        /// </para>
        /// </summary>
        private readonly Dictionary<string, PackageRowControl> _rowPool =
            new Dictionary<string, PackageRowControl>(StringComparer.Ordinal);

        /// <summary>
        /// 池容量上限，超出后按入池先后淘汰。留着多余实例是为了「清空搜索」这类
        /// 「上一轮被过滤掉、这一轮又要用」的场景能命中；代价是每个控件常驻内存。
        /// 640 覆盖到 600 个包的量级，再大宁可重建（内存换不来这点时间）。
        /// </summary>
        private const int RowPoolCapacity = 640;

        /// <summary>入池顺序（淘汰用）。</summary>
        private readonly Queue<string> _rowPoolAge = new Queue<string>();

        /// <summary>
        /// 折叠组还没实例化的行模型：折叠着不建行，展开时才填（见 <see cref="ApplySectionExpanded"/>）。
        /// 分组默认全展开，但「运行库 / winget 不支持」常被折起来，那几十行灰显行
        /// 跟着每次搜索重建一起膨胀纯属浪费。
        /// </summary>
        private readonly Dictionary<string, IList<PackageRowModel>> _pendingRows =
            new Dictionary<string, IList<PackageRowModel>>(StringComparer.Ordinal);

        /// <summary>最近一次重建用的搜索关键词：懒填充行时要拿它重画高亮。</summary>
        private string[] _lastKeywords = new string[0];

        private readonly Dictionary<string, GroupSectionControl> _sectionByTitle =
            new Dictionary<string, GroupSectionControl>(StringComparer.Ordinal);

        private readonly List<GroupSectionControl> _sectionOrder = new List<GroupSectionControl>();

        /// <summary>
        /// 列表重建耗时超过这个值才写日志：低于它的重建用户感知不到，记了只是噪音。
        /// 取 30ms 而不是 16ms（一帧）：重建后有布局 + 渲染两拍，单独一次重建 30ms 以内
        /// 叠加起来仍在「点下去有响应」的范围；超过 30ms 才值得进 app.log 供判断虚拟化。
        /// </summary>
        private const long ListRebuildLogThresholdMs = 30;

        // ── 吸顶头的 Y 表缓存（只有布局变化时才重算） ──
        private readonly List<double> _sectionTops = new List<double>();
        private readonly List<string> _sectionTitles = new List<string>();
        private bool _stickyDirty = true;

        /// <summary>吸顶头的位移变换（复用同一个实例，滚动时不制造垃圾）。</summary>
        private readonly TranslateTransform _stickyLift = new TranslateTransform(0, 0);

        private bool _relayoutPending;
        private bool _narrow;
        private bool _closing;

        /// <summary>
        /// 行右键菜单。整窗只此一份，打开时按当前行填内容（见 <c>OnRowMenuOpening</c>）。
        /// 原来是每行 new 一个 <see cref="ContextMenu"/>（95 行 = 95 个菜单 + 500 个 MenuItem），
        /// 每次整表重建都跟着重新分配一遍。
        /// </summary>
        private ContextMenu _rowMenu;

        /// <summary>是否正在等扫描收尾（防止 PushFrame 期间重入再等一遍）。</summary>
        private bool _waitingForScanShutdown;

        private bool _firstScanStarted;
        private DateTime _scanStartedUtc;

        // ── 导航（v7：5 个任务目的地） ──
        /// <summary>导航栈：记录来路，Esc 逐层返回。</summary>
        private readonly NavigationStack _nav = new NavigationStack();

        /// <summary>应用级忙闸门：导出事务期间锁导航、禁 Esc，避免切换页面丢掉弹窗上下文。</summary>
        private readonly BusyGate _busy = new BusyGate();

        private NavigationDestination _destination = NavigationDestination.Packages;

        private OverviewPage _overviewPage;
        private ExportPage _exportPage;
        private DiagnosticsPage _diagnosticsPage;
        private AboutPage _aboutPage;

        /// <summary>「更多」菜单：留着引用是为了 Esc 能先关它（①关浮层的最高优先）。</summary>
        private ContextMenu _moreMenu;

        /// <summary>
        /// 导出初始路径缓存：算一次就够（<see cref="AppPaths.DefaultExportPath"/> 会建目录）。
        /// <c>null</c> 表示「该重算了」—— 导出成功后要置空，否则界面上的路径会停在旧值。
        /// </summary>
        private string _exportPathCache;

        /// <summary>当前布局档位（三档，见 <see cref="LayoutState"/>）。</summary>
        private LayoutState _layoutState = LayoutState.Wide;

        /// <summary>
        /// 兼容入口：把「自己建一套服务」的老行为保留下来（旧调用点、手工调试都能用），
        /// 内部直接把活交给 <see cref="AppServices"/>，不再重复一遍依赖顺序。
        /// </summary>
        public MainWindow(AppConfig config, AppLogger log)
            : this(AppServices.Create(config, log))
        {
        }

        /// <summary>
        /// 正式入口：服务由 <see cref="AppServices"/> 在 <c>App.OnStartup</c> 里建好再传进来。
        /// <para>
        /// 这样窗口不再兼任组合根：同一套服务可以被页面、自测替身复用，
        /// 而窗口只负责「布局与外观、事件转译、Dispatcher 调度、系统对话框」四件事。
        /// </para>
        /// </summary>
        public MainWindow(AppServices services)
        {
            if (services == null)
            {
                throw new ArgumentNullException("services");
            }

            _config = services.Config;
            _log = services.Log;
            _settingsStore = services.SettingsStore;
            _settings = services.Settings;
            _selectionStore = services.SelectionStore;
            _repo = services.Repository;
            _cache = services.Cache;
            _catalog = services.Catalog;
            _scan = services.Scan;
            Services = services;

            InitializeComponent();

            // v6：日志不再进界面，但仍要先订阅 AppLogger —— ViewModel 构造里那几条
            // （「已恢复上次的分组筛选」等）也要参与警告/错误计数，否则启动期的警告会漏掉
            if (_log != null)
            {
                _log.LogEmitted += OnLogEmitted;
            }

            _vm = new MainViewModel(_log, _repo, _catalog, _cache, _scan, _selectionStore, _settings, this);
            _vm.CountsInvalidated += OnCountsInvalidated;
            _vm.StateChanged += OnStateChanged;

            // 筛选变化只会改文案（不触发计数/状态事件），所以底栏要直接跟 StatusText 走；
            // flash 生效期间不覆盖，否则提示会被瞬间冲掉
            _vm.PropertyChanged += OnViewModelPropertyChanged;

            _scanTimer = new DispatcherTimer(DispatcherPriority.Normal);
            _scanTimer.Interval = TimeSpan.FromMilliseconds(Metrics.ScanTickMs);
            _scanTimer.Tick += OnScanTick;

            _flashTimer = new DispatcherTimer(DispatcherPriority.Normal);
            _flashTimer.Interval = TimeSpan.FromMilliseconds(Metrics.FlashMs);
            _flashTimer.Tick += OnFlashTick;

            _searchTimer = new DispatcherTimer(DispatcherPriority.Normal);
            _searchTimer.Interval = TimeSpan.FromMilliseconds(Metrics.DebounceSearchMs);
            _searchTimer.Tick += OnSearchTick;

            ApplyStaticText();
            BuildSegments();
            WireEvents();
            InitShell();
            RestoreWindowGeometry();

            Loaded += OnLoaded;
            SizeChanged += OnSizeChanged;
            Closing += OnClosing;
            PreviewKeyDown += OnPreviewKeyDown;

            RefreshAll();
        }

        // ══════════════════════════ 导航（v7） ══════════════════════════

        /// <summary>
        /// 建立五个目的地。清单页就是窗口本身的内容区（不搬家），
        /// 其余四个是 <see cref="PagesHost"/> 里按需切换的 UserControl。
        /// <para>
        /// 页面只通过事件向外说「用户想干什么」，不持有 ViewModel：
        /// 依赖方向永远是 外壳 → 页面，页面 → 事件。
        /// </para>
        /// </summary>
        private void InitShell()
        {
            _overviewPage = new OverviewPage();
            _overviewPage.ScanRequested += TriggerScan;
            _overviewPage.GoPackagesRequested += delegate { NavigateTo(NavigationDestination.Packages); };
            _overviewPage.GoExportRequested += delegate { NavigateTo(NavigationDestination.Export); };
            _overviewPage.GuideRequested += delegate { ShowWingetGuide(_config.WingetError); };

            _exportPage = new ExportPage();
            _exportPage.ExportRequested += OpenExportDialog;
            _exportPage.GoSelectRequested += delegate { NavigateTo(NavigationDestination.Packages); };
            _exportPage.OpenExportDirRequested += delegate { OpenFolder(AppPaths.ExportDir, "导出目录"); };

            _diagnosticsPage = new DiagnosticsPage(Services);
            _diagnosticsPage.GuideRequested += delegate { ShowWingetGuide(_config.WingetError); };
            _diagnosticsPage.OpenDataDirRequested += OpenDataDir;
            _diagnosticsPage.OpenLogRequested += OpenLogFile;
            _diagnosticsPage.CopyDiagnosticsRequested += CopyDiagnostics;
            _diagnosticsPage.CacheCleared += delegate { Flash("已清理元数据缓存，下次扫描会重新判定"); };

            _aboutPage = new AboutPage();
            _aboutPage.CopyDiagnosticsRequested += CopyDiagnostics;
            _aboutPage.OpenLogRequested += OpenLogFile;

            Nav.DestinationSelected += NavigateTo;
            _busy.Changed += OnBusyChanged;

            // 起始态：清单页。不 push，避免用户第一次按 Esc 就「返回」到一个空来路
            ApplyDestination(NavigationDestination.Packages, false);
        }

        /// <summary>导航到某个目的地（用户点击 / 快捷键 / 页面内跳转都走这里）。</summary>
        private void NavigateTo(NavigationDestination destination)
        {
            ApplyDestination(destination, true);
        }

        private void ApplyDestination(NavigationDestination destination, bool push)
        {
            // 忙碌中拒绝切换：导出对话框是模态的，切页会让用户以为「导出还在后台跑」
            if (_busy.IsBusy && destination != _destination)
            {
                Flash("正在导出，完成后再切换页面");
                Nav.SyncTo(_destination);
                return;
            }

            if (push && destination != _destination)
            {
                _nav.Navigate(new NavigationRequest(destination));
            }

            _destination = destination;

            bool packages = destination == NavigationDestination.Packages;
            CommandBar.Visibility = packages ? Visibility.Visible : Visibility.Collapsed;
            ListSession.Visibility = packages ? Visibility.Visible : Visibility.Collapsed;
            PagesHost.Visibility = packages ? Visibility.Collapsed : Visibility.Visible;

            if (!packages)
            {
                PagesHost.Content = PageFor(destination);
                RefreshPage(destination);
            }

            Nav.SyncTo(destination);

            // 切走后吸顶头的位置表失效：回到清单页时不能沿用旧坐标
            _stickyDirty = true;
        }

        private object PageFor(NavigationDestination destination)
        {
            switch (destination)
            {
                case NavigationDestination.Overview:
                    return _overviewPage;
                case NavigationDestination.Export:
                    return _exportPage;
                case NavigationDestination.Diagnostics:
                    return _diagnosticsPage;
                case NavigationDestination.About:
                    return _aboutPage;
                default:
                    return _overviewPage;
            }
        }

        /// <summary>按当前快照刷新某一页。四个页面都只吃这一份数据。</summary>
        private void RefreshPage(NavigationDestination destination)
        {
            ShellSnapshot snapshot = BuildSnapshot();

            switch (destination)
            {
                case NavigationDestination.Overview:
                    if (_overviewPage != null)
                    {
                        _overviewPage.Update(snapshot);
                    }

                    break;
                case NavigationDestination.Export:
                    if (_exportPage != null)
                    {
                        _exportPage.Update(snapshot);
                    }

                    break;
                case NavigationDestination.Diagnostics:
                    if (_diagnosticsPage != null)
                    {
                        _diagnosticsPage.Update(snapshot);
                    }

                    break;
                case NavigationDestination.About:
                    if (_aboutPage != null)
                    {
                        _aboutPage.Refresh();
                    }

                    break;
            }
        }

        /// <summary>当前可见页跟着数据变（扫描中 / 勾选变化 / winget 状态变化）。</summary>
        private void RefreshActivePage()
        {
            if (_destination == NavigationDestination.Packages || PagesHost.Visibility != Visibility.Visible)
            {
                return;
            }

            RefreshPage(_destination);
        }

        private ShellSnapshot BuildSnapshot()
        {
            if (_exportPathCache == null)
            {
                _exportPathCache = ResolveExportInitialPath();
            }

            var snapshot = new ShellSnapshot();
            snapshot.TotalCount = _vm.TotalCount;
            snapshot.ReinstallableCount = _vm.ReinstallableCount;
            snapshot.SoftwareCount = _vm.SoftwareCount;
            snapshot.DependencyCount = _vm.DependencyCount;
            snapshot.UnsupportedCount = _vm.UnsupportedCount;
            snapshot.SelectedCount = _vm.SelectedCount;
            snapshot.CacheCount = _cache != null ? _cache.Count : 0;
            snapshot.WingetVersion = _vm.WingetVersion;
            snapshot.WingetExe = _config.WingetExe;
            snapshot.WingetError = _config.WingetError;
            snapshot.DataDir = AppPaths.DataDir;
            snapshot.ExportDir = AppPaths.ExportDir;
            snapshot.ExportPath = _exportPathCache;
            snapshot.LogPath = _log != null ? _log.FilePath : null;
            snapshot.StatusText = _vm.StatusText;
            snapshot.SubTitle = _vm.SubTitle;
            snapshot.IsScanning = _vm.State == ViewState.Scanning;
            return snapshot;
        }

        private void TriggerScan()
        {
            if (_vm.State == ViewState.Scanning)
            {
                Flash(Strings.FlashScanningBusy);
                return;
            }

            _vm.ExecuteScanOrCancel();
        }

        /// <summary>导出期间锁导航（并让状态文案说明原因）。</summary>
        private void OnBusyChanged(object sender, EventArgs e)
        {
            Nav.SetLocked(_busy.IsBusy);
            Nav.SetBusyHint(_busy.IsBusy);
        }

        /// <summary>复制诊断信息（与「关于」里的那段同源，路径已脱敏）。</summary>
        private void CopyDiagnostics()
        {
            CopyToClipboard(BuildDiagnosticText());
            Flash("已复制诊断信息，可直接贴给别人排查");
        }

        /// <summary>用资源管理器打开任意目录（数据目录与导出目录共用）。</summary>
        private void OpenFolder(string path, string label)
        {
            if (string.IsNullOrEmpty(path))
            {
                Flash("路径为空，无法打开");
                return;
            }

            try
            {
                Directory.CreateDirectory(path);

                var startInfo = new System.Diagnostics.ProcessStartInfo();
                startInfo.FileName = SystemTools.Explorer;
                startInfo.Arguments = "\"" + path + "\"";
                startInfo.UseShellExecute = true;
                System.Diagnostics.Process.Start(startInfo);
            }
            catch (Exception ex)
            {
                if (_log != null)
                {
                    _log.Warn("打开" + label + "失败：" + ex.Message);
                }

                Flash("打开" + label + "失败：" + ex.Message);
            }
        }

        /// <summary>
        /// Esc 的第一优先级：关掉当前浮层（行右键菜单 / 更多菜单）。返回是否关掉了什么。
        /// <para>
        /// 必须先关浮层再谈清搜索：「有菜单开着时按 Esc」在用户心里就是「关掉这个菜单」，
        /// 顺手把搜索词也清了会让人莫名其妙。
        /// </para>
        /// </summary>
        private bool CloseOpenOverlay()
        {
            if (_rowMenu != null && _rowMenu.IsOpen)
            {
                _rowMenu.IsOpen = false;
                return true;
            }

            if (_moreMenu != null && _moreMenu.IsOpen)
            {
                _moreMenu.IsOpen = false;
                return true;
            }

            return false;
        }

        // ══════════════════════════ 初始化 ══════════════════════════

        private void ApplyStaticText()
        {
            Title = Strings.WindowTitle;
            AppTitleText.Text = Strings.WindowTitle;
            TagText.Text = Strings.AppTag;

            SearchPlaceholder.Text = Strings.SearchPlaceholder;
            SearchBox.ToolTip = Strings.SearchPlaceholder;

            ScanButton.Content = Strings.ButtonScan;
            ExportButton.Content = Strings.ButtonExport;
            InvertButton.Content = Strings.ButtonInvert;
            ClearSelectionButton.Content = Strings.ButtonClearSelection;

            MinimizeButton.ToolTip = "最小化";
            MaximizeButton.ToolTip = "最大化";
            CloseWindowButton.ToolTip = "关闭";

            SubtitleText.Text = Strings.StatusBoot;
            StatusLabel.Text = Strings.StatusBoot;

            InitV3Chrome();
        }

        private void WireEvents()
        {
            ScanButton.Command = _vm.ScanOrCancelCommand;
            ExportButton.Command = _vm.ExportCommand;

            // 浮动选择条上的两个次级动作：只在这一条可见时才有意义（有勾选），
            // 所以不走 ViewModel 的 RelayCommand，直接接在这里。
            // 语义必须与 Ctrl+I / Ctrl+Shift+A 完全一致，否则同名的两个入口会给出两种结果。
            InvertButton.Click += delegate { InvertVisible(); };
            ClearSelectionButton.Click += delegate { ClearAllSelection(); };

            SearchBox.TextChanged += OnSearchTextChanged;
            ClearSearchButton.Click += OnClearSearchClick;

            MinimizeButton.Click += delegate { WindowState = WindowState.Minimized; };
            MaximizeButton.Click += delegate { ToggleMaximize(); };
            CloseWindowButton.Click += delegate { Close(); };

            EmptyPanel.ClearRequested += delegate
            {
                SearchBox.Clear();
                _vm.ClearFilters();
                SetView(PackageViewMode.All);
            };

            StickyHeader.RenderTransform = _stickyLift;
            StickyHeader.JumpRequested += delegate { ScrollToGroup(StickyHeader.GroupTitle); };

            // 行右键菜单挂在列表容器上（唯一一份），由 OnRowMenuOpening 按当前行填内容
            _rowMenu = new ContextMenu();
            SectionsHost.ContextMenu = _rowMenu;
            SectionsHost.ContextMenuOpening += OnRowMenuOpening;
        }

        private void RestoreWindowGeometry()
        {
            double minWidth = Metrics.MinWidth;
            double minHeight = Metrics.MinHeight;

            if (_settings.WindowWidth > minWidth)
            {
                Width = _settings.WindowWidth;
            }

            if (_settings.WindowHeight > minHeight)
            {
                Height = _settings.WindowHeight;
            }

            if (_settings.HasWindowPosition)
            {
                double left = _settings.WindowX;
                double top = _settings.WindowY;

                // 虚拟屏（全部显示器并集）校验：副屏被拔掉后 settings 里的旧坐标
                // 可能整个落在屏幕外，窗口就「消失」了 —— 与虚拟屏完全不相交时
                // 放弃坐标，回落 WindowStartupLocation=CenterScreen 系统居中
                double virtualLeft = SystemParameters.VirtualScreenLeft;
                double virtualTop = SystemParameters.VirtualScreenTop;
                double virtualRight = virtualLeft + SystemParameters.VirtualScreenWidth;
                double virtualBottom = virtualTop + SystemParameters.VirtualScreenHeight;

                bool intersects =
                    left < virtualRight && left + Width > virtualLeft &&
                    top < virtualBottom && top + Height > virtualTop;

                if (intersects)
                {
                    // 部分越界（只露出一个角）：推回虚拟屏内，保证标题栏够得着
                    if (left + Width > virtualRight)
                    {
                        left = virtualRight - Width;
                    }

                    if (left < virtualLeft)
                    {
                        left = virtualLeft;
                    }

                    if (top + Height > virtualBottom)
                    {
                        top = virtualBottom - Height;
                    }

                    if (top < virtualTop)
                    {
                        top = virtualTop;
                    }

                    Left = left;
                    Top = top;
                    WindowStartupLocation = WindowStartupLocation.Manual;
                }
            }

            if (_settings.Maximized)
            {
                // 在 Loaded 之前设 WindowState 会被 WPF 重置，故延后一帧
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
                {
                    WindowState = WindowState.Maximized;
                }));
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_firstScanStarted)
            {
                return;
            }

            _firstScanStarted = true;

            // 首扫延后 80ms：让窗口先画出来，用户看到的是「正在扫描」而不是一个白框
            var delay = new DispatcherTimer(DispatcherPriority.Normal);
            delay.Interval = TimeSpan.FromMilliseconds(Metrics.FirstScanDelayMs);
            delay.Tick += delegate
            {
                delay.Stop();
                _vm.ExecuteScanOrCancel();
            };
            delay.Start();
        }

        // ══════════════════════════ ViewModel 事件 ══════════════════════════

        private void OnStateChanged(ViewState state)
        {
            if (state == ViewState.Scanning)
            {
                _scanStartedUtc = DateTime.UtcNow;
                _scanTimer.Start();

                // 徽章口径 = 「本轮扫描期间出现的警告/错误」。每次开扫清零，
                // 否则上一次的警告会一直挂在状态条上，永远消不掉
                ResetLogCounters();
            }
            else
            {
                _scanTimer.Stop();
            }

            ScanButton.Content = _vm.ScanButtonText;
            SearchBox.IsEnabled = _vm.IsSearchEnabled;
            ScanProgress.IsActive = state == ViewState.Scanning;

            RefreshAll();
        }

        private void OnCountsInvalidated()
        {
            RefreshAll();
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e == null || !string.Equals(e.PropertyName, "StatusText", StringComparison.Ordinal))
            {
                return;
            }

            if (!_flashTimer.IsEnabled)
            {
                StatusLabel.Text = _vm.StatusText;
            }
        }

        /// <summary>把 ViewModel 的当前状态刷到界面上（计数、文案、空态、分段器、分组头）。</summary>
        private void RefreshAll()
        {
            SubtitleText.Text = _vm.SubTitle;

            SelectedCountText.Text = _vm.SelectedCount.ToString();
            SelectedSuffixText.Text = _vm.SelectedSuffixText;

            if (!_flashTimer.IsEnabled)
            {
                StatusLabel.Text = _vm.StatusText;
            }

            UpdateSegments();
            UpdateViewSegments();
            UpdateSelectionBar();
            UpdateStatusChrome();
            UpdateSectionHeaders();
            UpdateEmptyPanel();
            UpdateSkeleton();

            // 计数 / 扫描态 / winget 状态变化时，正在看的那个目的地页面也要跟着变
            // （例如导出中：导出页的按钮要禁用；扫描完：概览的四个数字要更新）
            RefreshActivePage();
        }

        private void UpdateSectionHeaders()
        {
            for (int i = 0; i < _sectionOrder.Count; i++)
            {
                GroupSectionControl control = _sectionOrder[i];
                string title = control.Header.GroupTitle;
                CountGroupSelection(title, out int selected, out int selectable);
                control.Header.Bind(title, selected, selectable, _vm.IsGroupExpanded(title),
                                    !string.Equals(title, Groups.Unsupported, StringComparison.Ordinal));
                ApplySectionExpanded(control, _vm.IsGroupExpanded(title));
            }
        }

        /// <summary>
        /// 某个分组头要显示的「已勾选 / 可勾选」。
        /// <para>
        /// 走 <see cref="VisibilityQuery"/>（分组 = 本组，其余条件取当前搜索词与视图三态）：
        /// 这样分组头的数字与它下面**真实可见的行数**一致。之前这里不带搜索/视图条件，
        /// 搜索到 3 行时组头仍写 12/20，刷新一次就跳回全量。
        /// </para>
        /// </summary>
        private void CountGroupSelection(string group, out int selected, out int selectable)
        {
            selected = 0;
            selectable = 0;

            VisibilityQuery query = _vm.BuildVisibilityQuery(group);
            IList<Package> packages = _vm.Packages;
            for (int i = 0; i < packages.Count; i++)
            {
                Package package = packages[i];
                if (package == null || !package.Reinstallable)
                {
                    continue;
                }

                if (!query.Matches(package))
                {
                    continue;
                }

                selectable++;
                if (_vm.IsChecked(package.Key))
                {
                    selected++;
                }
            }
        }

        private void UpdateSkeleton()
        {
            Skeleton.Visibility = _vm.ShowSkeleton ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateEmptyPanel()
        {
            bool showClear;
            string message = BuildEmptyMessage(out showClear);

            if (message == null)
            {
                EmptyPanel.HidePanel();
            }
            else
            {
                EmptyPanel.ShowMessage(message, showClear);
            }

            if (_vm.ShowSkeleton || message != null)
            {
                StickyHeader.Visibility = Visibility.Collapsed;
            }
            else
            {
                _stickyDirty = true;
            }
        }

        private string BuildEmptyMessage(out bool showClearButton)
        {
            showClearButton = false;

            if (_vm.ShowSkeleton)
            {
                return null;
            }

            if (_vm.State == ViewState.NoWinget)
            {
                return Strings.EmptyNoWinget;
            }

            if (_vm.State == ViewState.ScanFailed)
            {
                return Strings.EmptyScanFailed;
            }

            if (_vm.State == ViewState.Cancelled)
            {
                return Strings.EmptyCancelled;
            }

            if (_vm.State == ViewState.Scanning)
            {
                return null;
            }

            if (_vm.MatchedCount > 0)
            {
                return null;
            }

            showClearButton = true;

            string keyword = (SearchBox.Text ?? string.Empty).Trim();
            string category = _vm.ActiveCategory;

            if (_vm.TotalCount == 0)
            {
                showClearButton = false;
                return Strings.EmptyNoResult;
            }

            if (_vm.ViewMode == PackageViewMode.Selected
                && string.Equals(category, Groups.Unsupported, StringComparison.Ordinal))
            {
                return Strings.EmptyOnlySelectedUnsupported;
            }

            if (_vm.ViewMode == PackageViewMode.Selected && category.Length > 0)
            {
                return Strings.EmptyOnlySelectedInGroup(category);
            }

            if (_vm.ViewMode == PackageViewMode.Selected && keyword.Length == 0)
            {
                return Strings.EmptyViewSelected;
            }

            if (_vm.ViewMode == PackageViewMode.Unselected)
            {
                // 「未选」为空不是错误，是任务完成——文案必须这么说，否则用户以为筛坏了
                if (keyword.Length > 0 || category.Length > 0)
                {
                    return Strings.EmptyViewUnselectedInScope(category.Length > 0 ? category : keyword);
                }

                return Strings.EmptyViewUnselected;
            }

            if (keyword.Length > 0 && category.Length > 0)
            {
                return Strings.EmptyNoSearchResultInGroup(category, keyword);
            }

            if (keyword.Length > 0)
            {
                return Strings.EmptyNoSearchResult(keyword);
            }

            if (category.Length > 0)
            {
                return Strings.EmptyCategoryNoSoftware;
            }

            return Strings.EmptyNoResult;
        }

        // ══════════════════════════ 列表渲染 ══════════════════════════

        private void ScheduleRelayout()
        {
            if (_relayoutPending || _closing)
            {
                return;
            }

            _relayoutPending = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(RebuildList));
        }

        private void RebuildList()
        {
            _relayoutPending = false;
            if (_closing)
            {
                return;
            }

            // 计时只为回答一个问题：这个「全量实例化 + 重新绑定」的路径到底慢不慢，
            // 值不值得上虚拟化（见 docs/UI-REDESIGN-v7.md §11/S3 的延后决定）。
            // 调用频率是每次搜索防抖/筛选/勾选，逐次打日志会把 app.log 冲成噪音，
            // 所以只在 ≥30ms（可能被感知的一档）时记一行；正常规模下日志里应该是空的。
            var rebuildClock = System.Diagnostics.Stopwatch.StartNew();

            string[] keywords = _vm.HighlightKeywords;

            // S2：列表渲染改走「可绑定模型树」——ListPresenter 用同一条可见谓词把
            // 数据折叠成 GroupRowModels（含 GroupHeaderModel + 每行 PackageRowModel），
            // 再由控件依赖属性 RowModel / HeaderModel 直接绑定。模型是数据源，
            // 控件实例字典照旧保留给吸顶头 / 就地折叠 / 焦点 / 右键菜单用。
            IList<GroupRowModels> groups = _presenter.BuildRowModels(
                _vm.Packages, _vm.BuildVisibilityQuery(), _vm.BuildExpandedMap());

            // 池里的实例先摘下来：分组块每轮都新建（只有 3~5 个，代价可忽略），
            // 但一个控件不能同时挂在两个父容器上。
            DetachPooledRows();

            _rowByKey.Clear();
            _flatRows.Clear();
            _sectionByTitle.Clear();
            _sectionOrder.Clear();
            _sectionTops.Clear();
            _sectionTitles.Clear();
            _pendingRows.Clear();
            SectionsHost.Children.Clear();
            _lastKeywords = keywords;

            for (int i = 0; i < groups.Count; i++)
            {
                GroupRowModels group = groups[i];
                GroupHeaderModel header = group.Header;
                var control = new GroupSectionControl();

                control.Header.HeaderModel = header;

                string capturedTitle = header.Title;
                GroupSectionControl capturedSection = control;
                control.Header.ToggleRequested += delegate { ToggleGroupInPlace(capturedTitle, capturedSection); };
                control.Header.GroupActionRequested += delegate(object s, GroupActionEventArgs args)
                {
                    // 只有「减少勾选」的方向才留快照：整组取消是一次点掉几十个勾，误点多发
                    if (!args.Select)
                    {
                        BeginUndo("已取消勾选「" + capturedTitle + "」整组");
                    }

                    _vm.SelectGroup(capturedTitle, args.Select);
                };

                control.SetExpanded(header.Expanded);
                if (header.Expanded)
                {
                    FillSection(control, group.Rows, keywords);
                }
                else
                {
                    // 折叠着不建行：模型暂存，展开那一刻才实例化
                    _pendingRows[header.Title] = group.Rows;
                }

                SectionsHost.Children.Add(control);

                _sectionByTitle[header.Title] = control;
                _sectionOrder.Add(control);
                _sectionTitles.Add(header.Title);
            }

            // 索引统一按「分组顺序 + 组内顺序」重排：懒填充/复用后哈希表里的顺序
            // 与视觉顺序已经不一致，键盘上下导航会跳序。
            ReindexRows();
            PruneRowPool();

            _stickyDirty = true;
            UpdateStickyHeader();
            UpdateEmptyPanel();

            rebuildClock.Stop();
            if (_log != null && rebuildClock.ElapsedMilliseconds >= ListRebuildLogThresholdMs)
            {
                _log.Info(Strings.LogListRebuild(rebuildClock.ElapsedMilliseconds, _flatRows.Count));
            }
        }

        /// <summary>
        /// 就地折叠/展开：只改行容器的可见性和折叠三角的角度，一个控件都不重建。
        /// 点分组头是这个列表里最高频的动作之一，走整表重建（95 行 UserControl 重新实例化 + 重新绑定）
        /// 会让人明显感觉到「点下去要等一下才动」。
        /// </summary>
        private void ToggleGroupInPlace(string title, GroupSectionControl section)
        {
            if (section == null)
            {
                return;
            }

            bool expanded = _vm.ToggleGroup(title);
            section.Header.SetExpandedVisual(expanded);
            ApplySectionExpanded(section, expanded);

            // 折叠会改变其后所有分组的 Y 位置，吸顶头的位置表必须重算；
            // 但此刻还没重新布局，读到的仍是旧坐标——等这一帧的布局跑完再算。
            _stickyDirty = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                _stickyDirty = true;
                UpdateStickyHeader();
            }));
        }

        /// <summary>
        /// 建一个行控件并接好事件 —— **每个包只建一次**，之后靠 <see cref="_rowPool"/> 复用。
        /// <para>
        /// 事件处理器刻意读 <c>self.RowModel</c> 而不是捕获某个具体的包：控件复用后同一个
        /// 实例会先后承载不同的包，捕获旧包就会变成「点这一行、勾了那一行」。
        /// </para>
        /// </summary>
        private PackageRowControl CreateRowShell()
        {
            var row = new PackageRowControl();
            PackageRowControl self = row;

            row.ToggleRequested += delegate
            {
                PackageRowModel model = self.RowModel;
                if (model == null)
                {
                    return;
                }

                Package package = model.Package;
                string key = model.Key;

                // 整行可点的代价是误触：取消勾选前留一份快照，供「撤销」与 Ctrl Z 回退
                if (_vm.IsChecked(key))
                {
                    BeginUndo("已取消勾选「" + (package.Name ?? package.PackageIdentifier) + "」");
                }

                _vm.ToggleRow(package);

                // ViewModel 是唯一真相：勾选表更新后回写行控件，
                // 避免「复选框自己翻了、内存里没翻」的两套状态
                bool nowChecked = _vm.IsChecked(key);
                self.ApplyCheckedState(nowChecked);

                // 模型投影与 VM 同步：下次从模型重渲染不会把勾选态读回旧值
                model.IsChecked = nowChecked;
            };

            row.CopyRequested += delegate
            {
                PackageRowModel model = self.RowModel;
                if (model != null)
                {
                    CopyPackageId(model.Package);
                }
            };

            // 右键菜单不挂在行上：整窗共用 SectionsHost 的那一份，见 OnRowMenuOpening
            return row;
        }

        /// <summary>取一行：池里有就复用，没有才建；随后把模型与两个展示态刷一遍。</summary>
        private PackageRowControl GetOrCreateRow(PackageRowModel model, string[] keywords)
        {
            PackageRowControl row;
            if (!_rowPool.TryGetValue(model.Key, out row))
            {
                row = CreateRowShell();
                _rowPool[model.Key] = row;
                _rowPoolAge.Enqueue(model.Key);
            }

            // S2：行控件的数据入口是 RowModel；SetHighlight / SetCompact 是控件展示态，
            // 不随模型走。复用后三步都要重做：换模型会重画文本（冲掉高亮内联）、
            // 重算勾选底色，而窄窗态和关键词是控件自己记住的旧值。
            row.RowModel = model;
            row.SetHighlight(keywords);
            row.SetCompact(_narrow);
            return row;
        }

        /// <summary>把上一轮还挂着的行从父容器上摘下来（实例留在池里，这一轮直接复用）。</summary>
        private void DetachPooledRows()
        {
            foreach (KeyValuePair<string, PackageRowControl> pair in _rowPool)
            {
                var panel = pair.Value.Parent as Panel;
                if (panel != null)
                {
                    panel.Children.Remove(pair.Value);
                }
            }
        }

        /// <summary>把一组行填进分组块（行实例从池里取）。</summary>
        private void FillSection(GroupSectionControl section, IList<PackageRowModel> rows, string[] keywords)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                section.Rows.Children.Add(GetOrCreateRow(rows[i], keywords));
            }
        }

        /// <summary>
        /// 展开/折叠一个分组块。折叠着的组在重建时不建行（模型暂存在 <see cref="_pendingRows"/>），
        /// 展开这一刻才填 —— 折叠态下那几十行谁也不会看，没必要跟着一次搜索重建一起膨胀。
        /// 三条调用路径（重建、点分组头、ViewModel 更新回灌）都必须走这里，否则会出现
        /// 「是展开的但一行都没填」的空分组。
        /// </summary>
        private void ApplySectionExpanded(GroupSectionControl section, bool expanded)
        {
            section.SetExpanded(expanded);
            if (!expanded)
            {
                return;
            }

            string title = section.Header.GroupTitle;
            IList<PackageRowModel> pending;
            if (_pendingRows.TryGetValue(title, out pending))
            {
                _pendingRows.Remove(title);
                FillSection(section, pending, _lastKeywords);
                ReindexRows();
                _stickyDirty = true;
            }
        }

        /// <summary>
        /// 按「分组顺序 + 组内顺序」整表重建行索引（<see cref="_rowByKey"/> / <see cref="_flatRows"/>）。
        /// 懒填充会把行补在容器的最后，索引必须重排一次，否则键盘上下导航会跳序。
        /// </summary>
        private void ReindexRows()
        {
            _rowByKey.Clear();
            _flatRows.Clear();

            for (int i = 0; i < _sectionOrder.Count; i++)
            {
                UIElementCollection rows = _sectionOrder[i].Rows.Children;
                for (int j = 0; j < rows.Count; j++)
                {
                    var row = rows[j] as PackageRowControl;
                    if (row == null)
                    {
                        continue;
                    }

                    _flatRows.Add(row);

                    PackageRowModel model = row.RowModel;
                    if (model != null)
                    {
                        _rowByKey[model.Key] = row;
                    }
                }
            }
        }

        /// <summary>池超容量时按入池顺序淘汰：本轮视图里在用的键挪到队尾，只丢用不上的实例。</summary>
        private void PruneRowPool()
        {
            int guard = _rowPoolAge.Count;
            while (_rowPool.Count > RowPoolCapacity && guard-- > 0 && _rowPoolAge.Count > 0)
            {
                string key = _rowPoolAge.Dequeue();
                if (_rowByKey.ContainsKey(key))
                {
                    _rowPoolAge.Enqueue(key);
                    continue;
                }

                _rowPool.Remove(key);
            }
        }

        /// <summary>
        /// 列表右键菜单打开时按鼠标下的那一行填内容。
        /// <para>
        /// 空白处（没有行）右键直接吞掉事件，行为与「以前只有行才有菜单」一致。
        /// 菜单项每次打开重建（5 项）比每行各存一份（95 × 5）便宜得多。
        /// </para>
        /// </summary>
        private void OnRowMenuOpening(object sender, ContextMenuEventArgs e)
        {
            Package target = FindPackageAt(e.OriginalSource as DependencyObject);
            if (target == null || _rowMenu == null)
            {
                e.Handled = true;
                return;
            }

            FillRowMenu(_rowMenu, target);
        }

        /// <summary>从命中元素向上找到那一行所绑定的包；找不到返回 null。</summary>
        private static Package FindPackageAt(DependencyObject source)
        {
            DependencyObject current = source;
            while (current != null)
            {
                var row = current as PackageRowControl;
                if (row != null)
                {
                    return row.Package;
                }

                // 文本/图形等非 Visual 节点不参与向上遍历
                var visual = current as Visual;
                if (visual == null)
                {
                    return null;
                }

                try
                {
                    current = VisualTreeHelper.GetParent(visual);
                }
                catch (InvalidOperationException)
                {
                    return null;
                }
            }

            return null;
        }

        /// <summary>按当前行重填共享菜单（内容与旧的每行菜单逐项一致）。</summary>
        private void FillRowMenu(ContextMenu menu, Package package)
        {
            menu.Items.Clear();

            AddMenuItem(menu, Strings.MenuCopyPackageId, delegate
            {
                CopyToClipboard(package.PackageIdentifier);
                Flash(Strings.FlashCopiedPackageId + "：" + package.PackageIdentifier);
            });

            AddMenuItem(menu, Strings.MenuCopyName, delegate
            {
                CopyToClipboard(package.Name);
                Flash(Strings.FlashCopiedName);
            });

            AddMenuItem(menu, Strings.MenuCopyNameAndId, delegate
            {
                string text = (package.Name ?? string.Empty) + " (" + (package.PackageIdentifier ?? string.Empty) + ")";
                CopyToClipboard(text);
                Flash(Strings.FlashCopiedNameAndId);
            });

            if (package.Reinstallable)
            {
                AddMenuItem(menu, Strings.MenuCopyInstallCommand, delegate
                {
                    // 显式 --exact + 两个 accept：粘到终端里不用再回答交互提问
                    string command = "winget install --id " + package.PackageIdentifier
                                     + " -e --accept-package-agreements --accept-source-agreements";
                    CopyToClipboard(command);
                    Flash(Strings.FlashCopiedInstallCommand);
                });
            }

            menu.Items.Add(new Separator());

            AddMenuItem(menu, Strings.MenuToggleCheck, delegate
            {
                if (!package.Reinstallable)
                {
                    return;
                }

                _vm.ToggleRow(package);

                PackageRowControl row;
                if (_rowByKey.TryGetValue(package.Key, out row))
                {
                    row.ApplyCheckedState(_vm.IsChecked(package.Key));
                }
            });
        }

        private static void AddMenuItem(ContextMenu menu, string header, Action action)
        {
            var item = new MenuItem();
            item.Header = header;
            item.Click += delegate { action(); };
            menu.Items.Add(item);
        }

        private void CopyPackageId(Package package)
        {
            if (package == null)
            {
                return;
            }

            CopyToClipboard(package.PackageIdentifier);
            Flash("已复制包 ID：" + package.PackageIdentifier);
        }

        // ══════════════════════════ 吸顶分组头 ══════════════════════════

        private void OnListScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            UpdateStickyHeader();
        }

        private void UpdateStickyHeader()
        {
            if (_sectionOrder.Count == 0 || _vm.ShowSkeleton || _vm.ShowEmpty)
            {
                StickyHeader.Visibility = Visibility.Collapsed;
                return;
            }

            if (_stickyDirty)
            {
                RebuildStickyTable();
            }

            if (_sectionTops.Count == 0)
            {
                StickyHeader.Visibility = Visibility.Collapsed;
                return;
            }

            double offset = ListScroll.VerticalOffset;
            int index = FindSectionIndex(offset);
            if (index < 0)
            {
                StickyHeader.Visibility = Visibility.Collapsed;
                return;
            }

            // 真组头还没滚出视野时不显示吸顶头，否则屏幕上会出现两条一模一样的标题
            if (offset < _sectionTops[index] + Metrics.GroupHeaderHeight)
            {
                StickyHeader.Visibility = Visibility.Collapsed;
                return;
            }

            string title = _sectionTitles[index];
            CountGroupSelection(title, out int selected, out int selectable);
            StickyHeader.Bind(title, selected, selectable);
            StickyHeader.Visibility = Visibility.Visible;

            // 下一组的组头逼近时把吸顶头往上顶。
            // 注意：架构文档写的是 `nextTop - offset - 42`，这里取的是它的负值
            // `-max(0, 42 - (nextTop - offset))`。原因是「推入」要让吸顶头往上走
            // （负位移），按文档原式算出来是正数，会把吸顶头往下推、盖住第一行。
            // 两种写法的触发条件完全一致，只有最终位移方向不同。
            double push = 0;
            if (index + 1 < _sectionTops.Count)
            {
                double nextTop = _sectionTops[index + 1];
                double gap = nextTop - offset - Metrics.StickyBarHeight;
                if (gap < 0)
                {
                    push = gap;
                }
            }

            _stickyLift.Y = push;
        }

        private void RebuildStickyTable()
        {
            _sectionTops.Clear();
            _stickyDirty = false;

            for (int i = 0; i < _sectionOrder.Count; i++)
            {
                double y = 0;
                try
                {
                    Point point = _sectionOrder[i].TranslatePoint(new Point(0, 0), SectionsHost);
                    y = point.Y;
                }
                catch (InvalidOperationException)
                {
                    // 控件还没进入可视树：用 0 兜底，下一次布局后 _stickyDirty 会再触发重算
                    y = 0;
                }

                _sectionTops.Add(y);
            }
        }

        /// <summary>二分查找「当前滚动位置所在的最后一组」；返回 -1 表示在第一组之前。</summary>
        private int FindSectionIndex(double offset)
        {
            int low = 0;
            int high = _sectionTops.Count - 1;
            int result = -1;

            while (low <= high)
            {
                int mid = low + ((high - low) / 2);
                if (_sectionTops[mid] <= offset + 0.5)
                {
                    result = mid;
                    low = mid + 1;
                }
                else
                {
                    high = mid - 1;
                }
            }

            return result;
        }

        public void ScrollToGroup(string group)
        {
            if (string.IsNullOrEmpty(group))
            {
                return;
            }

            GroupSectionControl control;
            if (!_sectionByTitle.TryGetValue(group, out control))
            {
                return;
            }

            try
            {
                Point point = control.TranslatePoint(new Point(0, 0), SectionsHost);
                ListScroll.ScrollToVerticalOffset(point.Y);
            }
            catch (InvalidOperationException)
            {
                // 控件不在可视树（列表刚重建）：忽略这次滚动请求
            }
        }

        // ══════════════════════════ 搜索 ══════════════════════════

        private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
        {
            string text = SearchBox.Text ?? string.Empty;
            SearchPlaceholder.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            ClearSearchButton.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

            // 防抖 130ms：每敲一个字母都重建列表会在长列表上明显卡顿
            _searchTimer.Stop();
            _searchTimer.Start();
        }

        private void OnSearchTick(object sender, EventArgs e)
        {
            _searchTimer.Stop();
            _vm.SearchText = SearchBox.Text ?? string.Empty;

            // 分段器计数是「当前搜索范围内的数量」：搜索一变就要重算，否则数字是死的
            UpdateSegments();
            UpdateViewSegments();
            UpdateSelectionBar();
        }

        private void OnClearSearchClick(object sender, RoutedEventArgs e)
        {
            SearchBox.Clear();
            _vm.SearchText = string.Empty;
            FocusSearch();
        }

        public void FocusSearch()
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
        }

        // ══════════════════════════ 扫描计时 ══════════════════════════

        private void OnScanTick(object sender, EventArgs e)
        {
            double seconds = (DateTime.UtcNow - _scanStartedUtc).TotalSeconds;
            _vm.NotifyElapsedSeconds(seconds);

            if (!_flashTimer.IsEnabled)
            {
                StatusLabel.Text = _vm.StatusText;
            }
        }

        // ══════════════════════════ 底栏 flash ══════════════════════════

        public void Flash(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }

            _vm.SetStatusOverride(message);
            StatusLabel.Text = message;

            _flashTimer.Stop();
            _flashTimer.Start();
        }

        private void OnFlashTick(object sender, EventArgs e)
        {
            _flashTimer.Stop();
            _vm.ClearStatusOverride();
            StatusLabel.Text = _vm.StatusText;
        }

        // ══════════════════════════ 窗口外壳 ══════════════════════════

        private void OnTitleBarMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                ToggleMaximize();
                e.Handled = true;
                return;
            }

            if (e.ButtonState != MouseButtonState.Pressed)
            {
                return;
            }

            if (WindowState == WindowState.Maximized)
            {
                // 最大化状态下 DragMove() 会抛 InvalidOperationException；
                // 先还原再拖，用户的手感就是「把窗口从最大化状态拽下来」
                WindowState = WindowState.Normal;
            }

            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
                // 鼠标在 DragMove 前就松开了：无害
            }
        }

        private void ToggleMaximize()
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void OnWindowStateChanged(object sender, EventArgs e)
        {
            if (WindowState == WindowState.Maximized)
            {
                // 无边框窗口最大化后，系统仍按 ResizeBorderThickness 把窗口撑大，
                // 四边会各溢出 7px（内容被裁掉）。用等量 Margin 收回来。
                RootGrid.Margin = new Thickness(Metrics.ResizeEdge);
                // 字形用矢量 DataTemplate 切换（□/❐ 字符大小粗细随字体漂移，已弃用）
                MaximizeButton.ContentTemplate = (DataTemplate)FindResource("Glyph.Window.Restore");
                MaximizeButton.ToolTip = "还原";
            }
            else
            {
                RootGrid.Margin = new Thickness(0);
                MaximizeButton.ContentTemplate = (DataTemplate)FindResource("Glyph.Window.Maximize");
                MaximizeButton.ToolTip = "最大化";
            }

            _stickyDirty = true;
        }

        /// <summary>
        /// 三档响应式：Wide ≥1240 / Medium 1040–1240 / Compact 960–1040。
        /// <para>
        /// 只压缩不隐藏：搜索列从 460 收到 320 再收到 200（200 正好是它的 MinWidth），
        /// 导航从 184 收到 60。所有入口在每一档都仍然可达 —— 这是「响应式」与
        /// 「窄窗砍功能」的分界线。
        /// </para>
        /// <para>
        /// 行内列（标签 / 版本）仍走 <see cref="Metrics.NarrowWidth"/> 那一套既有阈值，
        /// 两套阈值互不干扰：行是内容密度问题，壳是布局问题。
        /// </para>
        /// </summary>
        private void UpdateLayoutState()
        {
            LayoutState state;
            if (ActualWidth >= Metrics.LayoutWide)
            {
                state = LayoutState.Wide;
            }
            else if (ActualWidth >= Metrics.LayoutMedium)
            {
                state = LayoutState.Medium;
            }
            else
            {
                state = LayoutState.Compact;
            }

            if (state == _layoutState)
            {
                return;
            }

            _layoutState = state;

            switch (state)
            {
                case LayoutState.Wide:
                    SearchColumn.MaxWidth = 460;
                    Nav.SetCompact(false);
                    break;
                case LayoutState.Medium:
                    SearchColumn.MaxWidth = 320;
                    Nav.SetCompact(false);
                    break;
                default:
                    SearchColumn.MaxWidth = 200;
                    Nav.SetCompact(true);
                    break;
            }
        }

        private void OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateLayoutState();

            bool narrow = ActualWidth < Metrics.NarrowWidth;
            if (narrow != _narrow)
            {
                _narrow = narrow;

                // 只改可见性，不重建行：重建会丢掉当前的滚动位置与键盘焦点
                for (int i = 0; i < _flatRows.Count; i++)
                {
                    _flatRows[i].SetCompact(narrow);
                }

                // 页面左右边距从 v3 起固定 16（见 Metrics.PagePadding），不再随窗宽换挡 ——
                // 边距忽宽忽窄会让人误以为窗口在抖，窄窗靠裁剪列来省空间。
                // 这里原先还会改写 Application 级的 Thickness.Page* 资源，但没有任何 XAML
                // 引用它们（全是字面量），属于既有常量又没人读的死代码，已删除。
            }

            _stickyDirty = true;
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
            var focusedTextBox = Keyboard.FocusedElement as TextBox;

            // 清单页专属的快捷键只在清单页生效：在导出页按 Ctrl+A 不该去勾选看不见的行
            bool onPackages = _destination == NavigationDestination.Packages;

            // Ctrl 1~5：五个目的地直达。用 D1..D5 而不是 NumPad，笔记本上更常按得到
            if (ctrl && e.Key >= Key.D1 && e.Key <= Key.D5)
            {
                NavigateTo((NavigationDestination)(e.Key - Key.D1));
                e.Handled = true;
                return;
            }

            if (ctrl && e.Key == Key.F)
            {
                // 搜索框在清单页：先切回去再聚焦，否则焦点落在一个折叠容器里
                if (!onPackages)
                {
                    NavigateTo(NavigationDestination.Packages);
                }

                FocusSearch();
                e.Handled = true;
                return;
            }

            if (ctrl && shift && e.Key == Key.A)
            {
                // 与选择条「清空」、⋯ 菜单「全不选」共用一份实现（ClearAllSelection）：
                // 撤销快照、空勾选提示、作用域都必须一样，否则同名的三个入口会给出三种结果
                if (!onPackages)
                {
                    return;
                }

                ClearAllSelection();
                e.Handled = true;
                return;
            }

            if (ctrl && e.Key == Key.A)
            {
                // 焦点在搜索框里时 Ctrl+A 是「全选文本」，不能抢
                if (focusedTextBox == null && onPackages)
                {
                    // 同上：与 ⋯ 菜单「勾选当前视图全部」共用 SelectAllVisible
                    SelectAllVisible();
                    e.Handled = true;
                }

                return;
            }

            if (ctrl && e.Key == Key.I)
            {
                if (!onPackages)
                {
                    return;
                }

                // 同上：与选择条「反选」共用 InvertVisible
                InvertVisible();
                e.Handled = true;
                return;
            }

            if (ctrl && e.Key == Key.E)
            {
                OpenExportDialog();
                e.Handled = true;
                return;
            }

            // 撤销必须有键盘通路：Toast 只活 5 秒，只用鼠标点等于对键盘用户没有撤销
            if (ctrl && e.Key == Key.Z)
            {
                if (!onPackages)
                {
                    return;
                }

                UndoLastSelectionChange();
                e.Handled = true;
                return;
            }

            if (ctrl && e.Key == Key.L)
            {
                OpenLogFile();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.F5)
            {
                TriggerScan();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape)
            {
                HandleEscape(onPackages);
                e.Handled = true;
                return;
            }

            // 行内方向键：在行之间移动焦点，而不是让 ScrollViewer 自己滚
            if ((e.Key == Key.Down || e.Key == Key.Up) && onPackages)
            {
                var row = Keyboard.FocusedElement as PackageRowControl;
                if (row != null)
                {
                    MoveRowFocus(row, e.Key == Key.Down ? 1 : -1);
                    e.Handled = true;
                }
            }
        }

        /// <summary>
        /// Esc 四级优先级（v7 终裁）：① 关浮层 → ② 清搜索词 → ③ 退出筛选 → ④ 回软件清单。
        /// <para>
        /// busy 期间一概不响应：导出对话框还开着，此时让页面动起来只会让人以为导出被打断了。
        /// 每一级只在「真的做了事」时才吞掉按键，否则一路下落到「不做任何事」——
        /// 乱吞键会让用户以为键盘失灵。
        /// </para>
        /// </summary>
        private void HandleEscape(bool onPackages)
        {
            if (_busy.IsBusy)
            {
                return;
            }

            if (CloseOpenOverlay())
            {
                return;
            }

            if (onPackages && (SearchBox.Text ?? string.Empty).Length > 0)
            {
                SearchBox.Clear();
                _vm.SearchText = string.Empty;
                return;
            }

            if (onPackages && _vm.HasActiveFilters())
            {
                SearchBox.Clear();
                _vm.ClearFilters();
                SetView(PackageViewMode.All);
                return;
            }

            if (!onPackages)
            {
                // 有来路就退回上一页，否则回家（清单是默认主页）
                if (_nav.CanGoBack && _nav.GoBack())
                {
                    NavigationRequest previous = _nav.Current;
                    ApplyDestination(previous == null ? NavigationDestination.Packages : previous.Destination, false);
                    return;
                }

                NavigateTo(NavigationDestination.Packages);
            }
        }

        private void MoveRowFocus(PackageRowControl current, int direction)
        {
            int index = _flatRows.IndexOf(current);
            if (index < 0)
            {
                return;
            }

            int next = index + direction;
            if (next < 0 || next >= _flatRows.Count)
            {
                return;
            }

            PackageRowControl target = _flatRows[next];
            target.Focus();
            target.BringIntoView();
        }

        // ══════════════════════════ IMainShell ══════════════════════════

        public void CopyToClipboard(string text)
        {
            if (text == null)
            {
                return;
            }

            try
            {
                Clipboard.SetText(text);
            }
            catch (Exception)
            {
                // 剪贴板被别的进程独占（COMException）是常态：不弹框打扰
            }
        }

        public void ShowWingetGuide(string detail)
        {
            WingetGuideDialog.ShowGuide(this, detail);
        }

        public void ShowAbout()
        {
            string exportPath = ResolveExportInitialPath();
            AboutDialog.ShowAbout(this, exportPath, AppPaths.SelectionFile,
                                  _log != null ? _log.FilePath : null, BuildDiagnosticText());
        }

        public void RequestBackgroundRelayout()
        {
            ScheduleRelayout();
        }

        // ══════════════════════════ 导出 ══════════════════════════

        /// <summary>
        /// 导出初始路径：优先「上次成功导出的路径」（<see cref="AppSettings.ExportPath"/>），
        /// 不可用时回落到 exe 旁的默认导出目录。
        /// <para>
        /// 这条记忆是 PRD P0-F.2 的要求（导出后仍记录本次路径）。早先只写不读，
        /// 导出对话框注释里的「下次打开默认用它」是一句空话；现在真读回来 ——
        /// 但必须校验：上次导到 U 盘 / 已删除的目录时，直接拿它当初始值会让用户一点「导出」就失败。
        /// 判据是「所在目录还在」，文件本身不存在没关系（导出就是去写它）。
        /// </para>
        /// </summary>
        private string ResolveExportInitialPath()
        {
            string remembered = _settings != null ? _settings.ExportPath : null;
            if (IsUsableExportPath(remembered))
            {
                return remembered;
            }

            try
            {
                return AppPaths.DefaultExportPath();
            }
            catch (Exception)
            {
                // 导出目录建不出来不该拦住页面渲染：退化成「未指定」
                return string.Empty;
            }
        }

        /// <summary>「上次导出路径」是否还能用：能解析成绝对路径，且所在目录仍然存在。</summary>
        private static bool IsUsableExportPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            try
            {
                string full = Path.GetFullPath(path);
                string dir = Path.GetDirectoryName(full);
                return !string.IsNullOrEmpty(dir) && Directory.Exists(dir);
            }
            catch (Exception)
            {
                // 含非法字符 / 路径过长 / 盘符已不存在：一律按不可用处理
                return false;
            }
        }

        /// <summary>
        /// 导出入口。真正的「选路径 → 写三产物 → 成功页」流程都在
        /// <see cref="ExportDialog"/> 里；这里只做两件前置检查（扫描中 / 没勾选）
        /// 和导出完成后的底栏提示。
        /// </summary>
        public void OpenExportDialog()
        {
            // 页面化之后没有「模态」这层天然阻塞了：用忙闸门替代它。
            // 导出期间锁导航、禁 Esc、禁重复导出 —— 与原来模态窗口的互斥语义对齐。
            if (_busy.IsBusy)
            {
                Flash("正在导出，请稍候");
                return;
            }

            if (_vm.State == ViewState.Scanning)
            {
                Flash(Strings.FlashScanningBusy);
                return;
            }

            IList<Package> selected = _vm.SelectedPackages();
            if (selected.Count == 0)
            {
                MessageBox.Show(this,
                    Strings.FlashExportNeedsSelection,
                    Strings.ExportTitle,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            string initialPath = ResolveExportInitialPath();

            var dialog = new ExportDialog(
                selected,
                _vm.AllPackages(),
                _vm.WingetVersion,
                initialPath,
                _log,
                _settings,
                _settingsStore);

            dialog.Owner = this;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            _busy.SetBusy(true);
            try
            {
                // 模态返回后再补一条底栏提示：对话框已经显示了成功页，
                // 这里只负责把「导出完成」留在主界面上（对话框是 200ms 后才关的，flash 不会被打断）
                bool? result = dialog.ShowDialog();
                if (result == true && dialog.Result != null)
                {
                    // 导出对话框已经把本次路径写回 settings:ExportPath；
                    // 缓存必须置空，否则下面的 RefreshActivePage 还会显示上一次的旧路径
                    _exportPathCache = null;
                    Flash(Strings.ExportDoneTitle(dialog.Result.PackageCount));
                }
            }
            finally
            {
                _busy.SetBusy(false);
                RefreshActivePage();
            }
        }

        // ══════════════════════════ 设置与关闭 ══════════════════════════

        private void SaveLayoutSettings()
        {
            if (_settings == null || _settingsStore == null)
            {
                return;
            }

            _settings.Category = _vm.ActiveCategory;

            _settingsStore.Save(_settings);
        }

        /// <summary>
        /// 「关于」里的诊断信息。用户会把它整段贴到公开 issue 里，所以路径里的
        /// 用户名必须换成占位符 —— 结构（顺序、条目、日志尾）保持原样，方便对照排查。
        /// </summary>
        private string BuildDiagnosticText()
        {
            var builder = new StringBuilder();
            builder.AppendLine(Strings.WindowTitle + " " + AppVersion.Version + "（" + Strings.AppTag + "）");
            builder.Append("winget：").Append(string.IsNullOrEmpty(_config.WingetExe) ? "未找到" : RedactPath(_config.WingetExe))
                   .AppendLine("（版本 " + _vm.WingetVersion + "）");
            builder.Append("数据目录：").AppendLine(RedactPath(AppPaths.DataDir));
            builder.Append("已安装 ").Append(_vm.TotalCount)
                   .Append(" 项，可重装 ").Append(_vm.ReinstallableCount)
                   .Append(" 项，已勾选 ").Append(_vm.SelectedCount).AppendLine(" 项");
            builder.AppendLine();
            builder.AppendLine("—— 最近 40 行日志 ——");

            if (_log != null)
            {
                IList<string> tail = _log.Tail(40);
                for (int i = 0; i < tail.Count; i++)
                {
                    builder.AppendLine(RedactPath(tail[i]));
                }
            }

            return builder.ToString();
        }

        /// <summary>
        /// 把用户目录/用户名替换成占位符：<c>%LOCALAPPDATA%</c> → <c>%USERPROFILE%</c> → <c>&lt;user&gt;</c>。
        /// <para>
        /// 顺序不能换：<c>AppData\Local</c> 在用户目录**里面**，先替换长的才能同时保住两级信息；
        /// 最后那一步兜住「只剩一个裸用户名」的场合（临时目录、日志正文里的自报路径等）。
        /// 便携模式下数据目录本来就在 exe 旁边，替换不到就不会动，不用特判。
        /// </para>
        /// </summary>
        private static string RedactPath(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }

            string result = text;

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            result = ReplaceOrdinalIgnoreCase(result, localAppData, "%LOCALAPPDATA%");

            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            result = ReplaceOrdinalIgnoreCase(result, userProfile, "%USERPROFILE%");

            string userName = Environment.UserName;
            if (!string.IsNullOrEmpty(userName))
            {
                result = ReplaceOrdinalIgnoreCase(result, userName, "<user>");
            }

            return result;
        }

        /// <summary>大小写不敏感替换（日志里的路径大小写未必与 API 返回的一致）。</summary>
        private static string ReplaceOrdinalIgnoreCase(string text, string oldValue, string newValue)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(oldValue))
            {
                return text;
            }

            var builder = new StringBuilder(text.Length);
            int index = 0;
            while (true)
            {
                int hit = text.IndexOf(oldValue, index, StringComparison.OrdinalIgnoreCase);
                if (hit < 0)
                {
                    builder.Append(text, index, text.Length - index);
                    break;
                }

                builder.Append(text, index, hit - index);
                builder.Append(newValue);
                index = hit + oldValue.Length;
            }

            return builder.ToString();
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (_closing)
            {
                return;
            }

            _closing = true;

            _scanTimer.Stop();
            _flashTimer.Stop();
            _searchTimer.Stop();

            // 最大化时不保存几何：否则下次启动会先还原成满屏再还原，闪一下
            if (WindowState == WindowState.Normal)
            {
                _settings.WindowX = (int)Math.Round(Left);
                _settings.WindowY = (int)Math.Round(Top);
                _settings.WindowWidth = (int)Math.Round(ActualWidth);
                _settings.WindowHeight = (int)Math.Round(ActualHeight);
            }

            _settings.Maximized = WindowState == WindowState.Maximized;
            _settings.Category = _vm.ActiveCategory;

            _settingsStore.Save(_settings);

            // 取消扫描 + 立刻把勾选表落盘（别指望 300ms 防抖还有机会跑），
            // 然后等扫描任务收尾（≤2s）：取消会触发 ProcessRunner 杀 winget 进程树，
            // 不等它的话窗口关了、杀进程的代码可能还没跑完，留下孤儿 winget
            _vm.Shutdown();
            WaitForScanShutdown();

            if (_log != null)
            {
                _log.LogEmitted -= OnLogEmitted;
            }
        }

        /// <summary>
        /// 等当前扫描任务收尾（最多 2 秒）。
        /// <para>
        /// 不能用 <c>task.Wait(2000)</c>：任务内部的 <c>await</c> 续体要回 UI 线程，
        /// 阻塞 UI 线程等待会把续体锁死（任务永远完不成，白等满 2 秒）。
        /// 这里用消息泵（<see cref="DispatcherFrame"/>）——任务完成或超时到点，先到先走。
        /// </para>
        /// <para>
        /// 重入保护：<c>PushFrame</c> 期间会继续派发消息，用户再次点 ✕ 可能重入
        /// <see cref="OnClosing"/>（那边已有 <c>_closing</c> 早退守卫）；本方法自身再用
        /// <c>_waitingForScanShutdown</c> 挡住「重入后再进一遍等待」。
        /// </para>
        /// </summary>
        private void WaitForScanShutdown()
        {
            if (_waitingForScanShutdown)
            {
                return;
            }

            Task scan = _vm.CurrentScanTask;
            if (scan == null || scan.IsCompleted)
            {
                return;
            }

            _waitingForScanShutdown = true;
            try
            {
                var frame = new DispatcherFrame(true);
                scan.ContinueWith(delegate { frame.Continue = false; },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.FromCurrentSynchronizationContext());

                var timeout = new DispatcherTimer(DispatcherPriority.Send);
                timeout.Interval = TimeSpan.FromMilliseconds(Metrics.ScanShutdownWaitMs);
                timeout.Tick += delegate
                {
                    timeout.Stop();
                    frame.Continue = false;
                };
                timeout.Start();

                Dispatcher.PushFrame(frame);
                timeout.Stop();
            }
            finally
            {
                _waitingForScanShutdown = false;
            }
        }
    }
}
