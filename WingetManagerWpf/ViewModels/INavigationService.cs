using System;
using System.Collections.Generic;
using WingetManagerWpf.Models;

namespace WingetManagerWpf.ViewModels
{
    /// <summary>
    /// 页面导航（v7：5 个一级目的地）。纯逻辑接口，**不碰任何 <c>System.Windows</c>**，
    /// 因此可被控制台自测直接链接断言。
    /// <para>
    /// 真正的「换哪个 Page」由 S4 的 <c>Views/Shell</c> 订阅 <see cref="Changed"/> 后完成；
    /// 本层只维护导航历史与当前项，保证「Esc 逐层返回 / Ctrl+1~5 切页 / 返回主页」的语义单一。
    /// </para>
    /// </summary>
    public interface INavigationService
    {
        /// <summary>当前目的地（栈顶）；栈空返回 null。</summary>
        NavigationRequest Current { get; }

        /// <summary>是否可返回（栈深 &gt; 1）。</summary>
        bool CanGoBack { get; }

        /// <summary>当前项 / 栈深发生变化。</summary>
        event EventHandler Changed;

        /// <summary>
        /// 压栈并切到目标。导航到「与当前项相同目的地且相同参数」时返回 false 且不压栈
        /// （避免重复点击把返回栈撑满重复项）。
        /// </summary>
        bool Navigate(NavigationRequest request);

        /// <summary>返回上一页；在栈底（清单主页）时返回 false。</summary>
        bool GoBack();

        /// <summary>清空历史并以给定请求作为唯一根（用于「返回软件清单主页」）。</summary>
        void Reset(NavigationRequest request);
    }

    /// <summary>
    /// <see cref="INavigationService"/> 的默认实现：一个显式栈。构造即以「软件清单」为默认主页。
    /// 纯内存、无副作用，可被自测完整覆盖 push / pop / 参数 / 默认根。
    /// </summary>
    public sealed class NavigationStack : INavigationService
    {
        private readonly List<NavigationRequest> _stack = new List<NavigationRequest>();

        public NavigationStack()
        {
            _stack.Add(new NavigationRequest(NavigationDestination.Packages));
        }

        public NavigationRequest Current
        {
            get { return _stack.Count == 0 ? null : _stack[_stack.Count - 1]; }
        }

        public bool CanGoBack
        {
            get { return _stack.Count > 1; }
        }

        public event EventHandler Changed;

        public bool Navigate(NavigationRequest request)
        {
            if (request == null)
            {
                return false;
            }

            NavigationRequest top = Current;
            if (top != null
                && top.Destination == request.Destination
                && string.Equals(top.Parameter, request.Parameter, StringComparison.Ordinal))
            {
                return false;
            }

            _stack.Add(request);
            RaiseChanged();
            return true;
        }

        public bool GoBack()
        {
            if (!CanGoBack)
            {
                return false;
            }

            _stack.RemoveAt(_stack.Count - 1);
            RaiseChanged();
            return true;
        }

        public void Reset(NavigationRequest request)
        {
            _stack.Clear();
            _stack.Add(request ?? new NavigationRequest(NavigationDestination.Packages));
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
