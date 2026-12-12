using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WingetManagerWpf.Controls
{
    /// <summary>
    /// 无边框对话框的统一外壳：阴影卡片 + 标题 + 关闭按钮 + 拖动。
    /// <para>
    /// 为什么要有这个控件：导出 / 关于 / winget 引导三个对话框原来各自写了一份
    /// 「自绘标题栏 + 关闭按钮 + DragMove」，结构逐字相同、只有标题字号和图标不同。
    /// 三份实现意味着改一次交互（比如加一个「拖动时不要抢按钮点击」的判定）要改三处，
    /// 漏一处就只有某个对话框手感不对。现在差异全部收敛成依赖属性。
    /// </para>
    /// <para>
    /// 为什么是 <see cref="ContentControl"/>（模板化）而不是 <c>UserControl</c>：
    /// UserControl 的 XAML 在解析时会给实例压一个 namescope，外部通过
    /// <c>&lt;controls:DialogChrome.Body&gt;</c> 塞进来的正文会被算进那个 namescope，
    /// 于是正文里的 <c>x:Name</c> 既过不了 markup compile（MC3093），
    /// 运行时生成的字段也是 null（对话框一加载就空引用）。
    /// ContentControl 的 Content 不参与模板 namescope，正文的 x:Name 正常注册到外层窗口。
    /// 外观在 Theme/Styles.xaml 的同名隐式样式里，与改动前逐像素一致。
    /// </para>
    /// <para>
    /// 用法（未变）：
    /// <code>
    /// &lt;controls:DialogChrome x:Name="Chrome" CloseGlyph="{StaticResource Glyph.Window.Close}"&gt;
    ///     &lt;controls:DialogChrome.Body&gt; ...正文... &lt;/controls:DialogChrome.Body&gt;
    /// &lt;/controls:DialogChrome&gt;
    /// </code>
    /// 高度仍由 <see cref="DialogSizer.FitToContent"/> 在 Loaded 时量 <see cref="Card"/>。
    /// </para>
    /// </summary>
    public class DialogChrome : ContentControl
    {
        /// <summary>大标题（20 Bold）。留空则整行不出现。</summary>
        public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
            "Title", typeof(string), typeof(DialogChrome),
            new PropertyMetadata(string.Empty, OnHeaderChanged));

        /// <summary>标题下方的小字（版本号 / 应用名）。留空则隐藏。</summary>
        public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(
            "Subtitle", typeof(string), typeof(DialogChrome),
            new PropertyMetadata(string.Empty, OnHeaderChanged));

        /// <summary>标题左侧的自定义图标（可选）。null 时不占位。</summary>
        public static readonly DependencyProperty HeaderIconProperty = DependencyProperty.Register(
            "HeaderIcon", typeof(object), typeof(DialogChrome),
            new PropertyMetadata(null, OnHeaderIconChanged));

        /// <summary>
        /// 关闭按钮的字形模板。由各对话框传 <c>{StaticResource Glyph.Window.Close}</c>；
        /// 为 null 时回落到同名主题资源。
        /// </summary>
        public static readonly DependencyProperty CloseGlyphProperty = DependencyProperty.Register(
            "CloseGlyph", typeof(DataTemplate), typeof(DialogChrome),
            new PropertyMetadata(null, OnCloseGlyphChanged));

        /// <summary>
        /// 是否允许从正文区拖动整窗。「关于」与「引导」框一直是整卡可拖的，
        /// 导出框只允许拖标题栏（正文里有「点一下切换」的行，拖动会吃掉那次点击）。
        /// </summary>
        public static readonly DependencyProperty DragAnywhereProperty = DependencyProperty.Register(
            "DragAnywhere", typeof(bool), typeof(DialogChrome),
            new PropertyMetadata(false));

        // ── 模板部件（OnApplyTemplate 里取，取不到就整体降级为「无标题栏的卡片」） ──
        private Border _rootBorder;
        private Grid _titleBarArea;
        private ContentControl _iconHost;
        private TextBlock _titleText;
        private TextBlock _subtitleText;
        private Button _closeButton;

        public DialogChrome()
        {
            // 模板还没套上时属性就会被赋值（对话框在构造里设 Title/Subtitle），
            // 所以这里不碰任何部件，等 OnApplyTemplate 一次性从当前属性值刷新。
        }

        /// <summary>大标题。</summary>
        public string Title
        {
            get { return (string)GetValue(TitleProperty); }
            set { SetValue(TitleProperty, value); }
        }

        /// <summary>标题下方的小字。</summary>
        public string Subtitle
        {
            get { return (string)GetValue(SubtitleProperty); }
            set { SetValue(SubtitleProperty, value); }
        }

        /// <summary>标题左侧的自定义图标。</summary>
        public object HeaderIcon
        {
            get { return GetValue(HeaderIconProperty); }
            set { SetValue(HeaderIconProperty, value); }
        }

        /// <summary>关闭按钮字形。</summary>
        public DataTemplate CloseGlyph
        {
            get { return (DataTemplate)GetValue(CloseGlyphProperty); }
            set { SetValue(CloseGlyphProperty, value); }
        }

        /// <summary>是否允许从正文区拖动整窗。</summary>
        public bool DragAnywhere
        {
            get { return (bool)GetValue(DragAnywhereProperty); }
            set { SetValue(DragAnywhereProperty, value); }
        }

        /// <summary>正文承载区（= <see cref="ContentControl.Content"/>）。</summary>
        public object Body
        {
            get { return Content; }
            set { Content = value; }
        }

        /// <summary>
        /// 外层卡片（带 18px 阴影留边的那层 Border）。<see cref="DialogSizer"/> 量高度用它。
        /// 模板套上之前为 null —— 调用点都在 Loaded 之后，正常不会拿到 null。
        /// </summary>
        public FrameworkElement Card
        {
            get { return _rootBorder; }
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            _rootBorder = GetTemplateChild("RootBorder") as Border;
            _titleBarArea = GetTemplateChild("TitleBarArea") as Grid;
            _iconHost = GetTemplateChild("IconHost") as ContentControl;
            _titleText = GetTemplateChild("TitleText") as TextBlock;
            _subtitleText = GetTemplateChild("SubtitleText") as TextBlock;
            _closeButton = GetTemplateChild("CloseButton") as Button;

            // 拖动接线放在代码里：标题栏永远可拖，整卡可拖由 DragAnywhere 决定
            if (_titleBarArea != null)
            {
                _titleBarArea.MouseLeftButtonDown += OnDragArea;
            }

            if (_rootBorder != null)
            {
                _rootBorder.MouseLeftButtonDown += OnDragArea;
            }

            if (_closeButton != null)
            {
                _closeButton.Click += OnCloseClick;
            }

            // 模板换上时属性可能已经设过了（构造里设的 Title/Subtitle/CloseGlyph），
            // 这里统一回放一次，避免「先设值后套模板」导致标题永远是空的
            RefreshHeader();
            ApplyHeaderIcon(HeaderIcon);
            ApplyCloseGlyph(CloseGlyph);
        }

        private static void OnHeaderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var chrome = d as DialogChrome;
            if (chrome != null)
            {
                chrome.RefreshHeader();
            }
        }

        private static void OnHeaderIconChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var chrome = d as DialogChrome;
            if (chrome != null)
            {
                chrome.ApplyHeaderIcon(e.NewValue);
            }
        }

        private static void OnCloseGlyphChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var chrome = d as DialogChrome;
            if (chrome != null)
            {
                chrome.ApplyCloseGlyph(e.NewValue as DataTemplate);
            }
        }

        /// <summary>
        /// 标题/副标题留空时把对应的那一行收起来。
        /// 「导出」页只传副标题（顶栏是应用名、正文里另有 20 号的动作标题），
        /// 若空标题仍占一行，卡片顶部会多出一条空白。
        /// </summary>
        private void RefreshHeader()
        {
            if (_titleText == null || _subtitleText == null)
            {
                // 模板未套上：值已经在依赖属性里，OnApplyTemplate 会回放
                return;
            }

            string title = Title ?? string.Empty;
            string subtitle = Subtitle ?? string.Empty;

            _titleText.Text = title;
            _titleText.Visibility = title.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            _subtitleText.Text = subtitle;
            _subtitleText.Visibility = subtitle.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            _subtitleText.Margin = title.Length > 0 ? new Thickness(0, 2, 0, 0) : new Thickness(0);
        }

        private void ApplyHeaderIcon(object icon)
        {
            if (_iconHost == null)
            {
                return;
            }

            _iconHost.Content = icon;
            _iconHost.Visibility = icon == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private void ApplyCloseGlyph(DataTemplate glyph)
        {
            if (_closeButton == null)
            {
                return;
            }

            DataTemplate template = glyph;
            if (template == null)
            {
                template = TryFindResource("Glyph.Window.Close") as DataTemplate;
            }

            if (template != null)
            {
                _closeButton.ContentTemplate = template;
            }
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            Window window = Window.GetWindow(this);
            if (window != null)
            {
                window.Close();
            }
        }

        /// <summary>
        /// 无边框窗口必须自己实现拖动。
        /// <para>
        /// 「标题栏」那一条永远可以拖；<see cref="DragAnywhere"/> 为 true 时整张卡片都能拖
        /// （「关于」「引导」框原本就是这个手感）。正文里形如「点一下切换」的行必须保持
        /// DragAnywhere=false —— <see cref="Window.DragMove"/> 会捕获鼠标直到松开，
        /// 之后那次 MouseLeftButtonUp 就收不到了。
        /// </para>
        /// </summary>
        private void OnDragArea(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed)
            {
                return;
            }

            if (!DragAnywhere && !ReferenceEquals(sender, _titleBarArea))
            {
                return;
            }

            Window window = Window.GetWindow(this);
            if (window == null)
            {
                return;
            }

            try
            {
                window.DragMove();

                // 拦住冒泡：标题栏的按下会继续传到 RootBorder，不拦住就会再 DragMove 一次
                e.Handled = true;
            }
            catch (InvalidOperationException)
            {
                // 鼠标在 DragMove 之前就抬起了（快速点击）：无害
            }
        }
    }
}
