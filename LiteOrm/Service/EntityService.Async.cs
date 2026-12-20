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
}
