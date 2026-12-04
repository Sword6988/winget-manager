using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WingetManagerWpf.Core;
using WingetManagerWpf.Models;
using WingetManagerWpf.ViewModels;

namespace WingetManagerWpf.Views
{
    /// <summary>
    /// v3「清单工作台」的外壳逻辑：命令条分段筛选、视图三态、浮动选择条、
    /// 撤销与 Toast、⋯ 溢出菜单、状态条（含警告徽章与日志文件入口）。
    /// <para>
    /// 单独拆一个 partial 文件，是为了让 <c>MainWindow.xaml.cs</c> 里那些
    /// 列表渲染 / 吸顶头 / 窗口外壳的既有逻辑保持原样——这次改版只是「换外壳」，
    /// 不该把稳定的渲染管线一起重写。
    /// </para>
    /// </summary>
    public partial class MainWindow
    {
        private readonly Dictionary<string, ToggleButton> _segByCategory =
            new Dictionary<string, ToggleButton>(StringComparer.Ordinal);

        /// <summary>分组分段器里的计数文字（刷新时只改这一个 TextBlock，不重建内容树）。</summary>
        private readonly Dictionary<string, TextBlock> _segCountText =
            new Dictionary<string, TextBlock>(StringComparer.Ordinal);

        private readonly List<ToggleButton> _viewButtons = new List<ToggleButton>();

        /// <summary>选择条当前是否可见（用于「只在状态翻转时播一次入场动效」）。</summary>
        private bool _selectionBarShown;

        /// <summary>
        /// 本轮扫描期间累计的警告/错误条数（v6：日志面板移出界面后，徽章不再从面板取数，
        /// 改为直接订阅 <see cref="AppLogger.LogEmitted"/> 累加；每次开扫清零）。
        /// 日志事件来自任意线程，所以计数与「已排队刷新」标志都放在锁里。
        /// </summary>
        private readonly object _logCountSync = new object();
        private int _warnCount;
        private int _errorCount;
        private bool _statusChromePending;

        private ListViewMode _viewMode = ListViewMode.All;

        /// <summary>撤销快照（勾选表副本）。null = 没有可撤销的操作。</summary>
        private Dictionary<string, bool> _undoSnapshot;

        /// <summary>撤销对应的说明文案（例如「已取消勾选「Git」」）。</summary>
        private string _undoMessage;

        private DispatcherTimer _toastTimer;
        private Action _toastAction;

        // ══════════════════════════ 初始化 ══════════════════════════

        /// <summary>由 <c>ApplyStaticText</c> 调用：把 v3 新控件的文案与事件接上。</summary>
        private void InitV3Chrome()
        {
            MoreButton.ToolTip = "更多操作";

            MoreButton.Click += OnMoreClick;
            // 日志已移出界面（v6）：徽章与状态文案只做「打开日志文件」的入口
            LogBadgeButton.Click += delegate { OpenLogFile(); };
            StatusLabel.MouseLeftButtonUp += delegate { OpenLogFile(); };
            ToastActionButton.Click += OnToastActionClick;

            DataDirText.Text = ShortenPath(AppPaths.DataDir);
            DataDirText.ToolTip = AppPaths.DataDir;
            WingetVersionText.Text = "winget " + _vm.WingetVersion;

            _toastTimer = new DispatcherTimer(DispatcherPriority.Normal);
            _toastTimer.Interval = TimeSpan.FromMilliseconds(5200);
            _toastTimer.Tick += OnToastTick;

            BuildViewSegments();
        }

        private static string ShortenPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            // 状态条只有 32 高，右侧空间有限：只留末两段，全路径放 ToolTip
            string[] parts = path.Split(new char[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length <= 2)
            {
                return path;
            }

            return parts[parts.Length - 2] + "\\" + parts[parts.Length - 1];
        }

        /// <summary>建立分组分段器（全部 / 软件 / 运行库 / 不支持）。计数由 UpdateSegments 填。</summary>
        private void BuildSegments()
        {
            CategoryHost.Children.Clear();
            _segByCategory.Clear();
            _segCountText.Clear();

            AddSegment(string.Empty, Strings.CategoryAll);
            for (int i = 0; i < Groups.Order.Length; i++)
            {
                AddSegment(Groups.Order[i], Groups.Order[i]);
            }

            UpdateSegments();
        }

