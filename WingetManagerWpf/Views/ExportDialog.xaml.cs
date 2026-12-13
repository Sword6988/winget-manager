using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WingetManagerWpf.Controls;
using WingetManagerWpf.Core;
using WingetManagerWpf.Models;
using WingetManagerWpf.Services;

namespace WingetManagerWpf.Views
{
    /// <summary>
    /// 导出对话框。表单页负责「写哪儿」，成功页负责「写了什么、之后怎么用」。
    /// <para>
    /// 职责边界：本类只做 UI 与落盘的**编排**——三产物的字节内容全部来自
    /// <see cref="ExportProfiles"/>（编码规则都在那边，别在这里二次处理）。
    /// 导出**确实落盘**后把 <c>settings.ExportPath</c> 写回并落盘，下次打开由
    /// <c>MainWindow.ResolveExportInitialPath</c> 读回来当初始值（目录已不在则回落到默认导出目录）。
    /// </para>
    /// <para>
    /// 模态窗口 + <see cref="Window.ShowDialog"/>：导出过程中主窗口必须不可交互，
    /// 否则用户能在写盘途中再点一次「导出配置」，两条链同时改同一个 bat。
    /// </para>
    /// </summary>
    public partial class ExportDialog : Window
    {
        /// <summary>文件清单行字号（8.5pt * 96 / 72）。</summary>
        private const double FileRowFontSize = 11.3;

        /// <summary>文件清单里「清单文件 / 恢复脚本 / 待装页面」列的固定宽。</summary>
        private const double FileKindColumnWidth = 66;

