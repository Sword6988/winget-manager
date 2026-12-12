namespace WingetManagerWpf.ViewModels
{
    /// <summary>应用主题（浅 / 深）。</summary>
    public enum AppTheme
    {
        Light = 0,
        Dark = 1
    }

    /// <summary>
    /// 主题解析：**启动期**按配置选浅 / 深字典，**不提供运行时热切接口**。
    /// <para>
    /// 为什么没有 <c>SetTheme</c> / <c>Refresh</c>：全仓 304 处 <c>StaticResource</c>
    /// 在加载期即固化，换 <c>MergedDictionaries</c> 不会刷新已建元素；把这 304 处批量改成
    /// <c>DynamicResource</c> 与 v3 §13.2 已否决的「密度切换」是同一笔成本，且本机无编译器
    /// 无法验证首帧。因此设置页文案固定为「重启后生效」。
    /// </para>
    /// WPF-free：只回答「当前是哪套」，具体字典加载由 S5 的 <c>Views/Shell/ThemeService</c> 实现。
    /// </summary>
    public interface IThemeService
    {
        /// <summary>当前生效的主题（启动时从配置解析）。</summary>
        AppTheme Current { get; }

        /// <summary>是否深色。</summary>
        bool IsDark { get; }
    }
}