        /// <summary>
        /// 加一枚分段。内容是「标签 + 计数」两个 TextBlock：
        /// v5 之前计数和标签拼在同一个字符串里（"全部 181"），两者同色同重，
        /// 扫读时分不清哪个是名字、哪个是数量；拆开之后计数走 62% 透明度，
        /// 视觉上退成「附注」，标签才是主语。
        /// </summary>
        private void AddSegment(string category, string label)
        {
            var button = new ToggleButton();
            if (TryFindResource("Button.Segment") is Style)
            {
                button.Style = (Style)TryFindResource("Button.Segment");
            }

            var content = new StackPanel();
            content.Orientation = Orientation.Horizontal;

            var text = new TextBlock();
            text.Text = label;
            text.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(text);

            var count = new TextBlock();
            count.Margin = new Thickness(5, 0, 0, 0);
            count.VerticalAlignment = VerticalAlignment.Center;
            count.FontWeight = FontWeights.SemiBold;
            count.Opacity = 0.62;
            content.Children.Add(count);

            button.Content = content;
            button.Margin = new Thickness(0, 0, 1, 0);
            button.VerticalAlignment = VerticalAlignment.Center;
            button.Tag = category;

            // 捕获到局部变量：闭包必须按值固定，否则所有分段都会指向最后一个分组
            string captured = category;
            button.Click += delegate
            {
                _vm.SelectCategory(captured);
                UpdateSegments();
                UpdateViewSegments();
                UpdateSelectionBar();
            };

            CategoryHost.Children.Add(button);
            _segByCategory[category] = button;
            _segCountText[category] = count;
        }

        private void BuildViewSegments()
        {
            ViewHost.Children.Clear();
            _viewButtons.Clear();

            AddViewButton(ListViewMode.All, "全部");
            AddViewButton(ListViewMode.Selected, "已选");
            AddViewButton(ListViewMode.Unselected, "未选");
        }

        private void AddViewButton(ListViewMode mode, string label)
        {
            var button = new ToggleButton();

            // v3.4：与左侧分组筛选共用 Button.Segment。
            // 原来视图组用的是另一套（浅蓝底 + 蓝字），同一个命令条里出现两种「选中」语言；
            // 现在两边都是「轨道 + 白底胶囊」，选中态读法一致。
            if (TryFindResource("Button.Segment") is Style)
            {
                button.Style = (Style)TryFindResource("Button.Segment");
            }

            button.Content = label;
            button.Margin = new Thickness(mode == ListViewMode.All ? 0 : 1, 0, 0, 0);
            button.VerticalAlignment = VerticalAlignment.Center;
            button.ToolTip = mode == ListViewMode.Selected
                ? "只看已勾选的行"
                : (mode == ListViewMode.Unselected ? "找出还没勾的（已全部勾完时为空）" : "显示全部行");

            ListViewMode captured = mode;
            button.Click += delegate { SetView(captured); };

            ViewHost.Children.Add(button);
            _viewButtons.Add(button);
        }

        // ══════════════════════════ 分段器与计数 ══════════════════════════

        /// <summary>刷新分段器文案与选中态。计数是 facet：只统计当前搜索/视图范围内。</summary>
        private void UpdateSegments()
        {
            foreach (KeyValuePair<string, ToggleButton> pair in _segByCategory)
            {
                bool active = string.Equals(_vm.ActiveCategory, pair.Key, StringComparison.Ordinal);
                if (pair.Value.IsChecked != active)
                {
                    pair.Value.IsChecked = active;
                }

                TextBlock count;
                if (_segCountText.TryGetValue(pair.Key, out count))
                {
                    count.Text = CountFacet(pair.Key).ToString();
                }
            }
        }

        private void UpdateViewSegments()
        {
            for (int i = 0; i < _viewButtons.Count; i++)
            {
                var mode = (ListViewMode)i;
                bool active = _viewMode == mode;
                if (_viewButtons[i].IsChecked != active)
                {
                    _viewButtons[i].IsChecked = active;
                }
            }
        }

