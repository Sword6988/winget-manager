using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WingetManagerWpf.Controls;
using WingetManagerWpf.Core;

namespace WingetManagerWpf.UiTest
{
    /// <summary>
    /// 布局断言：用离屏窗口树验证 <see cref="DialogSizer.FitToContent"/> 的尺寸收敛。
    /// <para>
    /// 这里复现的是导出对话框的结构而不是它的长相：一个固定宽度的窗口，根元素是带
    /// 18px 阴影留边的 Border，里面两页交替显示（表单页矮、成功页高且含折行文本）。
    /// 2026-12 连续两次出现「切到成功页后窗口还是表单页的高度、底部按钮被裁」，
    /// 那正是这套结构 + 量高的时序问题，所以它值得一条能自动跑的断言。
    /// </para>
    /// <para>
    /// 不显示任何窗口（离屏 Measure），也不需要 Theme 资源字典：这些断言只关心尺寸算术。
    /// </para>
    /// </summary>
    internal static class Program
    {
        private const double RootMargin = 18;

        private static int _passed;
        private static int _failed;
        private static string _case = string.Empty;

        [STAThread]
        private static int Main()
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            int mainThread = Thread.CurrentThread.ManagedThreadId;

            RunCase("U1 切页后按新页量高（成功页不被裁成表单页高度）", CaseFitAfterPageSwap);
            RunCase("U2 内容变矮时窗口跟着收缩（不留下一条空白）", CaseShrinkWhenContentShrinks);
            RunCase("U3 重复收敛不抖动（连续调用高度一致）", CaseRepeatedFitIsStable);
            RunCase("U4 内容为空时用 MinHeight 兜底", CaseMinHeightFloor);
            RunCase("U5 无 Owner 时居中不抛、高度照样收敛", CaseNullOwnerIsSafe);
            RunCase("U6 Loaded 优先级那一拍再量不改高度，且回调在 UI 线程", () => CaseLoadedFrameRefit(mainThread));
            RunCase("U7 导出路径判据要求文件真实存在（2.19.0 的陈旧路径回归）", CaseExportPathPolicy);

            Console.WriteLine(new string('=', 64));
            Console.WriteLine("总计: " + (_passed + _failed) + " 项断言, 通过 " + _passed + ", 失败 " + _failed);
            Console.WriteLine(_failed > 0 ? "结果: FAIL" : "结果: PASS");
            return _failed > 0 ? 1 : 0;
        }

        // ══════════════════════════ 用例 ══════════════════════════

        /// <summary>
        /// 核心回归：先量矮页、再显示高页、再量 —— 必须拿到高页的高度。
        /// 量高没作废测量缓存时，这里会拿到表单页的旧 DesiredSize，窗口高度不足，
        /// 成功页底部两行（打开文件夹 / 关闭）被裁在窗外。
        /// </summary>
        private static void CaseFitAfterPageSwap()
        {
            Window window;
            FrameworkElement root;
            FrameworkElement formPage;
            FrameworkElement successPage;
            BuildDialog(out window, out root, out formPage, out successPage);

            // 初始：表单页可见（XAML 初值 300 近似，真实对话框取值更小，这里刻意给大一点）
            formPage.Visibility = Visibility.Visible;
            successPage.Visibility = Visibility.Collapsed;
            window.Height = 300;
            DialogSizer.FitToContent(window, root);
            double formHeight = window.Height;

            // 切到成功页（ExportDialog 里就是这两个 Visibility 赋值）
            formPage.Visibility = Visibility.Collapsed;
            successPage.Visibility = Visibility.Visible;
            DialogSizer.FitToContent(window, root);
            double successHeight = window.Height;

            True(successHeight > formHeight, "① 成功页更高 → 窗口必须变高（" + N(successHeight) + " > " + N(formHeight) + "）");

            // Margin 算进 DesiredSize，所以整窗高度 ≥ 页面高度 + 上下留边（留 1px 取整余量）
            double needed = successPage.DesiredSize.Height + RootMargin * 2 - 1;
            True(successHeight >= needed,
                 "② 窗口高度覆盖整页内容（" + N(successHeight) + " ≥ " + N(needed) + "，否则底部被裁）");

            // 反向边界：如果量的是旧页，高度会等于 formHeight —— 那种情况上一条必然失败，
            // 这里再显式确认两页高度确实不同，避免「两页一样高」让 ① 变成永真。
            True(needed > formHeight, "③ 两页内容高度确有差异（否则本用例无意义）");
        }

