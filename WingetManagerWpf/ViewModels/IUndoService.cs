using System;
using System.Collections.Generic;

namespace WingetManagerWpf.ViewModels
{
    /// <summary>
    /// 单快照撤销（只保留「最近一次减少勾选」之前的勾选表，**不做多步栈**）。
    /// <para>
    /// 从 <c>MainWindow.V3.cs:358-399</c> 的 <c>BeginUndo</c> / <c>UndoLastSelectionChange</c>
    /// 迁出：一是让这段逻辑 WPF-free、可被自测断言；二是页面化后 Ctrl+Z 需要**跨页**有效，
    /// 不能再挂在某个窗口的私有字段上。
    /// </para>
    /// 语义：<see cref="Capture"/> 存快照；<see cref="TryTake"/> 取走即失效（与现网一致 ——
    /// 撤销一次后快照清空，直到下一次「减少勾选」再存）。
    /// </summary>
    public interface IUndoService
    {
        /// <summary>是否有可撤销的快照。</summary>
        bool CanUndo { get; }

        /// <summary>待撤销操作的一句话描述（用于撤销条 / Toast）。</summary>
        string PendingMessage { get; }

        /// <summary>快照状态变化（CanUndo / PendingMessage 改变时触发）。</summary>
        event EventHandler Changed;

        /// <summary>在「减少勾选」之前留一份快照；内部做防御性拷贝，调用方之后再改原表不影响快照。</summary>
        void Capture(IDictionary<string, bool> snapshot, string message);

        /// <summary>取走快照，成功返回 true 并清空；无可撤销时返回 false。</summary>
        bool TryTake(out IDictionary<string, bool> snapshot, out string message);

        /// <summary>丢弃当前快照（不触发撤销）。</summary>
        void Clear();
    }

    /// <summary>
    /// <see cref="IUndoService"/> 的默认实现：单快照 + 防御性拷贝。
    /// 线程约定同现网（仅在 UI 线程调用），内部不持锁。
    /// </summary>
    public sealed class UndoService : IUndoService
    {
        private Dictionary<string, bool> _snapshot;
        private string _message;

        public bool CanUndo
        {
            get { return _snapshot != null; }
        }

        public string PendingMessage
        {
            get { return _message; }
        }

        public event EventHandler Changed;

        public void Capture(IDictionary<string, bool> snapshot, string message)
        {
            var copy = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (snapshot != null)
            {
                foreach (KeyValuePair<string, bool> pair in snapshot)
                {
                    copy[pair.Key] = pair.Value;
                }
            }

            _snapshot = copy;
            _message = message;
            RaiseChanged();
        }

        public bool TryTake(out IDictionary<string, bool> snapshot, out string message)
        {
            if (_snapshot == null)
            {
                snapshot = null;
                message = null;
                return false;
            }

            snapshot = _snapshot;
            message = _message;
            _snapshot = null;
            _message = null;
            RaiseChanged();
            return true;
        }

        public void Clear()
        {
            if (_snapshot == null && _message == null)
            {
                return;
            }

            _snapshot = null;
            _message = null;
            RaiseChanged();
        }

        private void RaiseChanged()
        {
            EventHandler handler = Changed;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }
    }
}
