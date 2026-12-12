using System;
using System.Collections.Generic;
using WingetManagerWpf.Models;
using WingetManagerWpf.ViewModels;

namespace WingetManagerWpf.Views
{
    /// <summary>一个分组的渲染数据（分组头 + 该组的行）。</summary>
    public sealed class GroupRender
    {
        public GroupRender(string title)
        {
            Title = title ?? string.Empty;
            Rows = new List<Package>();
            Expanded = true;
        }

        /// <summary>分组名（"软件" / "运行库" / "winget 不支持"）。</summary>
        public string Title { get; private set; }

        /// <summary>该组要渲染的包（保持快照顺序，不在这里再排序）。</summary>
        public IList<Package> Rows { get; private set; }

        /// <summary>是否展开（来自 ViewModel 的折叠集合）。</summary>
        public bool Expanded { get; set; }

        /// <summary>该组已勾选数。</summary>
        public int SelectedCount { get; set; }

        /// <summary>该组可勾选行数（「winget 不支持」组为 0）。</summary>
        public int SelectableCount { get; set; }

        /// <summary>
        /// 该组是否可勾选。「winget 不支持」组整组不可勾，分组头也不显示「全选本组」。
        /// </summary>
        public bool Selectable
        {
            get { return !string.Equals(Title, Groups.Unsupported, StringComparison.Ordinal); }
        }
    }

    /// <summary>
    /// 一个分组的「可绑定」投影：<see cref="Header"/> 携带计数与折叠态，
    /// <see cref="Rows"/> 是逐行的 <see cref="PackageRowModel"/>。
    /// <para>
    /// S2 的数据源形态：控件侧 <c>PackageRowControl.RowModel</c> /
    /// <c>GroupHeaderControl.HeaderModel</c> 依赖属性直接吃这两个对象，
    /// 列表不再是「命令式给每个控件塞 Package」，而是「投影出模型再绑定」。
    /// </para>
    /// 纯数据、无 System.Windows 引用，可被 SelfTest 直接 new 出来断言。
    /// </summary>
    public sealed class GroupRowModels
    {
        public GroupRowModels(GroupHeaderModel header)
        {
            Header = header;
            Rows = new List<PackageRowModel>();
        }

        public GroupHeaderModel Header { get; private set; }

        public IList<PackageRowModel> Rows { get; private set; }
    }

    /// <summary>
    /// 列表编排：把「全部包 + 可见集合判定 + 勾选表 + 折叠表」算成「要渲染哪几组、每组哪些行」。
    /// <para>
    /// 刻意**不引用任何 System.Windows 类型**：它只做数据折叠，测试时可以直接 new 出来断言
    /// （例如「勾了 3 个运行库，运行库组头应显示 3/12」）。渲染由 MainWindow 负责。
    /// </para>
    /// <para>
    /// 「哪些行可见」不再在本类里重写一遍，而是整体交给
    /// <see cref="VisibilityQuery"/>：批量勾选、分段计数、分组头计数、渲染四处
    /// 用的必然是同一条谓词 —— 这正是本轮修的缺陷（六份实现互相打架）。
    /// </para>
    /// <para>
    /// 性能说明：本类只负责「算哪些行」，行控件由 MainWindow 全量创建（无虚拟化）。
    /// 已安装软件 800 行以上时滚动会明显掉帧，届时需要把渲染层换成
    /// <c>ItemsControl + VirtualizingStackPanel</c>，本类的数据折叠逻辑可以原样复用。
    /// </para>
    /// </summary>
    public sealed class ListPresenter
    {
        /// <summary>
        /// 生成渲染分组。空分组不返回（否则列表里会留下一排没有行的分组头）。
        /// </summary>
        /// <param name="packages">全部包（快照顺序）。</param>
        /// <param name="query">可见集合判定（分组 / 搜索 / 视图三态都在里面）。</param>
        /// <param name="expandedMap">分组展开表，可为 null（默认全展开）。</param>
        public IList<GroupRender> Rebuild(IEnumerable<Package> packages, VisibilityQuery query,
                                          IDictionary<string, bool> expandedMap)
        {
            var sections = new List<GroupRender>();
            var byTitle = new Dictionary<string, GroupRender>(StringComparer.Ordinal);

            for (int i = 0; i < Groups.Order.Length; i++)
            {
                string title = Groups.Order[i];
                var section = new GroupRender(title);
                if (expandedMap != null)
                {
                    bool expanded;
                    if (expandedMap.TryGetValue(title, out expanded))
                    {
                        section.Expanded = expanded;
                    }
                }

                byTitle[title] = section;
            }

            if (packages != null && query != null)
            {
                foreach (Package package in packages)
                {
                    if (package == null || !query.Matches(package))
                    {
                        continue;
                    }

                    GroupRender section;
                    if (!byTitle.TryGetValue(Groups.GroupOf(package), out section))
                    {
                        // 理论上不会发生（Groups.GroupOf 只会返回这三个值），兜底避免吞行
                        continue;
                    }

                    section.Rows.Add(package);
                    if (package.Reinstallable)
                    {
                        section.SelectableCount++;
                        if (query.IsChecked(package.Key))
                        {
                            section.SelectedCount++;
                        }
                    }
                }
            }

            for (int i = 0; i < Groups.Order.Length; i++)
            {
                GroupRender section = byTitle[Groups.Order[i]];
                if (section.Rows.Count == 0)
                {
                    continue;
                }

                sections.Add(section);
            }

            return sections;
        }

