using LiteOrm.Common;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LiteOrm.Service
{
    public partial class EntityService<T, TView> : EntityViewService<TView>, IEntityService<T>, IEntityServiceAsync<T>, IEntityService, IEntityServiceAsync
        where T : notnull
        where TView : T
    {
        #region Event Notification

        /// <summary>
        /// 从服务容器解析事件订阅者集合。
        /// </summary>
        private static IReadOnlyList<IEntityServiceEvent<T>> ResolveEventListeners(IServiceProvider serviceProvider)
        {
            var listeners = serviceProvider.GetServices<IEntityServiceEvent<T>>();
            return listeners as IReadOnlyList<IEntityServiceEvent<T>> ?? listeners.ToList();
        }

        /// <summary>
        /// 触发 Before 事件回调；任一订阅者返回 <see langword="false"/> 即取消操作。
        /// </summary>
        private bool Notify(Func<IEntityServiceEvent<T>, bool> notify)
        {
            foreach (var listener in _eventListeners.Value)
            {
                if (!notify(listener))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// 触发 After 事件回调。
        /// </summary>
        private void Notify(Action<IEntityServiceEvent<T>> notify)
        {
            foreach (var listener in _eventListeners.Value)
            {
                notify(listener);
            }
        }

        #endregion
    }
}
