using System;
using System.Windows;
using System.Windows.Controls;
using WingetManagerWpf.Core;
using WingetManagerWpf.ViewModels;

namespace WingetManagerWpf.Views.Pages
{
    /// <summary>
    /// 导出中心页：展示「能导出多少 / 导到哪 / 会生成什么」，真正落盘仍交给
    /// <see cref="Views.ExportDialog"/>（一次事务、一套 GBK 预检、一份成功页，不重复实现）。
    /// </summary>
    public partial class ExportPage : UserControl
    {
        /// <summary>请求打开导出对话框（含前置检查）。</summary>
        public event Action ExportRequested;

        /// <summary>去软件清单勾选。</summary>
        public event Action GoSelectRequested;

        /// <summary>打开导出目录。</summary>
        public event Action OpenExportDirRequested;

        public ExportPage()
        {
            InitializeComponent();
        }

        /// <summary>按快照刷新。</summary>
        public void Update(ShellSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return;
            }

            SelectedCountText.Text = snapshot.SelectedCount.ToString();
            ExportPathText.Text = string.IsNullOrEmpty(snapshot.ExportPath)
                ? AppPaths.DefaultExportPath()
                : snapshot.ExportPath;

            bool hasSelection = snapshot.SelectedCount > 0;
            ExportButton.IsEnabled = hasSelection && !snapshot.IsScanning;

            if (snapshot.IsScanning)
            {
                ExportStateText.Text = Strings.FlashScanningBusy;
            }
            else if (hasSelection)
            {
                ExportStateText.Text = "可以导出了：点「立即导出…」选择保存位置；或回软件清单，勾选后点浮条上的「导出配置」就地导出。";
            }
            else
            {
                ExportStateText.Text = Strings.FlashExportNeedsSelection;
            }
        }

        private void OnExportClick(object sender, RoutedEventArgs e)
        {
            Action handler = ExportRequested;
            if (handler != null)
            {
                handler();
            }
        }

        private void OnGoSelectClick(object sender, RoutedEventArgs e)
        {
            Action handler = GoSelectRequested;
            if (handler != null)
            {
                handler();
            }
        }

        private void OnOpenExportDirClick(object sender, RoutedEventArgs e)
        {
            Action handler = OpenExportDirRequested;
            if (handler != null)
            {
                handler();
            }
        }
    }
}
