using System;
using System.Windows;
using WingetManagerWpf.ViewModels;

namespace WingetManagerWpf.Views.Shell
{
    /// <summary>
    /// 主题服务：**启动期**决定用哪套令牌字典，之后不再变。
    /// <para>
    /// 为什么不做运行时热切：全仓 XAML 引用画刷用的是 <c>StaticResource</c>（解析那一刻
    /// 就把画刷实例固化进了控件属性），换字典不会让已经解析过的控件改色。真要做热切，
    /// 得把 300 多处引用逐一改成 <c>DynamicResource</c>，代价与收益不成比例。
    /// 所以设置里改主题是「保存 + 提示重启」，重启后由本类的 <see cref="Apply"/> 生效。
    /// </para>
    /// <para>
    /// 为什么能在 OnStartup 里换：那时 <c>App.xaml</c> 声明的字典虽然已经加载过一遍，
    /// 但**还没有任何窗口**。把根字典的 MergedDictionaries 清掉重装（先令牌、后样式），
    /// 样式表会在新的令牌之上重新解析，于是所有 StaticResource 拿到的都是新主题的画刷。
    /// 顺序不能颠倒：Styles.xaml 里的 StaticResource 依赖令牌先就位。
    /// </para>
    /// </summary>
    public sealed class ThemeService : IThemeService
    {
        private const string TokensLightPath = "Theme/Tokens.xaml";

        private const string TokensDarkPath = "Theme/Tokens.Dark.xaml";

        private const string StylesPath = "Theme/Styles.xaml";

        private static AppTheme _applied = AppTheme.Light;

        /// <summary>当前进程实际生效的主题（静态：外壳与页面都能读到，不必传实例）。</summary>
        public static AppTheme Applied
        {
            get { return _applied; }
        }

        /// <summary>把 settings.json 里的字符串翻译成枚举；只认 "Dark"，其余一律浅色。</summary>
        public static AppTheme Parse(string setting)
        {
            return string.Equals(setting, "Dark", StringComparison.OrdinalIgnoreCase)
                ? AppTheme.Dark
                : AppTheme.Light;
        }

        /// <summary>反向：枚举 → settings.json 的字符串。</summary>
        public static string ToSetting(AppTheme theme)
        {
            return theme == AppTheme.Dark ? "Dark" : "Light";
        }

        /// <summary>
        /// 装上指定主题。必须在第一个窗口构造之前调用 —— 窗口一旦解析过 XAML，
        /// 画刷就已经固化，此时再换字典只会造成「一半新一半旧」的混色。
        /// </summary>
        public static void Apply(AppTheme theme)
        {
            _applied = theme;

            Application app = Application.Current;
            if (app == null)
            {
                // 没有 Application（控制台/自测）：只记状态，不碰资源
                return;
            }

            ResourceDictionary root = app.Resources;
            if (root == null)
            {
                return;
            }

            var tokens = new ResourceDictionary();
            tokens.Source = new Uri(theme == AppTheme.Dark ? TokensDarkPath : TokensLightPath, UriKind.Relative);

            var styles = new ResourceDictionary();
            styles.Source = new Uri(StylesPath, UriKind.Relative);

            root.MergedDictionaries.Clear();
            root.MergedDictionaries.Add(tokens);
            root.MergedDictionaries.Add(styles);
        }

        /// <summary>当前生效主题。</summary>
        public AppTheme Current
        {
            get { return _applied; }
        }

        /// <summary>是否深色（页面据此决定要不要显示「重启生效」提示）。</summary>
        public bool IsDark
        {
            get { return _applied == AppTheme.Dark; }
        }
    }
}
