namespace WingetManagerWpf.Models
{
    /// <summary>
    /// 五个一级**任务目的地**（v7 导航）。
    /// <para>
    /// 注意：这里只列任务，不把「软件 / 运行库 / winget 不支持」做成导航项 ——
    /// 它们是清单页内的分段器，仍属于数据分类，不是导航目的地。这条区分是
    /// 历史 <c>docs/ui-v3/UI-DESIGN-v3.md §2</c> 否决左侧导航的关键理由，必须守住。
    /// </para>
    /// 顺序与导航栏视觉顺序一致，值显式固定（便于 Ctrl+1~5 映射与持久化）。
    /// </summary>
    public enum NavigationDestination
    {
        /// <summary>概览（新用户入口 + 主扫描 CTA + 统计）。</summary>
        Overview = 0,

        /// <summary>软件清单（**默认主页**）。</summary>
        Packages = 1,

        /// <summary>导出中心。</summary>
        Export = 2,

        /// <summary>设置与诊断。</summary>
        Diagnostics = 3,

        /// <summary>帮助与关于。</summary>
        About = 4
    }

    /// <summary>
    /// 一次导航请求：目的地 + 可选的深链参数。
    /// <para>
    /// 参数用 <see cref="string"/> 而不是 <c>object</c>：既保持 WPF-free、可被控制台自测
    /// 直接断言，也足够表达「导出中心：定位到某个最近产物」这类场景。
    /// </para>
    /// </summary>
    public sealed class NavigationRequest
    {
        public NavigationRequest(NavigationDestination destination)
            : this(destination, null)
        {
        }

        public NavigationRequest(NavigationDestination destination, string parameter)
        {
            Destination = destination;
            Parameter = parameter;
        }

        /// <summary>目标目的地。</summary>
        public NavigationDestination Destination { get; private set; }

        /// <summary>可选的深链参数（null 表示无）。</summary>
        public string Parameter { get; private set; }

        public override string ToString()
        {
            return Parameter == null
                ? Destination.ToString()
                : Destination.ToString() + ":" + Parameter;
        }
    }
}