        /// <summary>某个分组在当前「搜索 + 视图」范围内的行数。category 为空 = 全部。</summary>
        private int CountFacet(string category)
        {
            IList<SearchToken> tokens = SearchQuery.Tokenize(_vm.SearchText);
            IList<Package> packages = _vm.Packages;
            int count = 0;

            for (int i = 0; i < packages.Count; i++)
            {
                Package package = packages[i];
                if (package == null)
                {
                    continue;
                }

                if (category != null && category.Length > 0
                    && !string.Equals(Groups.GroupOf(package), category, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!SearchQuery.Matches(package, tokens))
                {
                    continue;
                }

                if (!PassesView(package))
                {
                    continue;
                }

                count++;
            }

            return count;
        }

        /// <summary>当前视图是否包含该行（与 ListPresenter 的过滤规则一一对应）。</summary>
        private bool PassesView(Package package)
        {
            if (package == null)
            {
                return false;
            }

            if (_viewMode == ListViewMode.All)
            {
                return true;
            }

            bool on = _vm.IsChecked(package.Key);
            if (_viewMode == ListViewMode.Selected)
            {
                return package.Reinstallable && on;
            }

            return package.Reinstallable && !on;
        }

        // ══════════════════════════ 视图三态 ══════════════════════════

        private void SetView(ListViewMode mode)
        {
            if (_viewMode == mode)
            {
                return;
            }

            _viewMode = mode;
            UpdateViewSegments();
            UpdateSegments();
            UpdateSelectionBar();
            ScheduleRelayout();
        }

        // ══════════════════════════ 浮动选择条 ══════════════════════════

        /// <summary>
        /// 选择条只反映「已选 N 项」，但筛选时要补一句「视图内 M」——
        /// 否则搜完只剩 1 行、却显示已选 6，用户会以为漏选。
        /// <para>
        /// 同时给滚动区补底部留白：选择条浮在列表之上，不留白就会永久压住末行。
        /// </para>
        /// </summary>
        private void UpdateSelectionBar()
        {
            int total = _vm.SelectedCount;
            bool show = total > 0 && _vm.State != ViewState.Scanning;

            // 只在「隐藏 → 显示」这一下播入场动效：本方法会在每次勾选/搜索/刷新时被调用，
            // 无条件播动画会让浮层一直在抖
            if (show != _selectionBarShown)
            {
                _selectionBarShown = show;
                SelectionBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

                if (show)
                {
                    AnimateSlideIn(SelectionBar, 10);
                }
            }

            // 末行被压住的问题：选择条可见时给列表补 64px。
            // 用「内容底部外边距」而不是 ScrollViewer.Padding —— 外边距一定计入滚动范围，
            // Padding 在部分模板下不进 extent，滚到底仍会差一截。
            ListScroll.Padding = new Thickness(0);
            SectionsHost.Margin = show
                ? new Thickness(0, 2, 0, 8 + Metrics.ListBottomPad)
                : new Thickness(0, 2, 0, 8);

            if (!show)
            {
                return;
            }

            SelectedCountText.Text = total.ToString();

            int visibleSelected = CountVisibleSelected();
            bool filtered = (_vm.SearchText ?? string.Empty).Trim().Length > 0
                            || _vm.ActiveCategory.Length > 0
                            || _viewMode != ListViewMode.All;

            SelectedSuffixText.Text = (filtered && visibleSelected < total)
                ? "项将被导出 · 视图内 " + visibleSelected
                : "项将被导出";
        }

        private int CountVisibleSelected()
        {
            IList<SearchToken> tokens = SearchQuery.Tokenize(_vm.SearchText);
            IList<Package> packages = _vm.Packages;
            int count = 0;

            for (int i = 0; i < packages.Count; i++)
            {
                Package package = packages[i];
                if (package == null || !package.Reinstallable || !_vm.IsChecked(package.Key))
                {
                    continue;
                }

                if (_vm.ActiveCategory.Length > 0
                    && !string.Equals(Groups.GroupOf(package), _vm.ActiveCategory, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!SearchQuery.Matches(package, tokens) || !PassesView(package))
                {
                    continue;
                }

                count++;
            }

            return count;
        }

        // ══════════════════════════ 撤销 / Toast ══════════════════════════

        /// <summary>在「减少勾选」之前留一份快照，5.2 秒内可撤销，Ctrl Z 一直有效到下一次操作。</summary>
        private void BeginUndo(string message)
        {
            var snapshot = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, bool> pair in _vm.CheckedMap)
            {
                snapshot[pair.Key] = pair.Value;
            }

            _undoSnapshot = snapshot;
            _undoMessage = message;
            ShowToast(message, "撤销", UndoLastSelectionChange);
        }

        private void UndoLastSelectionChange()
        {
            if (_undoSnapshot == null)
            {
                Flash("没有可撤销的操作");
                return;
            }

            Dictionary<string, bool> snapshot = _undoSnapshot;
            string message = _undoMessage;
            _undoSnapshot = null;
            _undoMessage = null;

            _vm.CheckedMap.Clear();
            foreach (KeyValuePair<string, bool> pair in snapshot)
            {
                _vm.CheckedMap[pair.Key] = pair.Value;
            }

            // 撤销是「绕过 ViewModel 直接改表」，必须显式提交才算真的变了：
            // 否则计数会跟着变、文件却不会落盘，退出再进勾选又回去了
            _vm.CommitSelectionChange();
            _vm.FlushSelection();
            ScheduleRelayout();
            UpdateSelectionBar();
            HideToast();
            Flash("已撤销：" + (message ?? "上一次勾选"));
        }

        private void ShowToast(string text, string actionLabel, Action action)
        {
            ToastText.Text = text;
            _toastAction = action;

            if (action != null)
            {
                ToastActionButton.Content = actionLabel ?? "撤销";
                ToastActionButton.Visibility = Visibility.Visible;
                _toastTimer.Interval = TimeSpan.FromMilliseconds(5200);
            }
            else
            {
                ToastActionButton.Visibility = Visibility.Collapsed;
                _toastTimer.Interval = TimeSpan.FromMilliseconds(2600);
            }

            ToastBar.Visibility = Visibility.Visible;
            AnimateSlideIn(ToastBar, 8);

            _toastTimer.Stop();
            _toastTimer.Start();
        }

        /// <summary>
        /// 浮层入场：淡入 + 上移 8~10px，140ms 缓出。
        /// <para>
        /// 只动 Opacity 与 TranslateTransform.Y —— 两个属性都在合成层，不触发布局重排，
        /// 长列表滚到一半时弹 Toast 也不会掉帧。位移取 8~10px 而不是 20px：
        /// 这是「从下方浮出来」的暗示，不是「飞进来」的表演。
        /// </para>
        /// <para>
        /// 系统关闭了窗口动画（性能选项 / 远程桌面 / 辅助功能里的「减少动画」）时
        /// <see cref="SystemParameters.ClientAreaAnimation"/> 为 false，此时直接落到终态，
        /// 不给前庭敏感用户抛动效。
        /// </para>
        /// </summary>
        private static void AnimateSlideIn(FrameworkElement element, double fromOffsetY)
        {
            if (element == null)
            {
                return;
            }

            var transform = element.RenderTransform as TranslateTransform;
            if (transform == null)
            {
                transform = new TranslateTransform();
                element.RenderTransform = transform;
            }

            element.BeginAnimation(UIElement.OpacityProperty, null);
            transform.BeginAnimation(TranslateTransform.YProperty, null);

            if (!SystemParameters.ClientAreaAnimation)
            {
                element.Opacity = 1;
                transform.Y = 0;
                return;
            }

            var fade = new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(140)));
            fade.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            element.BeginAnimation(UIElement.OpacityProperty, fade);