        /// <summary>从成功页切回表单页：窗口要收回去，不能留下一条空白。</summary>
        private static void CaseShrinkWhenContentShrinks()
        {
            Window window;
            FrameworkElement root;
            FrameworkElement formPage;
            FrameworkElement successPage;
            BuildDialog(out window, out root, out formPage, out successPage);

            formPage.Visibility = Visibility.Visible;
            successPage.Visibility = Visibility.Collapsed;
            DialogSizer.FitToContent(window, root);
            double formHeight = window.Height;

            formPage.Visibility = Visibility.Collapsed;
            successPage.Visibility = Visibility.Visible;
            DialogSizer.FitToContent(window, root);
            double grew = window.Height;

            formPage.Visibility = Visibility.Visible;
            successPage.Visibility = Visibility.Collapsed;
            DialogSizer.FitToContent(window, root);
            double back = window.Height;

            True(grew > back, "① 切回矮页 → 窗口高度下降（" + N(back) + " < " + N(grew) + "）");
            True(Math.Abs(back - formHeight) <= 1, "② 回到与首次一致的高度（" + N(back) + " ≈ " + N(formHeight) + "）");
        }

        /// <summary>同一内容连续收敛 5 次，高度必须完全一致（没有「越量越高」的累积误差）。</summary>
        private static void CaseRepeatedFitIsStable()
        {
            Window window;
            FrameworkElement root;
            FrameworkElement formPage;
            FrameworkElement successPage;
            BuildDialog(out window, out root, out formPage, out successPage);

            formPage.Visibility = Visibility.Collapsed;
            successPage.Visibility = Visibility.Visible;
            DialogSizer.FitToContent(window, root);
            double baseline = window.Height;

            bool stable = true;
            for (int i = 0; i < 4; i++)
            {
                DialogSizer.FitToContent(window, root);
                if (Math.Abs(window.Height - baseline) > 0.5)
                {
                    stable = false;
                }
            }

            True(stable, "① 连续 5 次收敛高度一致（基线 " + N(baseline) + "）");
        }

        /// <summary>空内容不能缩成一条线：MinHeight 是最后一道兜底。</summary>
        private static void CaseMinHeightFloor()
        {
            var root = new Border { Margin = new Thickness(RootMargin) };
            var window = new Window { Width = 560, Height = 300, Content = root };

            root.Measure(new Size(560, double.PositiveInfinity));
            True(root.DesiredSize.Height < DialogSizer.MinHeight,
                 "① 空内容的 DesiredSize 确实低于兜底值（" + N(root.DesiredSize.Height) + "）");

            DialogSizer.FitToContent(window, root);
            Equal(DialogSizer.MinHeight, window.Height, "② 空内容 → 高度收到 MinHeight");
        }

        /// <summary>无 Owner（独立弹出）时居中逻辑必须直接跳过，而不是抛异常。</summary>
        private static void CaseNullOwnerIsSafe()
        {
            Window window;
            FrameworkElement root;
            FrameworkElement formPage;
            FrameworkElement successPage;
            BuildDialog(out window, out root, out formPage, out successPage);

            formPage.Visibility = Visibility.Collapsed;
            successPage.Visibility = Visibility.Visible;
            True(window.Owner == null, "① 前提：这扇窗没有 Owner");

            try
            {
                DialogSizer.FitToContent(window, root);
                DialogSizer.CenterOnOwner(window);
                True(true, "② 无 Owner 时居中不抛异常");
            }
            catch (Exception ex)
            {
                True(false, "② 无 Owner 时抛了 " + ex.GetType().Name + "：" + ex.Message);
            }

            True(window.Height > 0, "③ 高度仍已收敛（" + N(window.Height) + "）");
        }

