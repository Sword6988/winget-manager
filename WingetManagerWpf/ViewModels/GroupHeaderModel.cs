using System;
using System.Globalization;
using WingetManagerWpf.Models;

namespace WingetManagerWpf.ViewModels
{
    /// <summary>
    /// 分组头的可绑定投影：分组名 + 可勾选数 / 已勾选数 + 折叠状态。
    /// <para>
    /// 纯数据 + <see cref="ObservableObject"/>，WPF-free；折叠或计数变化只通知本头。
    /// 计数文案与现网一致：可勾选组显示 <c>已选/可选</c>，「winget 不支持」组只显示总数。
    /// </para>
    /// </summary>
    public sealed class GroupHeaderModel : ObservableObject
    {
        private bool _expanded;
        private int _selectedCount;
        private int _selectableCount;

        public GroupHeaderModel(string title, int selectableCount, int selectedCount, bool expanded)
        {
            Title = title ?? string.Empty;
            _selectableCount = selectableCount;
            _selectedCount = selectedCount;
            _expanded = expanded;
            Selectable = !string.Equals(Title, Groups.Unsupported, StringComparison.Ordinal);
        }

        /// <summary>分组名（软件 / 运行库 / winget 不支持）。</summary>
        public string Title { get; private set; }

        /// <summary>可勾选行数（「winget 不支持」组为 0）。</summary>
        public int SelectableCount
        {
            get { return _selectableCount; }
        }

        /// <summary>该组已勾选数。</summary>
        public int SelectedCount
        {
            get { return _selectedCount; }
        }

        /// <summary>整组是否可勾选（决定是否显示「全选本组」）。</summary>
        public bool Selectable { get; private set; }

        /// <summary>是否展开。</summary>
        public bool Expanded
        {
            get { return _expanded; }
            set { SetProperty(ref _expanded, value, "Expanded"); }
        }

        /// <summary>计数摘要：可勾选组 "已选/可选"，不可勾选组只给总数。</summary>
        public string CountText
        {
            get
            {
                return Selectable
                    ? _selectedCount.ToString(CultureInfo.InvariantCulture) + "/"
                      + _selectableCount.ToString(CultureInfo.InvariantCulture)
                    : _selectableCount.ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>
        /// 更新计数（S2 在勾选变化后回填）。只有值真的变化才通知，
        /// 并连带刷新 <see cref="CountText"/>。
        /// </summary>
        public void UpdateCounts(int selectedCount, int selectableCount)
        {
            bool changed = false;
            if (_selectedCount != selectedCount)
            {
                _selectedCount = selectedCount;
                OnPropertyChanged("SelectedCount");
                changed = true;
            }

            if (_selectableCount != selectableCount)
            {
                _selectableCount = selectableCount;
                OnPropertyChanged("SelectableCount");
                changed = true;
            }

            if (changed)
            {
                OnPropertyChanged("CountText");
            }
        }
    }
}
