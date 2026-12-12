using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WingetManagerWpf.Core;

namespace WingetManagerWpf.Views.Pages
{
    /// <summary>
    /// 帮助与关于页。快捷键表在这里由代码生成：11 条的 XAML 会把文件撑成
    /// 一大堆重复的 Grid，而它们的结构完全一致，只是键位与说明不同。
    /// </summary>
    public partial class AboutPage : UserControl
    {
        private static readonly string[,] Shortcuts =
        {
            { "Ctrl F", "聚焦搜索框（在任意目的地都可用，会自动切回软件清单）" },
            { "Ctrl A", "勾选当前视图里全部可重装的软件" },
            { "Ctrl Shift A", "清空勾选（只清当前视图；有筛选时不影响视图外）" },
            { "Ctrl I", "反选当前视图" },
            { "Ctrl Z", "撤销上一次「减少勾选」的动作" },
            { "Ctrl E", "打开导出对话框（等同「导出中心 · 立即导出」）" },
            { "Ctrl L", "用系统默认程序打开运行日志文件" },
            { "F5", "重新扫描；扫描进行中则取消扫描" },
            { "Esc", "关浮层 → 清搜索词 → 退出筛选 → 回到软件清单" },
            { "Ctrl 1 ~ 5", "依次切换到概览 / 软件清单 / 导出中心 / 设置诊断 / 帮助关于" },
            { "↑ ↓", "在列表行之间移动键盘焦点（不滚动整页）" }
        };

        /// <summary>复制诊断信息。</summary>
        public event Action CopyDiagnosticsRequested;

        /// <summary>打开日志文件。</summary>
        public event Action OpenLogRequested;

        public AboutPage()
        {
            InitializeComponent();
            VersionText.Text = Strings.AboutVersionLine();
            BuildShortcuts();
        }

        /// <summary>
        /// 数据文件位置随模式变化（便携 / 普通），每次进入页面重读一次；
        /// 版本号是编译期常量，构造时写一次就够。
        /// </summary>
        public void Refresh()
        {
            DataFileText.Text = "数据目录：" + AppPaths.DataDir
                                + "\n勾选记录：" + AppPaths.SelectionFile
                                + "\n设置文件：" + AppPaths.SettingsFile;
        }

        private void BuildShortcuts()
        {
            for (int i = 0; i < Shortcuts.GetLength(0); i++)
            {
                ShortcutHost.Children.Add(BuildRow(Shortcuts[i, 0], Shortcuts[i, 1], i));
            }
        }

        private UIElement BuildRow(string keys, string description, int index)
        {
            var row = new Grid();
            row.Margin = new Thickness(0, index == 0 ? 0 : 6, 0, 0);
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition());

            var label = new Border();
            label.Padding = new Thickness(7, 2, 7, 2);
            label.Margin = new Thickness(0, 0, 12, 0);
            label.HorizontalAlignment = HorizontalAlignment.Left;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.CornerRadius = new CornerRadius(4);
            label.Background = (Brush)FindResource("Brush.ChipBg");
            label.BorderBrush = (Brush)FindResource("Brush.Line");
            label.BorderThickness = new Thickness(1);

            var keyText = new TextBlock();
            keyText.Text = keys;
            keyText.FontFamily = (FontFamily)FindResource("FontFamily.Mono");
            keyText.FontSize = (double)FindResource("FontSize.Micro");
            keyText.Foreground = (Brush)FindResource("Brush.Text");
            label.Child = keyText;

            Grid.SetColumn(label, 0);
            row.Children.Add(label);

            var desc = new TextBlock();
            desc.Text = description;
            desc.TextWrapping = TextWrapping.Wrap;
            desc.VerticalAlignment = VerticalAlignment.Center;
            desc.FontSize = (double)FindResource("FontSize.Small");
            desc.Foreground = (Brush)FindResource("Brush.Muted");
            Grid.SetColumn(desc, 1);
            row.Children.Add(desc);

            return row;
        }

        private void OnCopyDiagnosticsClick(object sender, RoutedEventArgs e)
        {
            Action handler = CopyDiagnosticsRequested;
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
    }
}