        /// <summary>
        /// ExportDialog 的兜底那一拍：延到 <see cref="DispatcherPriority.Loaded"/> 再量一次，
        /// 必须 (a) 真的在 UI 线程上跑，(b) 不会因为二次量高把窗口撑大。
        /// </summary>
        private static void CaseLoadedFrameRefit(int mainThread)
        {
            Window window;
            FrameworkElement root;
            FrameworkElement formPage;
            FrameworkElement successPage;
            BuildDialog(out window, out root, out formPage, out successPage);

            formPage.Visibility = Visibility.Collapsed;
            successPage.Visibility = Visibility.Visible;
            DialogSizer.FitToContent(window, root);
            double first = window.Height;

            double second = -1;
            int callbackThread = -1;
            bool ran = false;

            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                callbackThread = Thread.CurrentThread.ManagedThreadId;
                DialogSizer.FitToContent(window, root);
                second = window.Height;
                ran = true;
                frame.Continue = false;
            }));

            // 只推进队列到 Loaded 优先级：这条路径与真窗口 Show 后的时序一致
            Dispatcher.PushFrame(frame);

            True(ran, "① Loaded 优先级的回调确实执行了");
            Equal(mainThread, callbackThread, "② 回调跑在 UI 线程（线程亲和没有被破坏）");
            True(Math.Abs(second - first) <= 0.5, "③ 二次收敛不改高度（" + N(second) + " ≈ " + N(first) + "，无抖动）");
        }

        // ══════════════════════════ 窗口树 ══════════════════════════

        /// <summary>
        /// 搭出与 ExportDialog 同构的窗口：560 宽、根 Border 带 18px 阴影留边、
        /// 表单页（矮）与成功页（高、含折行文本与文件行）叠在同一个 Grid 里交替显示。
        /// </summary>
        private static void BuildDialog(out Window window, out FrameworkElement root,
                                        out FrameworkElement formPage, out FrameworkElement successPage)
        {
            var form = new StackPanel();
            form.Children.Add(Row(34));
            form.Children.Add(Row(22));
            form.Children.Add(Row(22));
            form.Children.Add(Row(34));

            var success = new StackPanel();

            // ✓ 徽章 56 + 4 行文件清单 + 两条折行提示（真实成功页的构成）
            success.Children.Add(new Border { Width = 56, Height = 56, Margin = new Thickness(0, 0, 0, 14) });
            success.Children.Add(Row(22));
            success.Children.Add(Row(22));
            success.Children.Add(Row(22));
            success.Children.Add(Row(22));
            success.Children.Add(Wrapped("导出后把这几个文件一起拷到新机器上；"
                                         + "恢复脚本会先做环境准备，再执行 winget import，"
                                         + "期间会要求确认整机软件升级，按回车可跳过。"));
            success.Children.Add(Wrapped("清单里已下架的包会被自动跳过，不影响其余安装；"
                                         + "商店来源的包恢复时可能需要登录微软商店。"));

            var host = new Grid();
            host.Children.Add(form);
            host.Children.Add(success);

            var rootBorder = new Border
            {
                Margin = new Thickness(RootMargin),
                Child = host
            };

            window = new Window
            {
                Width = 560,
                Height = 300,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Content = rootBorder
            };

            root = rootBorder;
            formPage = form;
            successPage = success;
        }

        private static Border Row(double height)
        {
            return new Border { Height = height, Margin = new Thickness(0, 0, 0, 10) };
        }

        private static TextBlock Wrapped(string text)
        {
            return new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Margin = new Thickness(0, 14, 0, 0)
            };
        }

        // ══════════════════════════ 断言 ══════════════════════════

        /// <summary>
        /// 回归：2.19.0 把「上次导出路径」的判据写成「所在目录存在即可」，于是更早版本
        /// 遗留在 settings.json 里的 <c>D:\apps.json</c> 被当成有效记忆，升级后首跑把三产物
        /// 写进了 D 盘根目录。判据收紧为「文件也存在」，本用例锁住这条边界。
        /// </summary>
        private static void CaseExportPathPolicy()
        {
            string dir = Path.Combine(Path.GetTempPath(), "wm-u7-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);

            try
            {
                string existing = Path.Combine(dir, "apps.json");
                File.WriteAllText(existing, "{}");

                True(ExportPathPolicy.IsUsable(existing),
                     "文件与目录都在 → 可用（上次导出过的路径照常记住）");

                True(!ExportPathPolicy.IsUsable(Path.Combine(dir, "stale.json")),
                     "目录在但文件不在 → 不可用（正是 D 盘根目录那种陈旧值）");

                True(!ExportPathPolicy.IsUsable(Path.Combine(dir, "no-such-dir", "apps.json")),
                     "目录都不在 → 不可用");

                True(!ExportPathPolicy.IsUsable(null) && !ExportPathPolicy.IsUsable(string.Empty),
                     "空值与 null → 不可用（首次运行没有记忆）");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        private static void RunCase(string title, Action body)
        {
            _case = title;
            Console.WriteLine("── " + title);
            try
            {
                body();
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("[FAIL] 用例抛异常：" + ex.GetType().Name + " " + ex.Message);
            }
        }

        private static void True(bool condition, string what)
        {
            if (condition)
            {
                _passed++;
                Console.WriteLine("[PASS] " + what);
            }
            else
            {
                _failed++;
                Console.WriteLine("[FAIL] " + what);
            }
        }

        private static void Equal(double expected, double actual, string what)
        {
            True(Math.Abs(expected - actual) <= 0.5,
                 what + "（期望 " + N(expected) + "，实际 " + N(actual) + "）");
        }

        private static void Equal(int expected, int actual, string what)
        {
            True(expected == actual, what + "（期望 " + expected + "，实际 " + actual + "）");
        }

        private static string N(double value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