            var slide = new DoubleAnimation(fromOffsetY, 0, new Duration(TimeSpan.FromMilliseconds(170)));
            slide.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            transform.BeginAnimation(TranslateTransform.YProperty, slide);
        }

        private void HideToast()
        {
            _toastTimer.Stop();
            ToastBar.Visibility = Visibility.Collapsed;
            _toastAction = null;
        }

        private void OnToastTick(object sender, EventArgs e)
        {
            HideToast();
        }

        private void OnToastActionClick(object sender, RoutedEventArgs e)
        {
            Action action = _toastAction;
            HideToast();
            if (action != null)
            {
                action();
            }
        }

        // ══════════════════════════ ⋯ 溢出菜单 ══════════════════════════

        /// <summary>
        /// v3 用真菜单取代 v2 那条「点了只弹一句提示」的假按钮，
        /// 顺带给「导出配置」一个**不依赖勾选**的入口——选择条在 0 选中时整条隐藏，
        /// 如果导出只挂在那里，未勾选时用户就找不到它。
        /// </summary>
        private void OnMoreClick(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu();
            menu.PlacementTarget = MoreButton;
            menu.Placement = PlacementMode.Bottom;

            AddMenuItem(menu, "勾选当前视图全部（Ctrl A）", delegate { SelectAllVisible(); });
            AddMenuItem(menu, "全不选（Ctrl Shift A）", delegate { ClearAllSelection(); });
            AddMenuItem(menu, "反选当前视图（Ctrl I）", delegate { InvertVisible(); });

            menu.Items.Add(new Separator());

            AddMenuItem(menu, "导出配置…（Ctrl E）", delegate { OpenExportDialog(); });
            AddMenuItem(menu, "打开数据目录", delegate { OpenDataDir(); });
            AddMenuItem(menu, "打开运行日志（Ctrl L）", delegate { OpenLogFile(); });

            menu.IsOpen = true;
        }

