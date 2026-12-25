using LiteOrm.Common;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LiteOrm
{
    public partial class ObjectDAO<T> : DAOBase, IObjectDAO<T>
        where T : notnull
    {
        #region IObjectDAOAsync implementations

        /// <summary>
        /// 异步将实体对象插入到数据库中。
        /// </summary>
        /// <param name="t">要插入的实体对象。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务，如果插入成功则返回 true。</returns>
        public async virtual Task<bool> InsertAsync(T t, CancellationToken cancellationToken = default)
        {
            if (t is null) throw new ArgumentNullException("t");
            using var insertCommand = await GetPreparedCommandAsync("Insert", MakeInsertSql, ConfigureInsertCommand, useCache: true, cancellationToken: cancellationToken).ConfigureAwait(false);
            var columns = InsertableColumns;
            int count = columns.Length;
            var parameters = insertCommand.Parameters;

            for (int i = 0; i < count; i++)
            {
                var column = columns[i];
                parameters[i].Value = column.GetToDbValue(t);
            }

            if (IdentityColumn is null)
            {
                await insertCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                string identityParamName = ToParamName(Constants.IdentityParamName);
                DbParameter? param = insertCommand.Parameters.Contains(identityParamName) ? insertCommand.Parameters[identityParamName] : null;
                if (param is not null && param.Direction == ParameterDirection.Output)
                {
                    await insertCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    IdentityColumn.SetFromDbValue(t, param.Value);
                }
                else
                {
                    IdentityColumn.SetFromDbValue(t, await insertCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
                }
            }

            return true;
        }

        private void ConfigureInsertCommand(DbCommandProxy command)
        {
            if (IdentityColumn is not null && SqlBuilder.ReturnIdentityByParam)
            {
                DbParameter param = command.CreateParameter();
                param.Direction = ParameterDirection.Output;
                var dbType = IdentityColumn.GetDbValueType(SqlBuilder);
                param.Size = IdentityColumn.Length > 0 ? IdentityColumn.Length : SqlBuilder.GetDefaultLength(dbType);
                param.DbType = SqlBuilder.ToDbType(dbType);
                param.ParameterName = ToParamName(Constants.IdentityParamName);
                command.Parameters.Add(param);
            }
        }


        /// <summary>   
        /// 异步批量插入实体对象到数据库中。
        /// </summary>
        /// <param name="values">要插入的实体对象集合。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务。</returns>
        public async virtual Task BatchInsertAsync(IEnumerable<T> values, CancellationToken cancellationToken = default)
        {
            var provider = SqlBuilder.BulkProvider;
            var insertableColumns = InsertableColumns;
            var daoContext = await GetDaoContextAsync(cancellationToken).ConfigureAwait(false);
            if (provider is not null)
            {
                using (var scope = await daoContext.AcquireScopeAsync(cancellationToken).ConfigureAwait(false))
                {
                    await provider.BulkInsertAsync(ToDataTable(values, insertableColumns), daoContext.DbConnection, daoContext.CurrentTransaction!, cancellationToken).ConfigureAwait(false);
                }
            }
            else
            {
                int columnCount = insertableColumns.Length;
                if (columnCount == 0) return;
                int batchSize = daoContext.ParamCountLimit / 10 / columnCount * 10;
                if (batchSize == 0) batchSize = 1;

                long nextManualId = 0;
                bool idExists = false;
                var batch = new List<T>(batchSize);
                DbCommandProxy? batchCommand = null;
                try
                {
                    foreach (var item in values)
                    {
                        if (!idExists && IdentityColumn is not null && !SqlBuilder.SupportBatchInsertWithIdentity)
                        {
                            var res = await InsertAsync(item, cancellationToken).ConfigureAwait(false);
                            if (res)
                            {
                                nextManualId = Convert.ToInt64(IdentityColumn.GetValue(item)!) + 1;
                                idExists = true;
                            }
                            continue;
                        }

                        batch.Add(item);
                        if (batch.Count == batchSize)
                        {
                            batchCommand ??= await GetPreparedCommandAsync("BatchInsert" + batchSize, () => MakeBatchInsertSql(batchSize), useCache: true, cancellationToken: cancellationToken).ConfigureAwait(false);
                            SetBatchInsertParameterValues(insertableColumns, batch, batchCommand);

                            if (IdentityColumn is not null && SqlBuilder.SupportBatchInsertWithIdentity)
                            {
                                object? res = await batchCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                                if (res != null && res != DBNull.Value)
                                {
                                    nextManualId = Convert.ToInt64(res);
                                    idExists = true;
                                }
                            }
                            else
                            {
                                await batchCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                            }
                            if (idExists) UpdateBatchIds(batch, ref nextManualId);
                            batch.Clear();
                        }
                    }
                }
                finally
                {
                    batchCommand?.Dispose();
                }
                if (batch.Count > 0)
                {
                    // 非固定批量大小不使用 GetPreparedCommand 缓存，直接创建命令
                    using DbCommandProxy command = await MakeNamedParamCommandAsync(MakeBatchInsertSql(batch.Count), cancellationToken).ConfigureAwait(false);
                    SetBatchInsertParameterValues(insertableColumns, batch, command);
                    if (IdentityColumn is not null && SqlBuilder.SupportBatchInsertWithIdentity)
                    {
                        object? res = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                        if (res != null && res != DBNull.Value)
                        {
                            nextManualId = Convert.ToInt64(res);
                            idExists = true;
                        }
                    }
                    else
                    {
                        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    }
                    if (idExists) UpdateBatchIds(batch, ref nextManualId);
                    batch.Clear();
                }
            }
        }


        /// <summary>
        /// 异步更新数据库中的实体对象。
        /// </summary>
        /// <param name="t">要更新的实体对象。</param>
        /// <param name="timestamp">时间戳值，用于乐观并发控制。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务，如果更新成功则返回 true。</returns>
        public async virtual Task<bool> UpdateAsync(T t, object? timestamp = null, CancellationToken cancellationToken = default)
        {
            using var updateCommand = await GetPreparedCommandAsync(timestamp == null ? "Update" : "UpdateWithTimestamp", () => MakeUpdateSql(timestamp != null), useCache: !HasConstFilter, cancellationToken: cancellationToken).ConfigureAwait(false);
            var updatableColumns = UpdatableColumns;
            var keys = TableDefinition.Keys;
            int updatableCount = updatableColumns.Length;
            int keyCount = keys.Count;
            var parameters = updateCommand.Parameters;
            int paramIndex = 0;

            for (int i = 0; i < updatableCount; i++)
            {
                var column = updatableColumns[i];
                parameters[paramIndex++].Value = column.GetToDbValue(t);
            }

            for (int i = 0; i < keyCount; i++)
            {
                var key = keys[i];
                parameters[paramIndex++].Value = key.GetToDbValue(t);
            }

            if (timestamp != null)
            {
                var timestampCol = TableDefinition.Columns.First(c => c.IsTimestamp);
                // 时间戳参数追加在主键参数与固定筛选条件参数之后，始终位于参数列表末尾
                parameters[parameters.Count - 1].Value = timestampCol.ToDbValue(timestamp, SqlBuilder);
            }
            return await updateCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
        }

        /// <summary>
        /// 异步批量更新实体对象到数据库中。
        /// </summary>
        /// <param name="values">要更新的实体对象集合。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务。</returns>
        public async virtual Task BatchUpdateAsync(IEnumerable<T> values, CancellationToken cancellationToken = default)
        {
            if (values is null) throw new ArgumentNullException(nameof(values));

            ColumnDefinition[] updatableColumns = UpdatableColumns;
            if (updatableColumns.Length == 0) return;
            var keyColumns = TableDefinition.Keys.ToArray();
            int paramsPerUpdate = updatableColumns.Length + keyColumns.Length;

            var daoContext = await GetDaoContextAsync(cancellationToken).ConfigureAwait(false);
            int batchSize = daoContext.ParamCountLimit / 10 / paramsPerUpdate * 10;
            if (batchSize == 0) batchSize = 1;

            var batch = new List<T>(batchSize);
            DbCommandProxy? batchCommand = null;
            try
            {
                foreach (var t in values)
                {
                    batch.Add(t);
                    if (batch.Count == batchSize)
                    {
                        batchCommand ??= await GetPreparedCommandAsync("BatchUpdate" + batchSize, () => MakeBatchUpdateSql(batchSize), useCache: !HasConstFilter, cancellationToken: cancellationToken).ConfigureAwait(false);
                        SetBatchUpdateParameterValues(updatableColumns, keyColumns, batch, batchCommand);
                        await batchCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                        batch.Clear();
                    }
                }
            }
            finally
            {
                batchCommand?.Dispose();
            }
            if (batch.Count > 0)
            {
                // 非固定批量大小不使用 GetPreparedCommandAsync 缓存，直接创建命令
                using DbCommandProxy command = await MakeNamedParamCommandAsync(MakeBatchUpdateSql(batch.Count), cancellationToken).ConfigureAwait(false);
                SetBatchUpdateParameterValues(updatableColumns, keyColumns, batch, command);
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// 异步批量更新或插入实体对象。
        /// 通过分批查询已存在记录进行筛选，再分批执行插入和更新，提高效率。
        /// </summary>
        /// <param name="values">要处理的实体集。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        public async virtual Task BatchUpdateOrInsertAsync(IEnumerable<T> values, CancellationToken cancellationToken = default)
        {
            if (values is null) throw new ArgumentNullException(nameof(values));

            var list = values.ToList();
            if (list.Count == 0) return;

            var keyColumns = TableDefinition.Keys;
            if (keyColumns.Count == 0)
            {
                await BatchInsertAsync(list, cancellationToken).ConfigureAwait(false);
                return;
            }

            var existingIds = new HashSet<List<object>>(new ListEqualityComparer<object>());
            int paramsPerKey = keyColumns.Count;
            int batchSize = (await GetDaoContextAsync(cancellationToken).ConfigureAwait(false)).ParamCountLimit / 10 / paramsPerKey * 10;
            if (batchSize == 0) batchSize = 1;

            var batch = new List<T>(batchSize);
            using var command = await GetPreparedCommandAsync("BatchIDExists" + batchSize, () => MakeBatchIDExistsSql(batchSize), useCache: !HasConstFilter, cancellationToken: cancellationToken).ConfigureAwait(false);

            foreach (var item in list)
            {
                cancellationToken.ThrowIfCancellationRequested();
                bool validId = true;
                for (int j = 0; j < keyColumns.Count; j++)
                {
                    if (keyColumns[j].GetValue(item) == null || keyColumns[j].GetValue(item) == DBNull.Value)
                    {
                        validId = false;
                        break;
                    }
                }

                if (!validId) continue;

                for (int j = 0; j < keyColumns.Count; j++)
                {
                    command.Parameters[batch.Count * paramsPerKey + j].Value = keyColumns[j].GetToDbValue(item);
                }

                batch.Add(item);
                if (batch.Count == batchSize)
                {
                    using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                    {
                        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        {
                            List<object> keyValues = new List<object>();
                            for (int i = 0; i < keyColumns.Count; i++) keyValues.Add(keyColumns[i].FromDbValue(reader[i])!);
                            existingIds.Add(keyValues);
                        }
                    }
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                // 非固定批量大小不使用 GetPreparedCommandAsync 缓存，直接创建命令
                using DbCommandProxy cmd = await MakeNamedParamCommandAsync(MakeBatchIDExistsSql(batch.Count), cancellationToken).ConfigureAwait(false);
                for (int i = 0; i < batch.Count; i++)
                {
                    for (int j = 0; j < keyColumns.Count; j++)
                    {
                        cmd.Parameters[i * paramsPerKey + j].Value = keyColumns[j].GetToDbValue(batch[i]);
                    }
                }
                using (var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        List<object> keyValues = new List<object>();
                        for (int i = 0; i < keyColumns.Count; i++) keyValues.Add(keyColumns[i].FromDbValue(reader[i])!);
                        existingIds.Add(keyValues);
                    }
                }
            }

            var toUpdate = new List<T>();
            var toInsert = new List<T>();

            foreach (var item in list)
            {
                List<object> keyValues = new List<object>();
                bool validId = true;
                for (int i = 0; i < keyColumns.Count; i++)
                {
                    var val = keyColumns[i].GetValue(item);
                    if (val == null || val == DBNull.Value)
                    {
                        validId = false;
                        break;
                    }
                    keyValues.Add(val);
                }

                if (validId && existingIds.Contains(keyValues))
                    toUpdate.Add(item);
                else
                    toInsert.Add(item);
            }

            if (toInsert.Count > 0) await BatchInsertAsync(toInsert, cancellationToken).ConfigureAwait(false);
            if (toUpdate.Count > 0) await BatchUpdateAsync(toUpdate, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 异步执行更新或插入（Upsert）操作。
        /// </summary>
        /// <param name="t">要处理的实体对象。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务，结果为操作结果类型。</returns>
        public async virtual Task<UpdateOrInsertResult> UpdateOrInsertAsync(T t, CancellationToken cancellationToken = default)
        {
            if (t is null) throw new ArgumentNullException("t");
            if (await UpdateAsync(t, null, cancellationToken).ConfigureAwait(false))
            {
                return UpdateOrInsertResult.Updated;
            }
            await InsertAsync(t, cancellationToken).ConfigureAwait(false);
            return UpdateOrInsertResult.Inserted;
        }


        /// <summary>
        /// 将对象 from 数据库删除
        /// </summary>
        /// <param name="t">待删除的对象</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>表示异步操作的任务，如果删除成功则返回 true。</returns>
        public async virtual Task<bool> DeleteAsync(T t, CancellationToken cancellationToken = default)
        {
            if (t is null) throw new ArgumentNullException("t");
            return await DeleteByKeysAsync(GetKeyValues(t), cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 异步将指定主键的对象从数据库删除。
        /// </summary>
        /// <param name="keys">待删除的对象的主键。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务，如果删除成功则返回 true。</returns>
        public async virtual Task<bool> DeleteByKeysAsync(object[] keys, CancellationToken cancellationToken = default)
        {
            ThrowExceptionIfWrongKeys(keys);
            using var deleteCommand = await GetPreparedCommandAsync("Delete", MakeDeleteSql, useCache: !HasConstFilter, cancellationToken: cancellationToken).ConfigureAwait(false);
            var parameters = deleteCommand.Parameters;
            var keyColumns = Table.Keys;

            // 参数末尾为固定筛选条件的参数，其值来自元数据，这里只填充主键参数
            for (int i = 0; i < keyColumns.Count; i++)
            {
                parameters[i].Value = keyColumns[i].ToDbValue(keys[i], SqlBuilder);
            }
            return await deleteCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
        }


        /// <summary>
        /// 异步根据条件删除对象。
        /// </summary>
        /// <param name="expr">条件。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>表示异步操作的任务，返回删除对象数量。</returns>
        public async virtual Task<int> DeleteAsync(LogicExpr? expr, CancellationToken cancellationToken = default)
        {
            var deleteExpr = new DeleteExpr(new TableExpr(ObjectType), expr);
            using var command = await MakeExprCommandAsync(deleteExpr, false, cancellationToken).ConfigureAwait(false);
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 异步根据UpdateExpr更新数据
        /// </summary>
        /// <param name="expr">更新表达式</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>表示异步操作的任务，任务结果包含更新的记录数</returns>
        public async virtual Task<int> UpdateAsync(UpdateExpr expr, CancellationToken cancellationToken = default)
        {
            if (expr is null) throw new ArgumentNullException(nameof(expr));
            expr.Table = new TableExpr(ObjectType) { TableArgs = expr.Table?.TableArgs };
            using var command = await MakeExprCommandAsync(expr, false, cancellationToken).ConfigureAwait(false);
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 异步批量删除实体对象。
        /// </summary>
        /// <param name="values">要删除的实体对象集合。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        public async virtual Task BatchDeleteAsync(IEnumerable<T> values, CancellationToken cancellationToken = default)
        {
            if (values is null) throw new ArgumentNullException(nameof(values));
            await BatchDeleteByKeysAsync(values.Select(GetKeyValues), cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 异步批量根据主键删除实体对象。
        /// </summary>
        /// <param name="keys">主键集合。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        public async virtual Task BatchDeleteByKeysAsync(IEnumerable keys, CancellationToken cancellationToken = default)
        {
            if (keys is null) throw new ArgumentNullException(nameof(keys));

            var keyColumns = TableDefinition.Keys.ToArray();
            int paramsPerDelete = keyColumns.Length;
            if (paramsPerDelete == 0) return;

            var daoContext = await GetDaoContextAsync(cancellationToken).ConfigureAwait(false);
            int batchSize = daoContext.ParamCountLimit / 10 / paramsPerDelete * 10;
            if (batchSize == 0) batchSize = Math.Max(daoContext.ParamCountLimit / paramsPerDelete, 1);

            var batch = new List<object[]>(batchSize);
            DbCommandProxy? batchCommand = null;
            try
            {
                foreach (var item in keys)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    object[] keyValues = NormalizeBatchDeleteKeyValues(item, paramsPerDelete);

                    batch.Add(keyValues);
                    if (batch.Count == batchSize)
                    {
                        batchCommand ??= await GetPreparedCommandAsync("BatchDelete" + batchSize, () => MakeBatchDeleteSql(batchSize), useCache: !HasConstFilter, cancellationToken: cancellationToken).ConfigureAwait(false);
                        SetBatchDeleteByKeysParameterValues(keyColumns, batch, batchCommand);
                        await batchCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                        batch.Clear();
                    }
                }
            }
            finally
            {
                batchCommand?.Dispose();
            }
            if (batch.Count > 0)
            {
                // 非固定批量大小不使用 GetPreparedCommandAsync 缓存，直接创建命令
                using DbCommandProxy command = await MakeNamedParamCommandAsync(MakeBatchDeleteSql(batch.Count), cancellationToken).ConfigureAwait(false);
                SetBatchDeleteByKeysParameterValues(keyColumns, batch, command);
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        private static object[] NormalizeBatchDeleteKeyValues(object item, int paramsPerDelete)
        {
            if (paramsPerDelete == 1 && item is not object[])
            {
                return [item];
            }

            object[]? keyValues = item as object[];
            if (keyValues == null || keyValues.Length != paramsPerDelete)
                throw new ArgumentException($"Composite key requires object[{paramsPerDelete}]");
            return keyValues;
        }

        #endregion
        #region IObjectDAOAsync implementations

        async Task<bool> IObjectDAOAsync.InsertAsync(object o, CancellationToken cancellationToken)
        {
            return await InsertAsync((T)o, cancellationToken).ConfigureAwait(false);
        }

        async Task IObjectDAOAsync.BatchInsertAsync(IEnumerable values, CancellationToken cancellationToken)
        {
            if (values is IEnumerable<T> typed)
                await BatchInsertAsync(typed, cancellationToken).ConfigureAwait(false);
            else
            {
                List<T> list = new List<T>();
                foreach (T entity in values)
                {
                    list.Add((T)entity);
                }
                await BatchInsertAsync(list, cancellationToken).ConfigureAwait(false);
            }
        }

        async Task<bool> IObjectDAOAsync.UpdateAsync(object o, CancellationToken cancellationToken)
        {
            return await UpdateAsync((T)o, null, cancellationToken).ConfigureAwait(false);
        }

        async Task<UpdateOrInsertResult> IObjectDAOAsync.UpdateOrInsertAsync(object o, CancellationToken cancellationToken)
        {
            return await UpdateOrInsertAsync((T)o, cancellationToken).ConfigureAwait(false);
        }

        async Task IObjectDAOAsync.BatchUpdateAsync(IEnumerable values, CancellationToken cancellationToken)
        {
            if (values is IEnumerable<T> typed)
                await BatchUpdateAsync(typed, cancellationToken).ConfigureAwait(false);
            else
            {
                List<T> list = new List<T>();
                foreach (T entity in values)
                {
                    list.Add((T)entity);
                }
                await BatchUpdateAsync(list, cancellationToken).ConfigureAwait(false);
            }
        }

        async Task IObjectDAOAsync.BatchUpdateOrInsertAsync(IEnumerable values, CancellationToken cancellationToken)
        {
            if (values is IEnumerable<T> typed)
                await BatchUpdateOrInsertAsync(typed, cancellationToken).ConfigureAwait(false);
            else
            {
                List<T> list = new List<T>();
                foreach (T entity in values)
                {
                    list.Add((T)entity);
                }
                await BatchUpdateOrInsertAsync(list, cancellationToken).ConfigureAwait(false);
            }
        }

        async Task<bool> IObjectDAOAsync.DeleteAsync(object o, CancellationToken cancellationToken)
        {
            return await DeleteAsync((T)o, cancellationToken).ConfigureAwait(false);
        }

        async Task IObjectDAOAsync.BatchDeleteAsync(IEnumerable values, CancellationToken cancellationToken)
        {
            if (values is IEnumerable<T> typed)
                await BatchDeleteAsync(typed, cancellationToken).ConfigureAwait(false);
            else
            {
                List<T> list = new List<T>();
                foreach (object entity in values)
                {
                    list.Add((T)entity);
                }
                await BatchDeleteAsync(list, cancellationToken).ConfigureAwait(false);
            }
        }

        async Task IObjectDAOAsync.BatchDeleteByKeysAsync(IEnumerable keys, CancellationToken cancellationToken)
        {
            await BatchDeleteByKeysAsync(keys, cancellationToken).ConfigureAwait(false);
        }

        async Task<bool> IObjectDAOAsync.DeleteByKeysAsync(object[] keys, CancellationToken cancellationToken)
        {
            return await DeleteByKeysAsync(keys, cancellationToken).ConfigureAwait(false);
        }

        async Task<int> IObjectDAOAsync.DeleteAsync(LogicExpr expr, CancellationToken cancellationToken)
        {
            return await DeleteAsync(expr, cancellationToken).ConfigureAwait(false);
        }

        #endregion
    }
}
