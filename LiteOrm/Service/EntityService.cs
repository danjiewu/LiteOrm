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
    /// <summary>
    /// 实体业务服务类 - 提供实体类的增删改查等业务操作
    /// </summary>
    /// <typeparam name="T">实体类型</typeparam>
    /// <typeparam name="TView">实体视图类型，用于查询操作，必须继承自T</typeparam>
    /// <remarks>
    /// EntityService&lt;T, TView&gt; 是一个业务服务类，提供对实体类型的完整业务操作支持。
    /// 
    /// 主要功能包括：
    /// 1. 插入操作 - Insert() 和 InsertAsync() 方法用于插入新的实体
    /// 2. 更新操作 - Update() 和 UpdateAsync() 方法用于更新现有的实体
    /// 3. 删除操作 - Delete() 和 DeleteAsync() 方法用于删除指定的实体
    /// 4. 批量操作 - Batch()、BatchInsert()、BatchUpdate() 等批量操作方法
    /// 5. 异步支持 - 提供基于 Task 的异步方法以支持异步编程
    /// 6. 事务支持 - 通过 SessionManager 支持事务处理
    /// 7. 查询操作 - 继承自 EntityViewService，提供各种查询能力
    /// 8. 事件通知 - 通过 IEntityServiceEvent&lt;T&gt; 订阅增删改操作前后的回调，订阅者在首次触发通知时惰性解析
    /// 
    /// 该类继承自 EntityViewService&lt;TView&gt; 并实现了 IEntityService&lt;T&gt; 和 IEntityServiceAsync&lt;T&gt; 接口，
    /// 提供强类型的业务服务。
    /// 
    /// 使用示例：
    /// <code>
    /// var service = serviceProvider.GetRequiredService&lt;IEntityService&lt;User&gt;&gt;();
    /// 
    /// // 插入实体
    /// var user = new User { Name = "John", Email = "john@example.com" };
    /// bool inserted = service.Insert(user);
    /// 
    /// // 异步插入
    /// bool insertedAsync = await service.InsertAsync(user);
    /// 
    /// // 更新实体
    /// user.Name = "Jane";
    /// bool updated = service.Update(user);
    /// 
    /// // 删除实体
    /// bool deleted = service.Delete(user.Id);
    /// 
    /// // 批量操作
    /// var users = new[] { user1, user2, user3 };
    /// await service.BatchInsertAsync(users);
    /// </code>
    /// </remarks>
    [AutoRegister(Lifetime = Lifetime.Scoped)]
    public partial class EntityService<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] T, [DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] TView> : EntityViewService<TView>, IEntityService<T>, IEntityServiceAsync<T>, IEntityService, IEntityServiceAsync
        where T : notnull
        where TView : T
    {
        /// <summary>
        /// 获取实体数据访问对象。
        /// </summary>
        protected ObjectDAO<T> ObjectDAO { get; }

        /// <summary>
        /// 获取服务提供程序，供派生类解析其他依赖。
        /// </summary>
        protected IServiceProvider ServiceProvider { get; }

        /// <summary>
        /// 事件订阅者集合的惰性持有者。
        /// </summary>
        /// <remarks>
        /// 构造服务实例时只创建 <see cref="Lazy{T}"/> 本身，不解析订阅者；首次触发事件通知时才向服务容器索取。
        /// 默认的 <see cref="LazyThreadSafetyMode.ExecutionAndPublication"/> 保证同一作用域内并发首访只解析一次，
        /// 不会各自解析出不同的订阅者实例。未注册任何订阅者时得到空集合，<c>Notify</c> 的两个重载便退化为空循环。
        /// 解析失败（例如订阅者构造函数抛异常）时异常会被 <see cref="Lazy{T}"/> 缓存，后续访问重复抛出同一异常。
        /// </remarks>
        private readonly Lazy<IReadOnlyList<IEntityServiceEvent<T>>> _eventListeners;

        /// <summary>
        /// 初始化 <see cref="EntityService{T, TView}"/> 类的新实例。
        /// </summary>
        /// <param name="serviceProvider">服务提供程序，用于解析数据访问对象，并在首次触发事件通知时解析事件订阅者。</param>
        public EntityService(IServiceProvider serviceProvider)
            : base(serviceProvider)
        {
            ServiceProvider = serviceProvider;
            ObjectDAO = ServiceProvider.GetRequiredService<ObjectDAO<T>>();
            _eventListeners = new Lazy<IReadOnlyList<IEntityServiceEvent<T>>>(() => ResolveEventListeners(ServiceProvider));
        }

    }

    /// <summary>
    /// 当实体视图与实体类型相同时的实体服务基类。
    /// </summary>
    /// <remarks>
    /// 这个泛型类是 EntityService&lt;T, TView&gt; 的便利版本，当实体和实体视图类型相同时使用。
    /// 它简化了在这种常见场景中的类型参数传递。
    /// </remarks>
    /// <typeparam name="T">实体类型，同时也是实体视图类型。</typeparam>
    public class EntityService<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] T> : EntityService<T, T>
        where T : notnull
    {
        /// <summary>
        /// 初始化 <see cref="EntityService{T}"/> 类的新实例。
        /// </summary>
        /// <param name="serviceProvider">服务提供程序，用于解析数据访问对象。</param>
        public EntityService(IServiceProvider serviceProvider)
            : base(serviceProvider)
        {
        }
    }
}