        /// <summary>
        /// 文件名里额外要拦的字符。取 <see cref="Path.GetInvalidFileNameChars"/> 的并集是保守做法：
        /// 不同 Windows 版本返回的集合不完全一致（例如 ':' 在部分 API 上不返回），
        /// 而 winget 清单是要拷到别的机器上用的，宁严不宽。
        /// </summary>
        private static readonly char[] StrictInvalidNameChars =
            new char[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' };

        private readonly IList<Package> _selected;
        private readonly IList<Package> _allPackages;
        private readonly string _wingetVersion;
        private readonly AppLogger _log;
        private readonly AppSettings _settings;
        private readonly SettingsStore _settingsStore;

        /// <summary>勾选项里来自 msstore 的包数（hint 与成功页提示都要用）。</summary>
        private readonly int _msStoreCount;

        private string _destPath = string.Empty;
        private bool _exporting;

        /// <summary>
        /// 构造导出对话框。
        /// </summary>
        /// <param name="selected">已勾选的可重装包（写进清单的那批）。</param>
        /// <param name="allPackages">全部包（生成「无法自动重装清单」用）。</param>
        /// <param name="wingetVersion">当前 winget 版本号，写进清单的 WinGetVersion 字段。</param>
        /// <param name="initialPath">初始导出路径（通常是「上次导出路径」推导出来的）。</param>
        /// <param name="log">全局日志（界面与文件同源）。</param>
        /// <param name="settings">设置对象，导出成功后回写 ExportPath。</param>
        /// <param name="settingsStore">设置的持久化入口，负责把 ExportPath 落盘。</param>
        public ExportDialog(IList<Package> selected, IList<Package> allPackages, string wingetVersion,
                            string initialPath, AppLogger log, AppSettings settings, SettingsStore settingsStore)
        {
            InitializeComponent();

            _selected = selected ?? new List<Package>();
            _allPackages = allPackages ?? new List<Package>();
            _wingetVersion = string.IsNullOrEmpty(wingetVersion) ? "1.10.0" : wingetVersion;
            _log = log;
            _settings = settings;
            _settingsStore = settingsStore;
            _msStoreCount = ExportProfiles.SourceBreakdown(_selected).MsStore;

            Title = Strings.ExportTitle;
            // 顶栏写应用名、正文大标题写动作（导出配置）：
            // 两处都写「导出配置」会让同一个词在 20px 内出现两次，读起来像标题没设好。
            // 外壳的 Title（20 号）留空不用，只填 Subtitle（11.5 次级灰）。
            Chrome.Subtitle = Strings.WindowTitle;
            FormTitle.Text = Strings.ExportTitle;
            FormDesc.Text = Strings.ExportDescription(_selected.Count);

            ChangeButton.Content = Strings.ExportButtonChange;
            CancelButton.Content = Strings.ExportButtonCancel;
            PrimaryButton.Content = Strings.ExportButtonNow;
            CloseButton.Content = Strings.ExportButtonClose;
            OpenFolderLabel.Text = Strings.ExportOpenFolder;
            BatTipText.Text = Strings.ExportSuccessBatTip;
            ListTipText.Text = Strings.ExportSuccessListTip;
            ScriptWarnText.Text = Strings.ExportRestoreScriptMissing;

            // 「导出后打开文件夹」默认勾选：用户导出完最想干的事就是去看看文件在不在
            OpenFolderCheck.IsChecked = true;

            ChangeButton.Click += OnChangeClick;
            CancelButton.Click += delegate { Close(); };
            PrimaryButton.Click += OnPrimaryClick;
            CloseButton.Click += OnCloseClick;
            PreviewKeyDown += OnPreviewKeyDown;

            // 首帧量准高度（SizeToContent=Manual）：无边框透明窗用 SizeToContent=Height
            // 会先按 XAML 初值显示一帧、再跳到内容高度
            Loaded += delegate { DialogSizer.FitToContent(this, Chrome.Card); };

            string start = initialPath;
            if (string.IsNullOrEmpty(start))
            {
                start = AppPaths.DefaultExportPath();
            }

            SetDestination(start);
        }

        /// <summary>导出结果；未导出成功时为 null。</summary>
        public ExportResult Result { get; private set; }

        // ══════════════════════════ 表单页 ══════════════════════════

        private void SetDestination(string path)
        {
            _destPath = path ?? string.Empty;
            PathBox.Text = _destPath;
            PathBox.ToolTip = _destPath;
            PathBox.CaretIndex = _destPath.Length;
            UpdateHint();
        }

        /// <summary>
        /// 按「目标是否存在 / 文件名是否合法 / 文件名能否转 GBK」刷新 hint 与主按钮文案。
        /// <para>
        /// GBK 预检放在这里（而不是等写盘时失败）：恢复脚本是 <c>chcp 936</c> 的 bat，
        /// 文件名里有 GBK 编不出来的字符时，三产物里的 bat 直接生不出来。用户当时只看到
        /// 「导出完成」，等重装系统才发现少了一个文件 —— 所以要在点「导出」之前就拦住，
        /// 并且「改了名 / 换了目录」之后要能自动恢复可用（本方法会走到末尾的 IsEnabled = true）。
        /// </para>
        /// </summary>
        private void UpdateHint()
        {
            if (_exporting)
            {
                return;
            }

            if (HasInvalidFileName(_destPath))
            {
                HintText.Foreground = ThemeLookup.GetBrush(this, "Brush.Err", Brushes.IndianRed);
                HintText.Text = Strings.ExportInvalidFileName;
                PrimaryButton.IsEnabled = false;
                PrimaryButton.Content = Strings.ExportButtonNow;
                return;
            }

            if (!IsGbkEncodable(StrictFileNameOf(_destPath)))
            {
                HintText.Foreground = ThemeLookup.GetBrush(this, "Brush.Err", Brushes.IndianRed);
                HintText.Text = Strings.ExportFilenameGbkInvalid;
                PrimaryButton.IsEnabled = false;
                PrimaryButton.Content = Strings.ExportButtonNow;
                return;
            }

            bool exists = false;
            try
            {
                exists = File.Exists(_destPath);
            }
            catch (Exception)
            {
                // 路径长到 API 都不接受时按「不存在」处理，写盘阶段会给出真正的错误
                exists = false;
            }

            var builder = new StringBuilder();
            builder.Append(exists ? Strings.ExportHintOverwrite : Strings.ExportHintNormal);
            if (_msStoreCount > 0)
            {
                builder.Append(Strings.ExportMsStoreSuffix(_msStoreCount));
            }

            builder.Append(Strings.ExportSameDirSuffix(StemOf(_destPath)));

            HintText.Text = builder.ToString();
            HintText.Foreground = exists
                ? ThemeLookup.GetBrush(this, "Brush.Warn", Brushes.DarkGoldenrod)
                : ThemeLookup.GetBrush(this, "Brush.Muted2", Brushes.Gray);
            PrimaryButton.Content = exists ? Strings.ExportButtonOverwrite : Strings.ExportButtonNow;
            PrimaryButton.IsEnabled = true;
        }

        private void OnChangeClick(object sender, RoutedEventArgs e)
        {
            var picker = new Microsoft.Win32.SaveFileDialog();
            picker.Title = Strings.ExportPickTitle;
            picker.Filter = Strings.ExportPickFilter + "|*.json";
            picker.DefaultExt = ".json";
            picker.AddExtension = true;

            // 覆盖确认由本对话框自己的 hint +「覆盖导出」按钮承担，系统再弹一次会重复
            picker.OverwritePrompt = false;

            try
            {
                string full = Path.GetFullPath(_destPath);
                picker.FileName = Path.GetFileName(full);
                string directory = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                {
                    picker.InitialDirectory = directory;
                }
            }
            catch (Exception)
            {
                // 上次的路径含非法字符或已不可解析：交给对话框用系统默认目录
            }

            if (picker.ShowDialog(this) != true)
            {
                return;
            }

            string chosen = picker.FileName;
            if (string.IsNullOrEmpty(chosen))
            {
                return;
            }

            // 用户可能手输成 apps.txt：强制回 .json，否则 winget import -i 会拒收
            if (!string.Equals(Path.GetExtension(chosen), ".json", StringComparison.OrdinalIgnoreCase))
            {
                chosen = Path.ChangeExtension(chosen, ".json");
            }

            SetDestination(chosen);
        }

        private void OnPrimaryClick(object sender, RoutedEventArgs e)
        {
            if (_exporting)
            {
                return;
            }

            // 双击/回车也可能绕过 UpdateHint：这里再确认一次（非法名与 GBK 都拦住）
            if (HasInvalidFileName(_destPath) || !IsGbkEncodable(StrictFileNameOf(_destPath)))
            {
                UpdateHint();
                return;
            }

            BeginExport();
        }

        private void BeginExport()
        {
            string dest = _destPath;

            _exporting = true;
            PrimaryButton.IsEnabled = false;
            ChangeButton.IsEnabled = false;
            CancelButton.IsEnabled = false;
            HintText.Foreground = ThemeLookup.GetBrush(this, "Brush.Muted2", Brushes.Gray);
            HintText.Text = Strings.ExportBusy;
            Mouse.OverrideCursor = Cursors.Wait;

            try
            {
                if (_log != null)
                {
                    _log.Info(Strings.LogExportStart(_selected.Count, dest));
                }

                ExportResult result = ExportProfiles.WriteAll(
                    dest, _selected, _allPackages, _wingetVersion, _log);

                Result = result;

                // 记住本次路径，供下次打开当初始值。**只有清单真的落盘才记**：
                // 记一条指向不存在文件的路径，下次一打开就停在「覆盖导出」上，
                // 用户以为自己上次导出过。清单写失败会直接抛（走不到这里），
                // 这里是兜住「返回了结果但文件不在」的极端情况。
                if (_settings != null && result != null && !string.IsNullOrEmpty(result.JsonPath)
                    && SafeFileExists(result.JsonPath))
                {
                    _settings.ExportPath = result.JsonPath;
                    if (_settingsStore != null)
                    {
                        _settingsStore.Save(_settings);
                    }
                }

                LogExportResult(result);
                ShowSuccess(result);
            }
            catch (AppException ex)
            {
                FailExport(ex.UserMessage, ex);
            }
            catch (Exception ex)
            {
                FailExport(ex.Message, ex);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        /// <summary>导出成功的三段日志：标题行 → 逐文件路径（缩进两格）→ msstore 提示。</summary>
        private void LogExportResult(ExportResult result)
        {
            if (_log == null || result == null)
            {
                return;
            }

            _log.Success(Strings.ExportDoneTitle(result.PackageCount) + Strings.LogExportDoneSuffix);

            for (int i = 0; i < result.Files.Count; i++)
            {
                _log.Info("  " + result.Files[i]);
            }

            if (result.Breakdown != null && result.Breakdown.MsStore > 0)
            {
                // 界面上这行是「跳过」语义（紫色）。AppLogger 没有 skip 级别，
                // 用 Warn 写文件（面板同色）——比新增一个级别更省事，也更容易被用户注意到
                _log.Warn(Strings.LogExportMsStoreSkip(result.Breakdown.MsStore));
            }
        }

        private void FailExport(string userMessage, Exception ex)
        {
            _exporting = false;
            PrimaryButton.IsEnabled = true;
            ChangeButton.IsEnabled = true;
            CancelButton.IsEnabled = true;
            HintText.Foreground = ThemeLookup.GetBrush(this, "Brush.Err", Brushes.IndianRed);
            HintText.Text = userMessage;

            bool exists = false;
            try
            {
                exists = File.Exists(_destPath);
            }
            catch (Exception)
            {
                exists = false;
            }

            PrimaryButton.Content = exists ? Strings.ExportButtonOverwrite : Strings.ExportButtonNow;

            if (_log != null)
            {
                string detail = ex != null ? ex.Message : (userMessage ?? string.Empty);
                _log.Error(Strings.LogExportFailedPrefix + detail, ex);
            }
        }

        // ══════════════════════════ 成功页 ══════════════════════════

        private void ShowSuccess(ExportResult result)
        {
            FormPage.Visibility = Visibility.Collapsed;
            SuccessPage.Visibility = Visibility.Visible;

            SuccessTitle.Text = Strings.ExportDoneTitle(result.PackageCount);
            BuildFileRows(result);

            bool hasBat = false;
            bool hasList = false;
            for (int i = 0; i < result.Files.Count; i++)
            {
                string extension = string.Empty;
                try
                {
                    extension = Path.GetExtension(result.Files[i] ?? string.Empty);
                }
                catch (ArgumentException)
                {
                    extension = string.Empty;
                }

                if (string.Equals(extension, ".bat", StringComparison.OrdinalIgnoreCase))
                {
                    hasBat = true;
                }
                else if (string.Equals(extension, ".html", StringComparison.OrdinalIgnoreCase))
                {
                    hasList = true;
                }
            }

            // 没生成 bat（GBK 编码失败）或没有不可重装包时不摆对应提示，免得指路指空。
            // RestoreScriptMissing 与 hasBat 理论上互斥（写失败就不会进 Files），但「缺件还教用户
            // 双击 bat」是这版最贵的一句谎，所以两个判据都过一遍：任一不成立就不摆。
            bool showBatTip = hasBat && !result.RestoreScriptMissing;
            BatTipText.Visibility = showBatTip ? Visibility.Visible : Visibility.Collapsed;
            ListTipText.Visibility = hasList ? Visibility.Visible : Visibility.Collapsed;

            // 缺件必须明说：v2 只用 hasBat 把「怎么用 bat」那一行藏掉，
            // 用户读到的仍是「导出完成」，直到重装系统才发现没有恢复脚本。
            ScriptWarnText.Visibility = result.RestoreScriptMissing ? Visibility.Visible : Visibility.Collapsed;
            BuildWarningRows(result.Warnings);

            // 成功页通常比表单页高（多出徽章 + 文件清单 + 双提示）：
            // 不重算高度会把底部的「打开文件夹」「关闭」按钮裁掉，用户就没法收尾了。
            //
            // 上面的 Visibility / Text / 动态行都是同步改的，WPF 这轮布局还没跑：
            // 直接量会拿到表单页的旧 DesiredSize。先强制布局跑完，再量高。
            SuccessPage.UpdateLayout();
            DialogSizer.FitToContent(this, Chrome.Card);

            // 兜底一拍：TextBlock 的 TextWrapping 换行、GradientText 的 FormattedText
            // 在部分 DPI / 字体回退场景下要到下一个 Dispatcher 帧才算最终行高。
            // 延到 Loaded 优先级再收一次；若高度已准，FitToContent 不会再改，没有抖动。
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (IsLoaded)
                {
                    DialogSizer.FitToContent(this, Chrome.Card);
                }
            }), DispatcherPriority.Loaded);
        }