        private void SelectAllVisible()
        {
            int before = _vm.SelectedCount;
            _vm.SetAll(true);
            ScheduleRelayout();

            int added = _vm.SelectedCount - before;
            ShowToast(added > 0 ? "已勾选视图内 " + added + " 项" : "视图内可勾选的行都已勾选", null, null);
        }

        /// <summary>
        /// 清空勾选。选择条的「清空」按钮、⋯ 菜单「全不选」与 Ctrl+Shift+A 共用这一个入口
        /// —— 三处文案都说「全不选」，行为就必须是同一份实现，否则迟早出现「按钮清得掉、
        /// 快捷键清不掉」这种只有用户才发现的差异。
        /// <para>
        /// 作用域沿用 <see cref="MainViewModel.SetAll"/>：有搜索/分组筛选时只清可见行，
        /// 与「全选」对称（UI 文案也已写明是「当前视图」）。撤销快照只在真的有勾选时留，
        /// 空的清空操作不该覆盖掉上一次可撤销的动作。
        /// </para>
        /// </summary>
        private void ClearAllSelection()
        {
            if (_vm.SelectedCount == 0)
            {
                Flash("当前没有勾选任何软件");
                return;
            }

            BeginUndo("已清空 " + _vm.SelectedCount + " 项勾选");
            _vm.SetAll(false);
            ScheduleRelayout();
        }

