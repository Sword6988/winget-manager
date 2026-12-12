namespace WingetManagerWpf.ViewModels
{
    /// <summary>
    /// 外壳能力（不弹窗的那一半）：焦点、提示条、剪贴板、滚动、重排。
    /// <para>
    /// 从 <see cref="IMainShell"/> 拆出来，是为了让「页面」也能拿到同样的能力：
    /// 页面需要 flash 提示、需要把列表滚到某组、需要请求后台重排，但**不需要**去弹
    /// 导出框 / 关于框——弹窗是 <see cref="IDialogService"/> 的职责。
    /// 拆开之后，页面的依赖面更小，也更容易在无 UI 的环境里替身化。
    /// </para>
    /// </summary>
    public interface IAppShell
    {
        /// <summary>聚焦搜索框（Ctrl+F）。</summary>
        void FocusSearch();

        /// <summary>底栏临时提示（2200ms 后自动回落成状态文案）。</summary>
        void Flash(string message);

        /// <summary>写剪贴板；失败时内部会 flash 提示，不抛异常。</summary>
        void CopyToClipboard(string text);

        /// <summary>把列表滚到指定分组（吸顶头点击）。</summary>
        void ScrollToGroup(string group);

        /// <summary>
        /// 请求在 <c>DispatcherPriority.Background</c> 重建列表。
        /// 用 Background 而不是立刻重建：「仅看已选」下取消勾选会改变可见集合，
        /// 若在点击事件里同步重建，被移除的行控件会在自己的一次点击处理中被销毁。
        /// </summary>
        void RequestBackgroundRelayout();
    }

    /// <summary>
    /// 模态/浮层能力：导出、winget 引导、关于。
    /// <para>
    /// 页面化之后这三个入口会在「目的地页面」里各有一份常驻形态，但工具条、快捷键、
    /// 空态里的「去导出」等旁路入口仍需要能直接唤起，所以接口保留。
    /// </para>
    /// </summary>
    public interface IDialogService
    {
        /// <summary>打开导出对话框（阶段 D 接入完整版；当前由主窗口兜底实现）。</summary>
        void OpenExportDialog();

        /// <summary>弹「未检测到 winget」引导框；<paramref name="detail"/> 是系统返回的原文。</summary>
        void ShowWingetGuide(string detail);

        /// <summary>弹「关于」窗口。</summary>
        void ShowAbout();
    }

    /// <summary>
    /// 兼容壳：<see cref="MainViewModel"/> 历史上只认这一个接口。
    /// 拆成 <see cref="IAppShell"/> + <see cref="IDialogService"/> 后保留组合接口，
    /// 既有调用点零改动；新代码按需只依赖其中一半。
    /// </summary>
    public interface IMainShell : IAppShell, IDialogService
    {
    }
}