        /// <summary>
        /// 次级告警按「一条一行、前面一个点」列出（颜色用次级灰：它们不阻断导出）。
        /// 没有告警就整块不占位。
        /// </summary>
        private void BuildWarningRows(IList<string> warnings)
        {
            WarnListHost.Children.Clear();

            if (warnings == null || warnings.Count == 0)
            {
                WarnListHost.Visibility = Visibility.Collapsed;
                return;
            }

            Brush brush = ThemeLookup.GetBrush(this, "Brush.Muted2", Brushes.Gray);

            for (int i = 0; i < warnings.Count; i++)
            {
                string line = warnings[i];
                if (string.IsNullOrEmpty(line))
                {
                    continue;
                }

                var text = new TextBlock();
                text.Text = "· " + line;
                text.TextWrapping = TextWrapping.Wrap;
                text.LineHeight = 19;
                text.FontSize = FileRowFontSize;
                text.Foreground = brush;
                text.Margin = new Thickness(0, i == 0 ? 0 : 3, 0, 0);
                WarnListHost.Children.Add(text);
            }

            WarnListHost.Visibility = WarnListHost.Children.Count > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void BuildFileRows(ExportResult result)
        {
            FileListHost.Children.Clear();
            if (result == null || result.Files == null)
            {
                return;
            }

            FontFamily mono = ThemeLookup.GetFontFamily(this, "FontFamily.Mono", new FontFamily("Consolas"));
            Brush kindBrush = ThemeLookup.GetBrush(this, "Brush.Muted2", Brushes.Gray);
            Brush nameBrush = ThemeLookup.GetBrush(this, "Brush.Muted", Brushes.DimGray);

            for (int i = 0; i < result.Files.Count; i++)
            {
                string full = result.Files[i] ?? string.Empty;

                var row = new Grid();
                row.Margin = new Thickness(0, i == 0 ? 0 : 5, 0, 0);
                row.ToolTip = full;
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions[0].Width = new GridLength(FileKindColumnWidth);
                row.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);

                var kind = new TextBlock();
                kind.Text = KindOf(full);
                kind.FontFamily = mono;
                kind.FontSize = FileRowFontSize;
                kind.Foreground = kindBrush;
                Grid.SetColumn(kind, 0);

                var name = new TextBlock();
                name.Text = FileNameOf(full);
                name.FontFamily = mono;
                name.FontSize = FileRowFontSize;
                name.Foreground = nameBrush;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                Grid.SetColumn(name, 1);

                row.Children.Add(kind);
                row.Children.Add(name);
                FileListHost.Children.Add(row);
            }
        }

