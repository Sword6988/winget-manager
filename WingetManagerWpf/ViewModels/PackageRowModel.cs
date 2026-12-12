using WingetManagerWpf.Models;

namespace WingetManagerWpf.ViewModels
{
    /// <summary>
    /// 列表行的可绑定投影。
    /// <para>
    /// 现状是不可绑定：<c>PackageRowControl.Bind(Package, bool)</c> 命令式刷每个控件，
    /// 因此无法交给 <c>ItemsControl</c>（也就无法在 S2 后接虚拟化）。本类把一行的
    /// 展示字段与勾选态做成可绑定对象，S2 起由 <c>PackagesPage</c> 直接绑定。
    /// </para>
    /// <para>
    /// 纯数据 + <see cref="ObservableObject"/>，**不引用任何 System.Windows 类型**，
    /// 可被控制台自测直接 new 出来断言投影与通知。
    /// </para>
    /// </summary>
    public sealed class PackageRowModel : ObservableObject
    {
        private bool _isChecked;

        private PackageRowModel(Package package, bool isChecked)
        {
            Package = package;
            _isChecked = isChecked;
        }

        /// <summary>底层包（只读；导出仍以 <see cref="Package"/> 为准，保证字节规则不变）。</summary>
        public Package Package { get; private set; }

        public string Key
        {
            get { return Package == null ? string.Empty : Package.Key; }
        }

        public string PackageIdentifier
        {
            get { return Package == null ? string.Empty : (Package.PackageIdentifier ?? string.Empty); }
        }

        public string Name
        {
            get { return Package == null ? string.Empty : (Package.Name ?? string.Empty); }
        }

        public string Version
        {
            get { return Package == null ? string.Empty : (Package.Version ?? string.Empty); }
        }

        public string AvailableVersion
        {
            get { return Package == null ? string.Empty : (Package.AvailableVersion ?? string.Empty); }
        }

        public string Source
        {
            get { return Package == null ? string.Empty : (Package.Source ?? string.Empty); }
        }

        /// <summary>能不能被 winget 重装（决定行是否可勾）。</summary>
        public bool Reinstallable
        {
            get { return Package != null && Package.Reinstallable; }
        }

        /// <summary>是不是运行库（仅展示）。</summary>
        public bool IsDependency
        {
            get { return Package != null && Package.IsDependency; }
        }

        /// <summary>所属分组（软件 / 运行库 / winget 不支持）。</summary>
        public string Group
        {
            get { return Package == null ? string.Empty : Groups.GroupOf(Package); }
        }

        /// <summary>显示名：Name 为空回落包 ID（与原 <c>PackageRowControl</c> 一致）。</summary>
        public string DisplayName
        {
            get
            {
                if (Package == null)
                {
                    return string.Empty;
                }

                return string.IsNullOrEmpty(Package.Name)
                    ? (Package.PackageIdentifier ?? string.Empty)
                    : Package.Name;
            }
        }

        /// <summary>
        /// 勾选态。setter 对「不可重装行」是空操作（永不勾上），并只在本行内触发通知；
        /// 真实勾选表仍由 ViewModel 持有，Model 只是它的投影视图。
        /// </summary>
        public bool IsChecked
        {
            get { return _isChecked; }
            set
            {
                if (!Reinstallable && value)
                {
                    return;
                }

                SetProperty(ref _isChecked, value, "IsChecked");
            }
        }

        /// <summary>从包 + 勾选态投影一行；不可重装行恒为未勾。</summary>
        public static PackageRowModel From(Package package, bool isChecked)
        {
            bool on = package != null && package.Reinstallable && isChecked;
            return new PackageRowModel(package, on);
        }
    }
}
