using System;
using System.Collections.Generic;
using WingetManagerWpf.Models;

namespace WingetManagerWpf.ViewModels
{
    /// <summary>
    /// 列表视图三态（v3）。与「分组筛选」「搜索」正交：
    /// 分组是主筛选、搜索是关键词、视图只决定「看已勾的 / 看还没勾的 / 全看」。
    /// </summary>
    public enum PackageViewMode
    {
        /// <summary>全部行（不过滤勾选态）。</summary>
        All = 0,

        /// <summary>只看已勾选的可重装行。</summary>
        Selected = 1,

        /// <summary>只看还没勾选的可重装行。</summary>
        Unselected = 2
    }

    /// <summary>
    /// 「哪些行当前可见」的**唯一**判定。
    /// <para>
    /// 修的是一个真实缺陷：同一件事（当前可见集合）曾经有六份实现 ——
    /// <c>MainViewModel.VisiblePackages</c>（只看「仅看已选」）、<c>ListPresenter.Rebuild</c>（只看三态）、
    /// 以及 View 侧的 CountFacet / PassesView / CountVisibleSelected / InvertVisible。
    /// 两份谓词对「视图三态」的看法不一致，后果是切到「已选」视图后点
    /// 「勾选当前视图全部」会把**屏幕上根本没显示**的未勾选行也勾上。
    /// 现在它们全部改调本类的 <see cref="Matches"/>：批量改、计数、渲染、
    /// 「视图内已选」四处对同一个视图状态必然得到同一个集合。
    /// </para>
    /// <para>
    /// 硬约束：本文件只 using System*，**不碰任何 <c>System.Windows*</c>** ——
    /// 纯逻辑判定才能被 QA 的控制台自测工程（tests/SelfTest）直接链接、断言。
    /// </para>
    /// </summary>
    public sealed class VisibilityQuery
    {
        /// <summary>勾选表（包 ID 小写 → 是否勾选）。允许为 null（视为全未勾）。</summary>
        private readonly IDictionary<string, bool> _checkedMap;

        /// <summary>
        /// 构造一次判定。三个筛选条件都在构造时固定，筛完一行列表不再改条件 ——
        /// 渲染一帧要判几百次，每次重算 <c>Tokenize</c> 会把省下来的时间全还回去。
        /// </summary>
        /// <param name="category">分组名（"" = 全部分组）。</param>
        /// <param name="tokens">搜索词（null / 空 = 不按关键词过滤）。</param>
        /// <param name="viewMode">视图三态。</param>
        /// <param name="checkedMap">勾选表，可为 null。</param>
        public VisibilityQuery(string category, IList<SearchToken> tokens, PackageViewMode viewMode,
                               IDictionary<string, bool> checkedMap)
        {
            Category = category ?? string.Empty;
            Tokens = tokens;
            ViewMode = viewMode;
            _checkedMap = checkedMap;
        }

        /// <summary>分组名（"" = 全部分组）。</summary>
        public string Category { get; private set; }

        /// <summary>搜索词令牌（已 tokenize）。</summary>
        public IList<SearchToken> Tokens { get; private set; }

        /// <summary>视图三态。</summary>
        public PackageViewMode ViewMode { get; private set; }

        /// <summary>
        /// 视图是不是「只看已选」。等价于 v2 时代的 <c>OnlySelected</c> 开关，
        /// 只是现在由三态推导出来，不再是一个可以独立漂移的字段。
        /// </summary>
        public bool OnlySelected
        {
            get { return ViewMode == PackageViewMode.Selected; }
        }

        /// <summary>该包是否在当前可见集合里。</summary>
        public bool Matches(Package package)
        {
            if (package == null)
            {
                return false;
            }

            if (Category.Length > 0
                && !string.Equals(Groups.GroupOf(package), Category, StringComparison.Ordinal))
            {
                return false;
            }

            if (!SearchQuery.Matches(package, Tokens))
            {
                return false;
            }

            if (ViewMode == PackageViewMode.All)
            {
                return true;
            }

            // 「已选 / 未选」只讨论可重装的行：「winget 不支持」的行永远勾不上，
            // 放进「未选」会让人以为漏了几项。
            if (!package.Reinstallable)
            {
                return false;
            }

            bool on = IsChecked(package.Key);
            return ViewMode == PackageViewMode.Selected ? on : !on;
        }

        /// <summary>勾选表查询（与 <see cref="MainViewModel.IsChecked"/> 同一口径）。</summary>
        public bool IsChecked(string key)
        {
            if (string.IsNullOrEmpty(key) || _checkedMap == null)
            {
                return false;
            }

            bool value;
            return _checkedMap.TryGetValue(key, out value) && value;
        }
    }
}