        private static string KindOf(string path)
        {
            string extension = ExtensionOf(path);
            if (string.Equals(extension, ".bat", StringComparison.OrdinalIgnoreCase))
            {
                return Strings.ExportKindScript;
            }

            if (string.Equals(extension, ".html", StringComparison.OrdinalIgnoreCase))
            {
                return Strings.ExportKindChecklist;
            }

            return Strings.ExportKindManifest;
        }

        private static string ExtensionOf(string path)
        {
            try
            {
                return Path.GetExtension(path ?? string.Empty) ?? string.Empty;
            }
            catch (ArgumentException)
            {
                return string.Empty;
            }
        }

        private static string FileNameOf(string path)
        {
            try
            {
                string name = Path.GetFileName(path ?? string.Empty);
                return string.IsNullOrEmpty(name) ? (path ?? string.Empty) : name;
            }
            catch (ArgumentException)
            {
                return path ?? string.Empty;
            }
        }

        private void OnToggleOpenFolder(object sender, MouseButtonEventArgs e)
        {
            OpenFolderCheck.IsChecked = !OpenFolderCheck.IsChecked;
            e.Handled = true;
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            if (OpenFolderCheck.IsChecked)
            {
                OpenExportFolder();
            }

            CloseWithResult(true);
        }

        private void OpenExportFolder()
        {
            string path = Result != null ? Result.JsonPath : _destPath;
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            try
            {
                string directory = Path.GetDirectoryName(Path.GetFullPath(path));
                if (string.IsNullOrEmpty(directory))
                {
                    return;
                }

                var startInfo = new ProcessStartInfo();
                startInfo.FileName = SystemTools.Explorer;
                startInfo.Arguments = "\"" + directory + "\"";
                startInfo.UseShellExecute = true;
                Process.Start(startInfo);
            }
            catch (Exception)
            {
                // 打不开资源管理器不该让「导出成功」这个事实变成一次异常弹窗
            }
        }

