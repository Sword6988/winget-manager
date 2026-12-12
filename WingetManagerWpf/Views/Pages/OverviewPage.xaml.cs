using System;
using System.Windows;
using System.Windows.Controls;
using WingetManagerWpf.ViewModels;

namespace WingetManagerWpf.Views.Pages
{
    /// <summary>
    /// 概览页：只读不写。所有数值来自 <see cref="ShellSnapshot"/>，
    /// 所有动作都以事件交给外壳，页面自己不碰业务对象。
    /// </summary>
    public partial class OverviewPage : UserControl
    {
        /// <summary>要求扫描（扫描中则要求取消）。</summary>
        public event Action ScanRequested;

        /// <summary>去软件清单。</summary>
        public event Action GoPackagesRequested;

        /// <summary>去导出中心。</summary>
        public event Action GoExportRequested;

        /// <summary>查看 winget 修复引导。</summary>
        public event Action GuideRequested;

        public OverviewPage()
        {
            InitializeComponent();
        }

        /// <summary>按快照刷新。外壳在导航进入与计数变化时各调一次，幂等。</summary>
        public void Update(ShellSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return;
            }

            HintText.Text = snapshot.OverviewHint;
            TotalText.Text = snapshot.TotalCount.ToString();
            ReinstallableText.Text = snapshot.ReinstallableCount.ToString();
            SelectedText.Text = snapshot.SelectedCount.ToString();
            UnsupportedText.Text = snapshot.UnsupportedCount.ToString();

            ScanButton.Content = snapshot.ScanButtonText;

            // 没有 winget 时「扫描」没有意义：禁用并把原因写在旁边，比让它点了没反应强
            ScanButton.IsEnabled = snapshot.HasWinget;
            ScanStateText.Text = snapshot.HasWinget
                ? snapshot.SubTitle
                : "扫描依赖 winget，装好后回来点这里即可。";

            WingetWarnCard.Visibility = snapshot.HasWinget ? Visibility.Collapsed : Visibility.Visible;
            WingetWarnDetail.Text = string.IsNullOrEmpty(snapshot.WingetError)
                ? "未在系统路径与常见安装位置找到 winget，无法读取已安装软件清单。"
                : snapshot.WingetError;
        }

        private void OnScanClick(object sender, RoutedEventArgs e)
        {
            Action handler = ScanRequested;
            if (handler != null)
            {
                handler();
            }
        }

        private void OnGoPackagesClick(object sender, RoutedEventArgs e)
        {
            Action handler = GoPackagesRequested;
            if (handler != null)
            {
                handler();
            }
        }

        private void OnGoExportClick(object sender, RoutedEventArgs e)
        {
            Action handler = GoExportRequested;
            if (handler != null)
            {
                handler();
            }
        }

        private void OnGuideClick(object sender, RoutedEventArgs e)
        {
            Action handler = GuideRequested;
            if (handler != null)
            {
                handler();
            }
        }
    }
}