        /// <summary>
        /// S2：把可见集合投影成「可绑定模型树」——每组一个 <see cref="GroupHeaderModel"/>，
        /// 每行一个 <see cref="PackageRowModel"/>，供控件依赖属性直接绑定。
        /// <para>
        /// 本方法与 <see cref="Rebuild"/> 共用同一条可见谓词（同一个 query），
        /// 因此「模型树」与「旧渲染路径」的行集合、计数、折叠态必然一致。
        /// 纯数据、无 System.Windows 引用，可在 SelfTest 里直接断言两者同构。
        /// </para>
        /// </summary>
        public IList<GroupRowModels> BuildRowModels(IEnumerable<Package> packages, VisibilityQuery query,
                                                    IDictionary<string, bool> expandedMap)
        {
            IList<GroupRender> sections = Rebuild(packages, query, expandedMap);
            var groups = new List<GroupRowModels>();

            for (int i = 0; i < sections.Count; i++)
            {
                GroupRender section = sections[i];
                var header = new GroupHeaderModel(section.Title, section.SelectableCount,
                                                  section.SelectedCount, section.Expanded);
                var group = new GroupRowModels(header);

                for (int j = 0; j < section.Rows.Count; j++)
                {
                    Package package = section.Rows[j];
                    // 可见集合已经过 query 过滤；这里只需把勾选态投影进去。
                    // query 可能为 null（兼容老调用），此时全部未勾。
                    bool isChecked = query != null && query.IsChecked(package.Key);
                    group.Rows.Add(PackageRowModel.From(package, isChecked));
                }

                groups.Add(group);
            }

            return groups;
        }

        /// <summary>
        /// 兼容重载（QA 自测工程与既有调用点用）：<paramref name="onlySelected"/> 为 true
        /// 等价于视图三态取「已选」，false 等价于「全部」。
        /// </summary>
        public IList<GroupRender> Rebuild(IEnumerable<Package> packages, string activeCategory,
                                          IList<SearchToken> searchTokens, bool onlySelected,
                                          IDictionary<string, bool> checkedMap,
                                          IDictionary<string, bool> expandedMap)
        {
            var query = new VisibilityQuery(
                activeCategory, searchTokens,
                onlySelected ? PackageViewMode.Selected : PackageViewMode.All,
                checkedMap);

            return Rebuild(packages, query, expandedMap);
        }
    }
}
