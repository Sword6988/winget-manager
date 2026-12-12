namespace WingetManagerWpf.ViewModels
{
    /// <summary>
    /// 窗口宽度档位。只分三档，且**只压缩不隐藏** ——
    /// 任何一档都必须能点到全部功能，窄窗省的是留白和次要列，不是操作入口。
    /// <para>
    /// 阈值定义在 <see cref="Core.Metrics.LayoutWide"/> / <see cref="Core.Metrics.LayoutMedium"/>：
    /// Wide ≥1240（默认窗宽）/ Medium 1040–1240 / Compact 960–1040（最小窗宽）。
    /// 不再往 960 以下做底部导航——那会把一套布局变成两套。
    /// </para>
    /// </summary>
    public enum LayoutState
    {
        /// <summary>960–1040：导航收成图标，搜索框压到最小值。</summary>
        Compact = 0,

        /// <summary>1040–1240：导航保留文字，搜索框中等宽。</summary>
        Medium = 1,

        /// <summary>≥1240：完整形态。</summary>
        Wide = 2
    }
}
