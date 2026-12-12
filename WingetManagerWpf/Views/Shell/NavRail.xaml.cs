using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using WingetManagerWpf.Models;

namespace WingetManagerWpf.Views.Shell
{
    /// <summary>
    /// 左侧任务导航。自身不决定「切到哪」，只把点击翻译成
    /// <see cref="DestinationSelected"/> 事件，由外壳去改内容区。
    /// <para>
    /// 状态只有一个入口 <see cref="SyncTo"/>：外壳导航成功后回调一次，
    /// 五个按钮的选中态全部由它统一刷。任何按钮都不在点击里自己改 IsChecked ——
    /// 那样会出现「点了但没切过去，按钮却已经亮着」的假状态。
    /// </para>
    /// </summary>
    public partial class NavRail : UserControl
    {
        private const double WideWidth = 184;

        private const double CompactWidth = 60;

        /// <summary>用户点了某个目的地。</summary>
        public event Action<NavigationDestination> DestinationSelected;

        /// <summary>当前高亮的目的地（只由 <see cref="SyncTo"/> 改）。</summary>
        public NavigationDestination Current { get; private set; }

        public NavRail()
        {
            InitializeComponent();
            SyncTo(NavigationDestination.Packages);
        }

        /// <summary>把选中态同步到指定目的地。</summary>
        public void SyncTo(NavigationDestination destination)
        {
            Current = destination;
            ItemOverview.IsChecked = destination == NavigationDestination.Overview;
            ItemPackages.IsChecked = destination == NavigationDestination.Packages;
            ItemExport.IsChecked = destination == NavigationDestination.Export;
            ItemDiagnostics.IsChecked = destination == NavigationDestination.Diagnostics;
            ItemAbout.IsChecked = destination == NavigationDestination.About;

            // 清单是默认主页：它比其他四个更常驻，字号用 SemiBold 标出「这是家」
            ItemOverviewText.FontWeight = FontWeights.Normal;
        }

        /// <summary>
        /// 窄窗收窄：只留图标。文字用 Collapsed 而不是 Opacity=0 ——
        /// 后者仍占位，宽度压不下去，也仍会被屏幕阅读器读到。
        /// </summary>
        public void SetCompact(bool compact)
        {
            Width = compact ? CompactWidth : WideWidth;

            Visibility labelVisibility = compact ? Visibility.Collapsed : Visibility.Visible;
            ItemOverviewText.Visibility = labelVisibility;
            ItemPackagesText.Visibility = labelVisibility;
            ItemExportText.Visibility = labelVisibility;
            ItemDiagnosticsText.Visibility = labelVisibility;
            ItemAboutText.Visibility = labelVisibility;
            NavFooterText.Visibility = labelVisibility;
        }

        /// <summary>导出事务期间锁导航：锁住的不是「不许看」，而是「不许切换后丢失弹窗上下文」。</summary>
        public void SetLocked(bool locked)
        {
            IsEnabled = !locked;
        }

        /// <summary>底部那句提示跟着忙闲切换，让「为什么点不动」有个可见答案。</summary>
        public void SetBusyHint(bool busy)
        {
            NavFooterText.Text = busy ? "导出进行中…" : "Ctrl 1~5 切换";
        }

        private void OnItemClick(object sender, RoutedEventArgs e)
        {
            var button = sender as ToggleButton;
            if (button == null)
            {
                return;
            }

            NavigationDestination destination;
            if (!TryParseDestination(button.Name, out destination))
            {
                return;
            }

            // 点击后立刻把视觉打回真实状态：真正的切换由外壳决定，
            // 若外壳拒绝（如忙碌中），按钮不应停在「已按亮」的假态
            SyncTo(Current);

            Action<NavigationDestination> handler = DestinationSelected;
            if (handler != null)
            {
                handler(destination);
            }
        }

        private static bool TryParseDestination(string buttonName, out NavigationDestination destination)
        {
            switch (buttonName)
            {
                case "ItemOverview":
                    destination = NavigationDestination.Overview;
                    return true;
                case "ItemPackages":
                    destination = NavigationDestination.Packages;
                    return true;
                case "ItemExport":
                    destination = NavigationDestination.Export;
                    return true;
                case "ItemDiagnostics":
                    destination = NavigationDestination.Diagnostics;
                    return true;
                case "ItemAbout":
                    destination = NavigationDestination.About;
                    return true;
                default:
                    destination = NavigationDestination.Packages;
                    return false;
            }
        }
    }
}
