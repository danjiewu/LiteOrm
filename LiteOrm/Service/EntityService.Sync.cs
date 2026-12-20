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
    }
}
