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
    public class EntityService<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] T, [DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] TView> : EntityViewService<TView>, IEntityService<T>, IEntityServiceAsync<T>, IEntityService, IEntityServiceAsync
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

        #region IEntityService<T> 成员

        /// <summary>
        /// 获取实体类型
        /// </summary>
        public Type EntityType
        {
            get { return typeof(T); }
        }

        /// <summary>
        /// 插入实体
        /// </summary>
        /// <param name="entity">要插入的实体</param>
        /// <returns>是否插入成功</returns>
        public virtual bool Insert(T entity)
        {
            if (!Notify(l => l.OnInserting(entity)))
                return false;
            bool result;
            if (entity is IArged arg)
                result = ObjectDAO.WithArgs(arg.TableArgs).Insert(entity);
            else
                result = ObjectDAO.Insert(entity);
            if (result)
                Notify(l => l.OnInserted(entity));
            return result;
        }

        /// <summary>
        /// 更新实体
        /// </summary>
        /// <param name="entity">要更新的实体</param>
        /// <returns>是否更新成功</returns>
        public virtual bool Update(T entity)
        {
            if (!Notify(l => l.OnUpdating(entity)))
                return false;
            bool result;
            if (entity is IArged arg)
                result = ObjectDAO.WithArgs(arg.TableArgs).Update(entity);
            else
                result = ObjectDAO.Update(entity);
            if (result)
                Notify(l => l.OnUpdated(entity));
            return result;
        }

        /// <summary>
        /// 批量处理实体操作（插入、更新、删除）。
        /// </summary>
        /// <remarks>
        /// 将所有操作按类型分组，并分别执行批量插入、批量更新或批量删除，以提高性能。
        /// </remarks>
        /// <param name="entities">实体操作集合，每个项目包含实体和操作类型（插入、更新或删除）。</param>
        public virtual void Batch(IEnumerable<EntityOperation<T>> entities)
        {
            var groups = entities.GroupBy(e => e.Operation);
            foreach (var group in groups)
            {
                var items = group.Select(e => e.Entity!);
                switch (group.Key)
                {
                    case OpDef.Insert:
                        BatchInsert(items);
                        break;
                    case OpDef.Update:
                        BatchUpdate(items);
                        break;
                    case OpDef.Delete:
                        BatchDelete(items);
                        break;
                }
            }
        }

        /// <summary>
        /// 异步批量处理实体操作（插入、更新、删除）。
        /// </summary>
        /// <remarks>
        /// 将所有操作按类型分组，并分别异步执行批量插入、批量更新或批量删除。
        /// </remarks>
        /// <param name="entities">实体操作集合。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务。</returns>
        public async virtual Task BatchAsync(IEnumerable<EntityOperation<T>> entities, CancellationToken cancellationToken = default)
        {
            var groups = entities.GroupBy(e => e.Operation);
            foreach (var group in groups)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var items = group.Select(e => e.Entity!);
                switch (group.Key)
                {
                    case OpDef.Insert:
                        await BatchInsertAsync(items, cancellationToken).ConfigureAwait(false);
                        break;
                    case OpDef.Update:
                        await BatchUpdateAsync(items, cancellationToken).ConfigureAwait(false);
                        break;
                    case OpDef.Delete:
                        await BatchDeleteAsync(items, cancellationToken).ConfigureAwait(false);
                        break;
                }
            }
        }

        /// <summary>
        /// 异步批量插入实体。
        /// </summary>
        /// <remarks>
        /// 该方法在会话上下文中异步执行批量插入操作，自动处理分表（分片）场景。
        /// </remarks>
        /// <param name="entities">要插入的实体集合。</param>
        /// <param name="cancellationToken">取消令牌，用于支持异步操作的取消。</param>
        /// <returns>表示异步操作的任务。</returns>
        public async virtual Task BatchInsertAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default)
        {
            var items = entities as IReadOnlyList<T> ?? entities.ToList();
            var remaining = new List<T>(items.Count);
            foreach (var item in items)
            {
                if (Notify(l => l.OnInserting(item)))
                    remaining.Add(item);
            }
            if (remaining.Count == 0)
                return;
            if (typeof(IArged).IsAssignableFrom(typeof(T)))
            {
                var groups = remaining.ToLookup(t => ((IArged)t!).TableArgs!, StringArrayEqualityComparer.Instance);
                foreach (var group in groups)
                {
                    await ObjectDAO.WithArgs(group.Key).BatchInsertAsync(group, cancellationToken).ConfigureAwait(false);
                }
            }
            else
                await ObjectDAO.BatchInsertAsync(remaining, cancellationToken).ConfigureAwait(false);
            foreach (var item in remaining)
            {
                Notify(l => l.OnInserted(item));
            }
        }

        /// <summary>
        /// 异步批量更新实体。
        /// </summary>
        /// <remarks>
        /// 该方法在会话上下文中异步执行批量更新操作，支持分表场景。
        /// </remarks>
        /// <param name="entities">要更新的实体集合。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务。</returns>
        public async virtual Task BatchUpdateAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default)
        {
            var items = entities as IReadOnlyList<T> ?? entities.ToList();
            var remaining = new List<T>(items.Count);
            foreach (var item in items)
            {
                if (Notify(l => l.OnUpdating(item)))
                    remaining.Add(item);
            }
            if (remaining.Count == 0)
                return;
            if (typeof(IArged).IsAssignableFrom(typeof(T)))
            {
                var groups = remaining.ToLookup(t => ((IArged)t!).TableArgs!, StringArrayEqualityComparer.Instance);
                foreach (var group in groups)
                {
                    await ObjectDAO.WithArgs(group.Key).BatchUpdateAsync(group, cancellationToken).ConfigureAwait(false);
                }
            }
            else
                await ObjectDAO.BatchUpdateAsync(remaining, cancellationToken).ConfigureAwait(false);
            foreach (var item in remaining)
            {
                Notify(l => l.OnUpdated(item));
            }
        }

        /// <summary>
        /// 异步批量更新或插入实体。
        /// </summary>
        /// <remarks>
        /// 该方法在会话上下文中异步执行批量更新或插入操作。对于集合中的每个实体，
        /// 如果主键已存在则更新，否则插入新记录。
        /// </remarks>
        /// <param name="entities">要处理的实体集合。</param>
        /// <param name="cancellationToken">取消令牌，用于支持异步操作的取消。</param>
        /// <returns>表示异步操作的任务。</returns>
        public async virtual Task BatchUpdateOrInsertAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default)
        {
            var items = entities as IReadOnlyList<T> ?? entities.ToList();
            var remaining = new List<T>(items.Count);
            foreach (var item in items)
            {
                if (Notify(l => l.OnUpdatingOrInserting(item)))
                    remaining.Add(item);
            }
            if (remaining.Count == 0)
                return;
            if (typeof(IArged).IsAssignableFrom(typeof(T)))
            {
                var groups = remaining.ToLookup(t => ((IArged)t!).TableArgs!, StringArrayEqualityComparer.Instance);
                foreach (var group in groups)
                {
                    await ObjectDAO.WithArgs(group.Key).BatchUpdateOrInsertAsync(group, cancellationToken).ConfigureAwait(false);
                }
            }
            else
                await ObjectDAO.BatchUpdateOrInsertAsync(remaining, cancellationToken).ConfigureAwait(false);
            foreach (var item in remaining)
            {
                Notify(l => l.OnUpdatedOrInserted(item));
            }
        }

        /// <summary>
        /// 异步批量删除实体。
        /// </summary>
        /// <remarks>
        /// 该方法在会话上下文中异步执行批量删除操作，支持分表场景。
        /// </remarks>
        /// <param name="entities">要删除的实体集合。</param>
        /// <param name="cancellationToken">取消令牌，用于支持异步操作的取消。</param>
        /// <returns>表示异步操作的任务。</returns>
        public async virtual Task BatchDeleteAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default)
        {
            var items = entities as IReadOnlyList<T> ?? entities.ToList();
            var remaining = new List<T>(items.Count);
            foreach (var item in items)
            {
                if (Notify(l => l.OnDeleting(item)))
                    remaining.Add(item);
            }
            if (remaining.Count == 0)
                return;
            if (typeof(IArged).IsAssignableFrom(typeof(T)))
            {
                var groups = remaining.ToLookup(t => ((IArged)t!).TableArgs!, StringArrayEqualityComparer.Instance);
                foreach (var group in groups)
                {
                    await ObjectDAO.WithArgs(group.Key).BatchDeleteAsync(group, cancellationToken).ConfigureAwait(false);
                }
            }
            else
                await ObjectDAO.BatchDeleteAsync(remaining, cancellationToken).ConfigureAwait(false);
            foreach (var item in remaining)
            {
                Notify(l => l.OnDeleted(item));
            }
        }

        /// <summary>
        /// 异步批量根据 ID 删除实体。
        /// </summary>
        /// <remarks>
        /// 该方法在会话上下文中异步执行批量删除操作，根据 ID 集合快速删除相应的记录。
        /// 适用于需要根据主键快速删除多条记录的场景。
        /// </remarks>
        /// <param name="ids">要删除的实体 ID 集合。</param>
        /// <param name="cancellationToken">取消令牌，用于支持异步操作的取消。</param>
        /// <param name="tableArgs">分表参数。</param>
        /// <returns>表示异步操作的任务。</returns>
        public async virtual Task BatchDeleteIDAsync(IEnumerable ids, CancellationToken cancellationToken = default, params string[]? tableArgs)
        {
            if (!Notify(l => l.OnBatchDeleteIDing(ids, tableArgs)))
                return;
            await ObjectDAO.WithArgs(tableArgs).BatchDeleteByKeysAsync(ids, cancellationToken).ConfigureAwait(false);
            Notify(l => l.OnBatchDeleteIDed(ids, tableArgs));
        }

        /// <summary>
        /// 异步插入实体。
        /// </summary>
        /// <remarks>
        /// 该方法在会话上下文中异步执行插入操作，返回插入是否成功的布尔值。
        /// 如果实体实现了 IArged 接口，会自动使用其分表参数。
        /// </remarks>
        /// <param name="entity">要插入的实体。</param>
        /// <param name="cancellationToken">取消令牌，用于支持异步操作的取消。</param>
        /// <returns>表示异步操作的任务，任务结果为是否插入成功。</returns>
        public async virtual Task<bool> InsertAsync(T entity, CancellationToken cancellationToken = default)
        {
            if (!Notify(l => l.OnInserting(entity)))
                return false;
            bool result;
            if (entity is IArged arg)
                result = await ObjectDAO.WithArgs(arg.TableArgs).InsertAsync(entity, cancellationToken).ConfigureAwait(false);
            else
                result = await ObjectDAO.InsertAsync(entity, cancellationToken).ConfigureAwait(false);
            if (result)
                Notify(l => l.OnInserted(entity));
            return result;
        }

        /// <summary>
        /// 异步更新实体。
        /// </summary>
        /// <remarks>
        /// 该方法在会话上下文中异步执行更新操作，根据实体的主键值更新对应的记录。
        /// 如果实体实现了 IArged 接口，会自动使用其分表参数。
        /// </remarks>
        /// <param name="entity">要更新的实体。</param>
        /// <param name="cancellationToken">取消令牌，用于支持异步操作的取消。</param>
        /// <returns>表示异步操作的任务，任务结果为是否更新成功。</returns>
        public async virtual Task<bool> UpdateAsync(T entity, CancellationToken cancellationToken = default)
        {
            if (!Notify(l => l.OnUpdating(entity)))
                return false;
            bool result;
            if (entity is IArged arg)
                result = await ObjectDAO.WithArgs(arg.TableArgs).UpdateAsync(entity, null, cancellationToken).ConfigureAwait(false);
            else
                result = await ObjectDAO.UpdateAsync(entity, null, cancellationToken).ConfigureAwait(false);
            if (result)
                Notify(l => l.OnUpdated(entity));
            return result;
        }

        /// <summary>
        /// 异步更新或插入实体。
        /// </summary> 
        /// <remarks>
        /// 该方法在会话上下文中异步执行更新或插入操作，根据实体的主键值决定是更新还是插入。
        /// </remarks>
        /// <param name="entity">要更新或插入的实体。</param>
        /// <param name="cancellationToken">取消令牌，用于支持异步操作的取消。</param>
        /// <returns>表示异步操作的任务，任务结果为是否操作成功。</returns>
        public async virtual Task<bool> UpdateOrInsertAsync(T entity, CancellationToken cancellationToken = default)
        {
            if (!Notify(l => l.OnUpdatingOrInserting(entity)))
                return false;
            var dao = ObjectDAO;
            if (entity is IArged arg)
                dao = dao.WithArgs(arg.TableArgs);
            switch (await dao.UpdateOrInsertAsync(entity, cancellationToken).ConfigureAwait(false))
            {
                case UpdateOrInsertResult.Inserted:
                    Notify(l => l.OnUpdatedOrInserted(entity));
                    return true;
                case UpdateOrInsertResult.Updated:
                    Notify(l => l.OnUpdatedOrInserted(entity));
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 更新或插入实体。
        /// </summary>
        /// <remarks>
        /// 根据实体的主键检查记录是否存在：
        /// 如果主键已存在则执行更新操作，否则执行插入操作。
        /// 这是一个原子操作，适用于"upsert"（更新或插入）场景。
        /// </remarks>
        /// <param name="entity">要更新或插入的实体。</param>
        /// <returns>是否操作成功（插入或更新）。</returns>
        public virtual bool UpdateOrInsert(T entity)
        {
            if (!Notify(l => l.OnUpdatingOrInserting(entity)))
                return false;
            var dao = ObjectDAO;
            if (entity is IArged arg)
                dao = dao.WithArgs(arg.TableArgs);
            switch (dao.UpdateOrInsert(entity))
            {
                case UpdateOrInsertResult.Inserted:
                    Notify(l => l.OnUpdatedOrInserted(entity));
                    return true;
                case UpdateOrInsertResult.Updated:
                    Notify(l => l.OnUpdatedOrInserted(entity));
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 根据 ID 删除实体。
        /// </summary>
        /// <remarks>
        /// 根据实体的主键值快速删除相应的记录。这是按主键删除的最常用方法。
        /// </remarks>
        /// <param name="id">实体的主键值。</param>
        /// <param name="tableArgs">表名参数，用于支持分表场景。</param>
        /// <returns>是否删除成功。</returns>
        public virtual bool DeleteID(object id, params string[]? tableArgs)
        {
            if (!Notify(l => l.OnDeleteIDing(id, tableArgs)))
                return false;
            var result = ObjectDAO.WithArgs(tableArgs).DeleteByKeys(id);
            if (result)
                Notify(l => l.OnDeleteIDed(id, tableArgs));
            return result;
        }

        /// <summary>
        /// 删除实体。
        /// </summary>
        /// <remarks>
        /// 根据实体的主键值删除相应的数据库记录。实体必须包含有效的主键值。
        /// 如果实体实现了 IArged 接口，会自动使用其分表参数。
        /// </remarks>
        /// <param name="entity">要删除的实体</param>
        /// <returns>是否删除成功</returns>
        public virtual bool Delete(T entity)
        {
            if (!Notify(l => l.OnDeleting(entity)))
                return false;
            bool result;
            if (entity is IArged arg)
                result = ObjectDAO.WithArgs(arg.TableArgs).Delete(entity);
            else
                result = ObjectDAO.Delete(entity);
            if (result)
                Notify(l => l.OnDeleted(entity));
            return result;
        }

        /// <summary>
        /// 根据条件删除实体。
        /// </summary>
        /// <remarks>
        /// 根据 Lambda 表达式条件批量删除满足条件的所有记录。
        /// 支持复杂的条件表达式来精确控制删除范围。
        /// </remarks>
        /// <param name="expr">删除条件表达式，用于筛选要删除的记录。</param>
        /// <param name="tableArgs">表名参数，用于支持分表场景。</param>
        /// <returns>删除的记录数。</returns>
        public virtual int DeleteAll(LogicExpr? expr, params string[]? tableArgs)
        {
            if (!Notify(l => l.OnDeleteAlling(expr, tableArgs)))
                return 0;
            var count = ObjectDAO.WithArgs(tableArgs).Delete(expr);
            if (count > 0)
                Notify(l => l.OnDeleteAlled(count, expr, tableArgs));
            return count;
        }

        /// <summary>
        /// 根据UpdateExpr更新实体。
        /// </summary>
        /// <remarks>
        /// 根据 UpdateExpr 表达式更新满足条件的记录。
        /// 支持复杂的更新操作，包括使用数据库函数、子查询等。
        /// </remarks>
        /// <param name="expr">更新表达式，包含更新的字段和条件。</param>
        /// <param name="tableArgs">表名参数，用于支持分表场景。</param>
        /// <returns>更新的记录数。</returns>
        public virtual int UpdateAll(UpdateExpr expr, params string[]? tableArgs)
        {
            if (!Notify(l => l.OnUpdateAlling(expr, tableArgs)))
                return 0;
            var count = ObjectDAO.WithArgs(tableArgs).Update(expr);
            if (count > 0)
                Notify(l => l.OnUpdateAlled(count, expr, tableArgs));
            return count;
        }

        /// <summary>
        /// 批量插入实体。
        /// </summary>
        /// <remarks>
        /// 此方法将集合中的所有实体批量插入到数据库。
        /// 如果实体实现了 IArged 接口，会自动按分表参数分组，分别对不同的分表执行插入操作。
        /// </remarks>
        /// <param name="entities">要插入的实体集合。</param>
        public virtual void BatchInsert(IEnumerable<T> entities)
        {
            var items = entities as IReadOnlyList<T> ?? entities.ToList();
            var remaining = new List<T>(items.Count);
            foreach (var item in items)
            {
                if (Notify(l => l.OnInserting(item)))
                    remaining.Add(item);
            }
            if (remaining.Count == 0)
                return;
            if (typeof(IArged).IsAssignableFrom(typeof(T)))
            {
                var groups = remaining.ToLookup(t => ((IArged)t!).TableArgs!, StringArrayEqualityComparer.Instance);
                foreach (var group in groups)
                {
                    ObjectDAO.WithArgs(group.Key).BatchInsert(group);
                }
            }
            else
                ObjectDAO.BatchInsert(remaining);
            foreach (var item in remaining)
            {
                Notify(l => l.OnInserted(item));
            }
        }

        /// <summary>
        /// 批量更新实体。
        /// </summary>
        /// <remarks>
        /// 此方法批量更新集合中的每个实体，支持分表场景。
        /// </remarks>
        /// <param name="entities">要更新的实体集合。</param>
        public virtual void BatchUpdate(IEnumerable<T> entities)
        {
            var items = entities as IReadOnlyList<T> ?? entities.ToList();
            var remaining = new List<T>(items.Count);
            foreach (var item in items)
            {
                if (Notify(l => l.OnUpdating(item)))
                    remaining.Add(item);
            }
            if (remaining.Count == 0)
                return;
            if (typeof(IArged).IsAssignableFrom(typeof(T)))
            {
                var groups = remaining.ToLookup(t => ((IArged)t!).TableArgs!, StringArrayEqualityComparer.Instance);
                foreach (var group in groups)
                {
                    ObjectDAO.WithArgs(group.Key).BatchUpdate(group);
                }
            }
            else
                ObjectDAO.BatchUpdate(remaining);
            foreach (var item in remaining)
            {
                Notify(l => l.OnUpdated(item));
            }
        }

        /// <summary>
        /// 批量更新或插入实体。
        /// </summary>
        /// <remarks>
        /// 此方法对集合中的每个实体执行更新或插入操作。对于每个实体：
        /// 如果主键已存在则执行更新，否则执行插入操作。
        /// </remarks>
        /// <param name="entities">要处理的实体集合。</param>
        public virtual void BatchUpdateOrInsert(IEnumerable<T> entities)
        {
            var items = entities as IReadOnlyList<T> ?? entities.ToList();
            var remaining = new List<T>(items.Count);
            foreach (var item in items)
            {
                if (Notify(l => l.OnUpdatingOrInserting(item)))
                    remaining.Add(item);
            }
            if (remaining.Count == 0)
                return;
            if (typeof(IArged).IsAssignableFrom(typeof(T)))
            {
                var groups = remaining.ToLookup(t => ((IArged)t!).TableArgs!, StringArrayEqualityComparer.Instance);
                foreach (var group in groups)
                {
                    ObjectDAO.WithArgs(group.Key).BatchUpdateOrInsert(group);
                }
            }
            else
                ObjectDAO.BatchUpdateOrInsert(remaining);
            foreach (var item in remaining)
            {
                Notify(l => l.OnUpdatedOrInserted(item));
            }
        }

        /// <summary>
        /// 批量删除实体。
        /// </summary>
        /// <remarks>
        /// 此方法批量删除实体集合，支持分表场景。
        /// </remarks>
        /// <param name="entities">要删除的实体集合。</param>
        public virtual void BatchDelete(IEnumerable<T> entities)
        {
            var items = entities as IReadOnlyList<T> ?? entities.ToList();
            var remaining = new List<T>(items.Count);
            foreach (var item in items)
            {
                if (Notify(l => l.OnDeleting(item)))
                    remaining.Add(item);
            }
            if (remaining.Count == 0)
                return;
            if (typeof(IArged).IsAssignableFrom(typeof(T)))
            {
                var groups = remaining.ToLookup(t => ((IArged)t!).TableArgs!, StringArrayEqualityComparer.Instance);
                foreach (var group in groups)
                {
                    ObjectDAO.WithArgs(group.Key).BatchDelete(group);
                }
            }
            else
                ObjectDAO.BatchDelete(remaining);
            foreach (var item in remaining)
            {
                Notify(l => l.OnDeleted(item));
            }
        }

        /// <summary>
        /// 批量根据 ID 删除实体。
        /// </summary>
        /// <remarks>
        /// 此方法根据提供的 ID 集合批量删除相应的记录。
        /// 这是一个高效的按主键删除多条记录的方法。
        /// </remarks>
        /// <param name="ids">要删除的实体 ID 集合。</param>
        /// <param name="tableArgs">分表参数。</param>
        public virtual void BatchDeleteID(IEnumerable ids, params string[]? tableArgs)
        {
            if (!Notify(l => l.OnBatchDeleteIDing(ids, tableArgs)))
                return;
            ObjectDAO.WithArgs(tableArgs).BatchDeleteByKeys(ids);
            Notify(l => l.OnBatchDeleteIDed(ids, tableArgs));
        }

        #endregion

        #region IEntityService 成员

        /// <summary>
        /// 隐式接口实现：插入实体对象的非泛型版本。
        /// </summary>
        /// <param name="entity">要插入的实体对象。</param>
        /// <returns>是否插入成功。</returns>
        bool IEntityService.Insert(object entity)
        {
            return Insert((T)entity);
        }

        /// <summary>
        /// 隐式接口实现：更新实体对象的非泛型版本。
        /// </summary>
        /// <param name="entity">要更新的实体对象。</param>
        /// <returns>是否更新成功。</returns>
        bool IEntityService.Update(object entity)
        {
            return Update((T)entity);
        }

        /// <summary>
        /// 隐式接口实现：更新或插入实体对象的非泛型版本。
        /// </summary>
        /// <param name="entity">要处理的实体对象。</param>
        /// <returns>是否操作成功。</returns>
        bool IEntityService.UpdateOrInsert(object entity)
        {
            return UpdateOrInsert((T)entity);
        }

        /// <summary>
        /// 隐式接口实现：批量插入实体集合的非泛型版本。
        /// </summary>
        /// <param name="entities">实体集合。</param>
        void IEntityService.BatchInsert(IEnumerable entities)
        {
            if (entities is IEnumerable<T> typed)
                BatchInsert(typed);
            else
            {
                var list = new List<T>();
                foreach (object entity in entities)
                {
                    list.Add((T)entity);
                }
                BatchInsert(list);
            }
        }

        /// <summary>
        /// 隐式接口实现：批量更新实体集合的非泛型版本。
        /// </summary>
        /// <param name="entities">实体集合。</param>
        void IEntityService.BatchUpdate(IEnumerable entities)
        {
            if (entities is IEnumerable<T> typed)
                BatchUpdate(typed);
            else
            {
                var list = new List<T>();
                foreach (object entity in entities)
                {
                    list.Add((T)entity);
                }
                BatchUpdate(list);
            }
        }

        /// <summary>
        /// 隐式接口实现：批量更新或插入实体集合的非泛型版本。
        /// </summary>
        /// <param name="entities">实体集合。</param>
        void IEntityService.BatchUpdateOrInsert(IEnumerable entities)
        {
            if (entities is IEnumerable<T> typed)
                BatchUpdateOrInsert(typed);
            else
            {
                var list = new List<T>();
                foreach (object entity in entities)
                {
                    list.Add((T)entity);
                }
                BatchUpdateOrInsert(list);
            }
        }

        /// <summary>
        /// 隐式接口实现：批量删除实体集合的非泛型版本。
        /// </summary>
        /// <param name="entities">实体集合。</param>
        void IEntityService.BatchDelete(IEnumerable entities)
        {
            if (entities is IEnumerable<T> typed)
                BatchDelete(typed);
            else
            {
                var list = new List<T>();
                foreach (object entity in entities)
                {
                    list.Add((T)entity);
                }
                BatchDelete(list);
            }
        }

        #endregion

        #region IEntityServiceAsync 成员

        /// <summary>
        /// 隐式接口实现：异步插入实体对象的非泛型版本。
        /// </summary>
        /// <param name="entity">要插入的实体对象。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务，任务结果为是否插入成功。</returns>
        async Task<bool> IEntityServiceAsync.InsertAsync(object entity, CancellationToken cancellationToken)
        {
            return await InsertAsync((T)entity, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 隐式接口实现：异步更新实体对象的非泛型版本。
        /// </summary>
        /// <param name="entity">要更新的实体对象。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务，任务结果为是否更新成功。</returns>
        async Task<bool> IEntityServiceAsync.UpdateAsync(object entity, CancellationToken cancellationToken)
        {
            return await UpdateAsync((T)entity, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 隐式接口实现：异步更新或插入实体对象的非泛型版本。
        /// </summary>
        /// <param name="entity">要处理的实体对象。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务，任务结果为是否操作成功。</returns>
        async Task<bool> IEntityServiceAsync.UpdateOrInsertAsync(object entity, CancellationToken cancellationToken)
        {
            return await UpdateOrInsertAsync((T)entity, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 隐式接口实现：异步批量插入实体集合的非泛型版本。
        /// </summary>
        /// <param name="entities">实体集合。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务。</returns>
        async Task IEntityServiceAsync.BatchInsertAsync(IEnumerable entities, CancellationToken cancellationToken)
        {
            if (entities is IEnumerable<T> typed)
                await BatchInsertAsync(typed, cancellationToken).ConfigureAwait(false);
            else
            {
                var list = new List<T>();
                foreach (object entity in entities)
                {
                    list.Add((T)entity);
                }
                await BatchInsertAsync(list, cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// 隐式接口实现：异步批量更新实体集合的非泛型版本。
        /// </summary>
        /// <param name="entities">实体集合。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务。</returns>
        async Task IEntityServiceAsync.BatchUpdateAsync(IEnumerable entities, CancellationToken cancellationToken)
        {
            if (entities is IEnumerable<T> typed)
                await BatchUpdateAsync(typed, cancellationToken).ConfigureAwait(false);
            else
            {
                var list = new List<T>();
                foreach (object entity in entities)
                {
                    list.Add((T)entity);
                }
                await BatchUpdateAsync(list, cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// 隐式接口实现：异步批量更新或插入实体集合的非泛型版本。
        /// </summary>
        /// <param name="entities">实体集合。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务。</returns>
        async Task IEntityServiceAsync.BatchUpdateOrInsertAsync(IEnumerable entities, CancellationToken cancellationToken)
        {
            if (entities is IEnumerable<T> typed)
                await BatchUpdateOrInsertAsync(typed, cancellationToken).ConfigureAwait(false);
            else
            {
                var list = new List<T>();
                foreach (object entity in entities)
                {
                    list.Add((T)entity);
                }
                await BatchUpdateOrInsertAsync(list, cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// 隐式接口实现：异步批量删除实体集合的非泛型版本。
        /// </summary>
        /// <param name="entities">实体集合。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务。</returns>
        async Task IEntityServiceAsync.BatchDeleteAsync(IEnumerable entities, CancellationToken cancellationToken)
        {
            if (entities is IEnumerable<T> typed)
                await BatchDeleteAsync(typed, cancellationToken).ConfigureAwait(false);
            else
            {
                var list = new List<T>();
                foreach (object entity in entities)
                {
                    list.Add((T)entity);
                }
                await BatchDeleteAsync(list, cancellationToken).ConfigureAwait(false);
            }
        }

        #endregion

        #region IEntityServiceAsync<T> 成员

        /// <summary>
        /// 异步根据条件删除实体。
        /// </summary>
        /// <param name="expr">删除条件。</param>
        /// <param name="tableArgs">表名参数。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>受影响的行数。</returns>
        public async virtual Task<int> DeleteAllAsync(LogicExpr? expr, string[]? tableArgs = null, CancellationToken cancellationToken = default)
        {
            var args = tableArgs ?? Array.Empty<string>();
            if (!Notify(l => l.OnDeleteAlling(expr, args)))
                return 0;
            var count = await ObjectDAO.WithArgs(tableArgs).DeleteAsync(expr, cancellationToken).ConfigureAwait(false);
            if (count > 0)
                Notify(l => l.OnDeleteAlled(count, expr, args));
            return count;
        }

        /// <summary>
        /// 异步根据UpdateExpr更新实体。
        /// </summary>
        /// <param name="expr">更新表达式。</param>
        /// <param name="tableArgs">表名参数。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务，任务结果包含更新的记录数。</returns>
        public async Task<int> UpdateAllAsync(UpdateExpr expr, string[]? tableArgs = null, CancellationToken cancellationToken = default)
        {
            var args = tableArgs ?? Array.Empty<string>();
            if (!Notify(l => l.OnUpdateAlling(expr, args)))
                return 0;
            var count = await ObjectDAO.WithArgs(tableArgs).UpdateAsync(expr, cancellationToken).ConfigureAwait(false);
            if (count > 0)
                Notify(l => l.OnUpdateAlled(count, expr, args));
            return count;
        }

        /// <summary>
        /// 异步根据 ID 删除实体。
        /// </summary>
        /// <param name="id">实体 ID。</param>
        /// <param name="tableArgs">表名参数。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>是否删除成功。</returns>
        public async virtual Task<bool> DeleteIDAsync(object id, string[]? tableArgs = null, CancellationToken cancellationToken = default)
        {
            var args = tableArgs ?? Array.Empty<string>();
            if (!Notify(l => l.OnDeleteIDing(id, args)))
                return false;
            var result = await ObjectDAO.WithArgs(tableArgs).DeleteByKeysAsync(new object[] { id }, cancellationToken).ConfigureAwait(false);
            if (result)
                Notify(l => l.OnDeleteIDed(id, args));
            return result;
        }

        /// <summary>
        /// 异步删除实体。
        /// </summary>
        /// <param name="entity">要删除的实体。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务，任务结果为是否删除成功。</returns>
        public async virtual Task<bool> DeleteAsync(T entity, CancellationToken cancellationToken = default)
        {
            if (!Notify(l => l.OnDeleting(entity)))
                return false;
            bool result;
            if (entity is IArged arg)
                result = await ObjectDAO.WithArgs(arg.TableArgs).DeleteAsync(entity, cancellationToken).ConfigureAwait(false);
            else
                result = await ObjectDAO.DeleteAsync(entity, cancellationToken).ConfigureAwait(false);
            if (result)
                Notify(l => l.OnDeleted(entity));
            return result;
        }

        #endregion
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