        private void InvertVisible()
        {
            BeginUndo("已反选当前视图");

            IList<SearchToken> tokens = SearchQuery.Tokenize(_vm.SearchText);
            IList<Package> packages = _vm.Packages;

            for (int i = 0; i < packages.Count; i++)
            {
                Package package = packages[i];
                if (package == null || !package.Reinstallable || !PassesView(package))
                {
                    continue;
                }

                if (_vm.ActiveCategory.Length > 0
                    && !string.Equals(Groups.GroupOf(package), _vm.ActiveCategory, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!SearchQuery.Matches(package, tokens))
                {
                    continue;
                }

                _vm.CheckedMap[package.Key] = !_vm.IsChecked(package.Key);
            }

            // 同上：直接改表之后必须提交，反选结果才会写进 selection.json
            _vm.CommitSelectionChange();
            _vm.FlushSelection();
            ScheduleRelayout();
            UpdateSelectionBar();
        }

        private void OpenDataDir()
        {
            try
            {
                AppPaths.EnsureDataDir();

                // 必须给路径加引号：数据目录默认落在 exe 旁边的 Data\，而 exe 很可能位于
                // 「C:\Program Files\...」或带空格的用户名目录下。Process.Start 的第二个参数
                // 是**一整条命令行**，不加引号会被 explorer 按空格拆成两个参数，结果要么
                // 打开「文档」而不是目标目录，要么直接报错。
                var startInfo = new ProcessStartInfo();
                startInfo.FileName = "explorer.exe";
                startInfo.Arguments = "\"" + AppPaths.DataDir + "\"";
                startInfo.UseShellExecute = true;
                Process.Start(startInfo);
            }
            catch (Exception ex)
            {
                if (_log != null)
                {
                    _log.Warn("打开数据目录失败：" + ex.Message);
                }

                Flash("打开数据目录失败：" + ex.Message);
            }
        }

        // ══════════════════════════ 状态条 / 日志 ══════════════════════════

        /// <summary>状态条右侧（版本、数据目录）与警告徽章。日志移出界面后，徽章是错误提示唯一的常驻入口。</summary>
        private void UpdateStatusChrome()
        {
            WingetVersionText.Text = "winget " + (string.IsNullOrEmpty(_vm.WingetVersion) ? "未知" : _vm.WingetVersion);

            int warns;
            int errors;
            lock (_logCountSync)
            {
                warns = _warnCount;
                errors = _errorCount;
            }

            if (warns > 0 || errors > 0)
            {
                LogBadgeButton.Visibility = Visibility.Visible;
                LogBadgeButton.Content = errors > 0 ? errors + " 个错误" : warns + " 个警告";
                LogBadgeButton.Foreground = LookupBrush(errors > 0 ? "Brush.Err" : "Brush.Warn", Brushes.DarkOrange);
                LogBadgeButton.Background = LookupBrush("Brush.WarnBg", Brushes.LightYellow);
            }
            else
            {
                LogBadgeButton.Visibility = Visibility.Collapsed;
            }

            StatusDot.Fill = LookupBrush(errors > 0 ? "Brush.Err" : (warns > 0 ? "Brush.Warn" : "Brush.Muted3"), Brushes.Gray);
        }

        private Brush LookupBrush(string key, Brush fallback)
        {
            object resource = TryFindResource(key);
            return resource as Brush ?? fallback;
        }

        /// <summary>开扫前清零计数（徽章口径 = 本轮扫描的警告/错误）。</summary>
        private void ResetLogCounters()
        {
            lock (_logCountSync)
            {
                _warnCount = 0;
                _errorCount = 0;
            }
        }

        /// <summary>
        /// 订阅 <see cref="AppLogger.LogEmitted"/>：只关心 Warn / Error，用来点亮状态条徽章。
        /// 日志正文不再进界面——完整内容由 AppLogger 写 <c>Data\logs\app.log</c>。
        /// 事件可能在后台线程触发（目录构建、元数据核查），所以只累加计数并合并成一次刷新。
        /// </summary>
        private void OnLogEmitted(DateTime timestamp, string level, string text)
        {
            string tag = LogEntry.NormalizeTag(level);
            bool isError = string.Equals(tag, LogEntry.TagError, StringComparison.Ordinal);
            bool isWarn = string.Equals(tag, LogEntry.TagWarn, StringComparison.Ordinal);

            if (!isError && !isWarn)
            {
                return;
            }

            lock (_logCountSync)
            {
                if (isError)
                {
                    _errorCount++;
                }
                else
                {
                    _warnCount++;
                }

                if (_statusChromePending)
                {
                    return;
                }

                _statusChromePending = true;
            }

            try
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    lock (_logCountSync)
                    {
                        _statusChromePending = false;
                    }

                    if (!_closing)
                    {
                        UpdateStatusChrome();
                    }
                }));
            }
            catch (Exception)
            {
                // 窗口已关、Dispatcher 已停：丢掉这次刷新即可（文件日志早就写完了）
                lock (_logCountSync)
                {
                    _statusChromePending = false;
                }
            }
        }

        /// <summary>
        /// 打开运行日志文件。日志不再在窗口里显示（v6），状态条文案、警告徽章、
        /// 「更多」菜单与 Ctrl+L 都走这一个入口。系统没有关联程序时退回「在文件夹中选中」。
        /// </summary>
        public void OpenLogFile()
        {
            string path = _log != null ? _log.FilePath : null;

            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                Flash("日志文件还没生成：" + (string.IsNullOrEmpty(path) ? "数据目录不可写" : path));
                return;
            }

            try
            {
                var startInfo = new ProcessStartInfo();
                startInfo.FileName = path;
                startInfo.UseShellExecute = true;
                Process.Start(startInfo);
            }
            catch (Exception ex)
            {
                try
                {
                    var fallback = new ProcessStartInfo();
                    fallback.FileName = "explorer.exe";
                    fallback.Arguments = "/select,\"" + path + "\"";
                    fallback.UseShellExecute = true;
                    Process.Start(fallback);
                }
                catch (Exception)
                {
                    Flash("打开日志失败：" + ex.Message);
                }
            }
        }
    }
}
