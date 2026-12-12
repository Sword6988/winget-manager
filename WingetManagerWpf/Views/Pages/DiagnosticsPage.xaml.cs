using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WingetManagerWpf.Core;
using WingetManagerWpf.Services;
using WingetManagerWpf.ViewModels;
using WingetManagerWpf.Views.Shell;

namespace WingetManagerWpf.Views.Pages
{
    /// <summary>
    /// 设置与诊断页。依赖面刻意缩小到「服务 + 快照」：
    /// 缓存条目数与日志路径直接问服务（它们本身就是唯一真相），
    /// 计数与版本走 <see cref="ShellSnapshot"/>，页面不持有 ViewModel。
    /// </summary>
    public partial class DiagnosticsPage : UserControl
    {
        private readonly AppServices _services;

        /// <summary>刷新时同步单选按钮会触发 Checked，用它挡住「回填也算用户操作」。</summary>
        private bool _syncingTheme;

        /// <summary>查看 winget 修复引导。</summary>
        public event Action GuideRequested;

        /// <summary>打开数据目录。</summary>
        public event Action OpenDataDirRequested;

        /// <summary>打开日志文件。</summary>
        public event Action OpenLogRequested;

        /// <summary>复制诊断信息（由外壳实现：它才有 <c>BuildDiagnosticText</c> 与脱敏逻辑）。</summary>
        public event Action CopyDiagnosticsRequested;

        /// <summary>缓存已被清空（外壳据此刷新快照 / 提示）。</summary>
        public event Action CacheCleared;

        public DiagnosticsPage(AppServices services)
        {
            if (services == null)
            {
                throw new ArgumentNullException("services");
            }

            _services = services;
            InitializeComponent();
        }

        /// <summary>按快照刷新。</summary>
        public void Update(ShellSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return;
            }

            // winget：未找到时点变黄、文案给出原因，而不是只写「未知」
            bool hasWinget = snapshot.HasWinget;
            WingetDot.Fill = (Brush)FindResource(hasWinget ? "Brush.Accent" : "Brush.Warn");
            WingetStateText.Text = hasWinget ? "winget 已就绪" : "未检测到 winget";
            WingetPathText.Text = hasWinget
                ? snapshot.WingetExe
                : "未在系统路径与常见安装位置找到 winget";
            WingetDetailText.Text = hasWinget
                ? "版本 " + (string.IsNullOrEmpty(snapshot.WingetVersion) ? "未知" : snapshot.WingetVersion)
                : (string.IsNullOrEmpty(snapshot.WingetError) ? "点右侧「修复引导」查看安装步骤。" : snapshot.WingetError);

            DataDirText.Text = snapshot.DataDir;
            DataDirText.ToolTip = snapshot.DataDir;

            int cacheCount = _services.Cache.Count;
            CacheCountText.Text = cacheCount + " 条";
            LogPathText.Text = string.IsNullOrEmpty(snapshot.LogPath) ? "（本次运行未创建日志文件）" : snapshot.LogPath;
            LogPathText.ToolTip = snapshot.LogPath;

            // 回填主题选择：显示的是**已生效**的主题，而不是设置里待生效的那个
            _syncingTheme = true;
            LightThemeOption.IsChecked = snapshot.Theme != AppTheme.Dark;
            DarkThemeOption.IsChecked = snapshot.Theme == AppTheme.Dark;
            _syncingTheme = false;
        }

        /// <summary>
        /// 保存主题偏好。只在真的换了选择时写盘；写盘失败不弹框（设置页不该因为
        /// 一个只读目录就打断排查），改为就地提示。
        /// </summary>
        private void OnThemeChanged(object sender, RoutedEventArgs e)
        {
            if (_syncingTheme)
            {
                return;
            }

            var radio = sender as RadioButton;
            if (radio == null)
            {
                return;
            }

            AppTheme target = radio == DarkThemeOption ? AppTheme.Dark : AppTheme.Light;
            string desired = ThemeService.ToSetting(target);

            if (_services.Settings == null || _services.SettingsStore == null)
            {
                ThemeHintText.Text = "设置不可写，本次选择不会保存。";
                return;
            }

            _services.Settings.Theme = desired;
            _services.SettingsStore.Save(_services.Settings);

            string label = target == AppTheme.Dark ? "深色" : "浅色";
            ThemeHintText.Text = desired == ThemeService.ToSetting(ThemeService.Applied)
                ? "当前已在使用" + label + "主题。"
                : "已保存为" + label + "主题，重启程序后生效（本版不支持运行时热切换）。";
        }

        private void OnGuideClick(object sender, RoutedEventArgs e)
        {
            Action handler = GuideRequested;
            if (handler != null)
            {
                handler();
            }
        }

        private void OnOpenDataDirClick(object sender, RoutedEventArgs e)
        {
            Action handler = OpenDataDirRequested;
            if (handler != null)
            {
                handler();
            }
        }

        private void OnOpenLogClick(object sender, RoutedEventArgs e)
        {
            Action handler = OpenLogRequested;
            if (handler != null)
            {
                handler();
            }
        }

        private void OnCopyDiagnosticsClick(object sender, RoutedEventArgs e)
        {
            Action handler = CopyDiagnosticsRequested;
            if (handler != null)
            {
                handler();
            }
        }

        /// <summary>
        /// 清缓存。用 MessageBox 而不是自绘确认框：这是一次「不可撤销但代价很低」的瞬决，
        /// 自绘只会多一套要维护的对话框 chrome。确认后清条目并保留空 schema 文件。
        /// </summary>
        private void OnClearCacheClick(object sender, RoutedEventArgs e)
        {
            int before = _services.Cache.Count;
            if (before == 0)
            {
                CacheHintText.Text = "缓存已经是空的，无需清理。";
                return;
            }

            Window owner = Window.GetWindow(this);
            MessageBoxResult answer = owner == null
                ? MessageBox.Show("清空 " + before + " 条元数据缓存？勾选记录不会受影响。",
                                  "清理缓存", MessageBoxButton.OKCancel, MessageBoxImage.Question)
                : MessageBox.Show(owner,
                                  "清空 " + before + " 条元数据缓存？勾选记录不会受影响。",
                                  "清理缓存", MessageBoxButton.OKCancel, MessageBoxImage.Question);

            if (answer != MessageBoxResult.OK)
            {
                return;
            }

            try
            {
                int removed = _services.Cache.Clear();
                CacheCountText.Text = _services.Cache.Count + " 条";
                CacheHintText.Text = removed > 0
                    ? "已清空 " + removed + " 条缓存。下次扫描会重新判定，首次扫描会稍慢一点。"
                    : "缓存已经是空的，无需清理。";

                Action handler = CacheCleared;
                if (handler != null)
                {
                    handler();
                }
            }
            catch (Exception ex)
            {
                if (_services.Log != null)
                {
                    _services.Log.Warn("清理缓存失败：" + ex.Message);
                }

                CacheHintText.Text = "清理失败：" + ex.Message + "（缓存文件可能被占用，稍后再试）";
            }
        }
    }
}
