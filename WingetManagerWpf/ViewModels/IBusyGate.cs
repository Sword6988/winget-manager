using System;

namespace WingetManagerWpf.ViewModels
{
    /// <summary>
    /// 应用级「忙」闸门（导出等长事务期间置位）。
    /// <para>
    /// 承载 <c>ExportDialog.xaml.cs:24-27</c> 原有的「模态互斥」语义：一旦进入导出事务，
    /// 导航、重复导出、相关快捷键全部被这道闸门挡下，并显示 busy 遮罩；页面化之后
    /// 靠它而不是靠模态窗口来保证「两条导出链不会同写一个 bat」。
    /// </para>
    /// <para>
    /// 纯 WPF-free：由 S1 的 AppServices 持**单一实例**，Shell、导航、命令共同消费。
    /// </para>
    /// </summary>
    public interface IBusyGate
    {
        /// <summary>是否处于忙态。</summary>
        bool IsBusy { get; }

        /// <summary>忙态变化（幂等：只有真正变了才触发）。</summary>
        event EventHandler Changed;
    }

    /// <summary>
    /// <see cref="IBusyGate"/> 的默认实现。约定在 UI 线程置位（S1 的 AppServices 负责），
    /// 因此内部不持锁；<see cref="SetBusy"/> 幂等，同值不重复通知。
    /// </summary>
    public sealed class BusyGate : IBusyGate
    {
        private bool _busy;

        public bool IsBusy
        {
            get { return _busy; }
        }

        public event EventHandler Changed;

        /// <summary>置位 / 复位；返回是否真的发生了变化。</summary>
        public bool SetBusy(bool busy)
        {
            if (_busy == busy)
            {
                return false;
            }

            _busy = busy;
            EventHandler handler = Changed;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }

            return true;
        }
    }
}