        // ══════════════════════════ 窗口行为 ══════════════════════════
        // 拖动整窗、标题栏、关闭按钮都在 Controls/DialogChrome 里（三个对话框共用一份），
        // 本类只留「导出进行中按 Esc 不关窗」这一条自己的规则。

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && !_exporting)
            {
                Close();
                e.Handled = true;
            }
        }

        private void CloseWithResult(bool result)
        {
            try
            {
                DialogResult = result;
            }
            catch (InvalidOperationException)
            {
                // 非模态打开（例如将来做成非模态）时不能设 DialogResult，退化为关闭
                Close();
            }
        }

        // ══════════════════════════ 工具 ══════════════════════════

        /// <summary>
        /// 文件名是否含非法字符。只查**文件名**部分：路径里的 <c>\</c> 是分隔符，必须放行。
        /// </summary>
        private static bool HasInvalidFileName(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return true;
            }

            string name;
            try
            {
                name = Path.GetFileName(path);
            }
            catch (ArgumentException)
            {
                return true;
            }

            if (string.IsNullOrEmpty(name))
            {
                return true;
            }

            char[] platformInvalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < platformInvalid.Length; i++)
            {
                if (name.IndexOf(platformInvalid[i]) >= 0)
                {
                    return true;
                }
            }

            for (int i = 0; i < StrictInvalidNameChars.Length; i++)
            {
                if (name.IndexOf(StrictInvalidNameChars[i]) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>路径存在性探测：路径长到 API 都不接受时按「不存在」处理，绝不把异常抛给界面。</summary>
        private static bool SafeFileExists(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            try
            {
                return File.Exists(path);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>清单文件的 stem（不带扩展名）；推不出来时回落 apps。</summary>
        private static string StemOf(string path)
        {
            try
            {
                string stem = Path.GetFileNameWithoutExtension(path ?? string.Empty);
                return string.IsNullOrEmpty(stem) ? "apps" : stem;
            }
            catch (ArgumentException)
            {
                return "apps";
            }
        }

        /// <summary>
        /// 路径里的文件名部分；推不出来时返回空串（由调用方按「不拦」处理）。
        /// 与 <see cref="HasInvalidFileName"/> 的取值口径保持一致：只看文件名，不看目录。
        /// </summary>
        private static string StrictFileNameOf(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            try
            {
                return Path.GetFileName(path) ?? string.Empty;
            }
            catch (ArgumentException)
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// 文件名能否用 GBK（代码页 936）编码。
        /// <para>
        /// 恢复脚本是 <c>chcp 936</c> 的 bat，文件名要原样写进脚本的注释与 <c>cd</c> 路径；
        /// 含 GBK 编不出来的字符（例如 emoji、部分生僻字）时脚本生成必然失败。
        /// 这里用 <see cref="EncoderFallback.ExceptionFallback"/> 试编一次 ——
        /// 不抛异常就说明整串都能落到 GBK 字节。
        /// </para>
        /// <para>
        /// 系统没装 936 代码页（极简镜像）时 <c>GetEncoding</c> 会抛
        /// <see cref="ArgumentException"/> / <see cref="NotSupportedException"/>：
        /// 这不是文件名的问题，按「放行」处理，真正的失败留给写盘阶段报。
        /// </para>
        /// </summary>
        private static bool IsGbkEncodable(string fileName)
        {
            if (string.IsNullOrEmpty(fileName))
            {
                return true;
            }

            try
            {
                Encoding gbk = Encoding.GetEncoding(
                    936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                gbk.GetBytes(fileName);
                return true;
            }
            catch (EncoderFallbackException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                return true;
            }
            catch (NotSupportedException)
            {
                return true;
            }
        }
    }
}
