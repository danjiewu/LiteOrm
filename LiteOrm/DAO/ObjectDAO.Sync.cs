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
        #region CRUD
        /// <summary>
        /// 将实体对象插入到数据库中。
        /// </summary>
        /// <param name="t">要插入的实体对象。</param>
        /// <returns>如果插入成功则返回 true。</returns>
        /// <exception cref="ArgumentNullException">当 <paramref name="t"/> 为 null 时抛出。</exception>
        public virtual bool Insert(T t)
        {
            if (t is null) throw new ArgumentNullException("t");
            using var insertCommand = GetPreparedCommand("Insert", MakeInsertSql, ConfigureInsertCommand, useCache: true);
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
                insertCommand.ExecuteNonQuery();
            }
            else
            {
                string identityParamName = ToParamName(Constants.IdentityParamName);
                DbParameter? param = insertCommand.Parameters.Contains(identityParamName) ? insertCommand.Parameters[identityParamName] : null;
                if (param != null && param.Direction == ParameterDirection.Output)
                {
                    insertCommand.ExecuteNonQuery();
                    IdentityColumn.SetFromDbValue(t, param.Value);
                }
                else
                {
                    IdentityColumn.SetFromDbValue(t, insertCommand.ExecuteScalar());
                }
            }
            return true;
        }


        /// <summary>
        /// 批量插入实体对象到数据库中。
        /// </summary>
        /// <param name="values">要插入的实体对象集合。</param>
        public virtual void BatchInsert(IEnumerable<T> values)
        {
            var provider = SqlBuilder.BulkProvider;
            var insertableColumns = InsertableColumns;
            var daoContext = GetDaoContext();
            if (provider is not null)
            {
                using (var scope = daoContext.AcquireScope())
                {
                    provider.BulkInsert(ToDataTable(values, insertableColumns), daoContext.DbConnection, daoContext.CurrentTransaction!);
                }
            }
            else
            {
                int columnCount = insertableColumns.Length;
                if (columnCount == 0) return;
                int batchSize = daoContext.ParamCountLimit / 10 / columnCount * 10;
                if (batchSize == 0) batchSize = Math.Max(daoContext.ParamCountLimit / columnCount, 1);

                long nextManualId = 0;
                bool idExists = false;
                var batch = new List<T>(batchSize);
                int increasement = IdentityColumn != null ? IdentityColumn.IdentityIncreasement : 0;
                DbCommandProxy? batchCommand = null;
                try
                {
                    foreach (var item in values)
                    {
                        if (!idExists && IdentityColumn is not null && !SqlBuilder.SupportBatchInsertWithIdentity)
                        {
                            Insert(item);
                            nextManualId = Convert.ToInt64(IdentityColumn.GetValue(item)!) + increasement;
                            idExists = true;
                            continue;
                        }

                        batch.Add(item);
                        if (batch.Count == batchSize)
                        {
                            batchCommand ??= GetPreparedCommand("BatchInsert" + batchSize, () => MakeBatchInsertSql(batchSize), useCache: true);
                            SetBatchInsertParameterValues(insertableColumns, batch, batchCommand);

                            if (IdentityColumn is not null && SqlBuilder.SupportBatchInsertWithIdentity)
                            {
                                object res = batchCommand.ExecuteScalar();
                                if (res != null && res != DBNull.Value)
                                {
                                    nextManualId = Convert.ToInt64(res);
                                    idExists = true;
                                }
                            }
                            else
                            {
                                batchCommand.ExecuteNonQuery();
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
                    // 非固定批量大小不使用缓存，直接创建并在使用后释放命令
                    using (DbCommandProxy command = MakeNamedParamCommand(MakeBatchInsertSql(batch.Count)))
                    {
                        SetBatchInsertParameterValues(insertableColumns, batch, command);

                        if (IdentityColumn is not null && SqlBuilder.SupportBatchInsertWithIdentity)
                        {
                            object res = command.ExecuteScalar();
                            if (res != null && res != DBNull.Value)
                            {
                                nextManualId = Convert.ToInt64(res);
                                idExists = true;
                            }
                        }
                        else
                        {
                            command.ExecuteNonQuery();
                        }

                        if (idExists) UpdateBatchIds(batch, ref nextManualId);
                        batch.Clear();
                    }
                }
            }
        }


        /// <summary>
        /// 更新数据库中的实体对象。
        /// </summary>
        /// <param name="t">要更新的实体对象。</param>
        /// <param name="timestamp">时间戳值，用于乐观并发控制。</param>
        /// <returns>如果更新成功则返回 true。</returns>
        /// <exception cref="ArgumentNullException">当 <paramref name="t"/> 为 null 时抛出。</exception>
        public virtual bool Update(T t, object? timestamp = null)
        {
            using var updateCommand = GetPreparedCommand(timestamp == null ? "Update" : "UpdateWithTimestamp", () => MakeUpdateSql(timestamp != null), useCache: !HasConstFilter);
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
                if (TimestampColumn == null) throw new InvalidOperationException("Entity does not have a timestamp column for concurrency control.");
                // 时间戳参数追加在主键参数与固定筛选条件参数之后，始终位于参数列表末尾
                parameters[parameters.Count - 1].Value = TimestampColumn.ToDbValue(timestamp, SqlBuilder);
            }

            return updateCommand.ExecuteNonQuery() > 0;
        }

        /// <summary>
        /// 批量更新实体对象到数据库中。
        /// </summary>
        /// <param name="values">要更新的实体对象集合。</param>
        public virtual void BatchUpdate(IEnumerable<T> values)
        {
            if (values is null) throw new ArgumentNullException(nameof(values));

            ColumnDefinition[] updatableColumns = UpdatableColumns;
            var keyColumns = TableDefinition.Keys.ToArray();
            int paramsPerUpdate = updatableColumns.Length + keyColumns.Length;
            if (paramsPerUpdate == 0) return;

            var daoContext = GetDaoContext();
            int batchSize = daoContext.ParamCountLimit / 10 / paramsPerUpdate * 10;
            if (batchSize == 0) batchSize = Math.Max(daoContext.ParamCountLimit / paramsPerUpdate, 1);
            DbCommandProxy? batchCommand = null;
            var batch = new List<T>(batchSize);
            try
            {
                foreach (var item in values)
                {
                    batch.Add(item);
                    if (batch.Count == batchSize)
                    {
                        batchCommand ??= GetPreparedCommand("BatchUpdate" + batchSize, () => MakeBatchUpdateSql(batchSize), useCache: !HasConstFilter);
                        SetBatchUpdateParameterValues(updatableColumns, keyColumns, batch, batchCommand);
                        batchCommand.ExecuteNonQuery();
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
                // 非固定批量大小不使用缓存，直接创建并在使用后释放命令
                using (DbCommandProxy command = MakeNamedParamCommand(MakeBatchUpdateSql(batch.Count)))
                {
                    SetBatchUpdateParameterValues(updatableColumns, keyColumns, batch, command);
                    command.ExecuteNonQuery();
                }
            }
        }

        /// <summary>
        /// 批量更新或插入实体对象。
        /// 通过分批查询已存在记录进行筛选，再分批执行插入和更新，提高效率。
        /// </summary>
        /// <param name="values">要处理的实体对象集合。</param>
        public virtual void BatchUpdateOrInsert(IEnumerable<T> values)
        {
            if (values is null) throw new ArgumentNullException(nameof(values));

            var list = values.ToList();
            if (list.Count == 0) return;

            var keyColumns = TableDefinition.Keys;
            if (keyColumns.Count == 0)
            {
                BatchInsert(list);
                return;
            }

            var existingIds = new HashSet<List<object>>(new ListEqualityComparer<object>());
            int paramsPerKey = keyColumns.Count;
            int batchSize = GetDaoContext().ParamCountLimit / 10 / paramsPerKey * 10;
            if (batchSize == 0) batchSize = 1;

            var batch = new List<T>(batchSize);
            using var command = GetPreparedCommand("BatchIDExists" + batchSize, () => MakeBatchIDExistsSql(batchSize), useCache: !HasConstFilter);

            foreach (var item in list)
            {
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
                    using (var reader = command.ExecuteReader())
                    {
                        while (reader.Read())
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
                using (DbCommandProxy cmd = MakeNamedParamCommand(MakeBatchIDExistsSql(batch.Count)))
                {
                    for (int i = 0; i < batch.Count; i++)
                    {
                        for (int j = 0; j < keyColumns.Count; j++)
                        {
                            cmd.Parameters[i * paramsPerKey + j].Value = keyColumns[j].GetToDbValue(batch[i]);
                        }
                    }
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            List<object> keyValues = new List<object>();
                            for (int i = 0; i < keyColumns.Count; i++) keyValues.Add(keyColumns[i].FromDbValue(reader[i])!);
                            existingIds.Add(keyValues);
                        }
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

            if (toInsert.Count > 0) BatchInsert(toInsert);
            if (toUpdate.Count > 0) BatchUpdate(toUpdate);
        }

        /// <summary>
        /// 执行更新或插入（Upsert）操作。
        /// 如果记录存在（基于主键/唯一键）则更新，否则执行插入。
        /// </summary>
        /// <param name="t">要处理的实体对象。</param>
        /// <returns>操作结果：<see cref="UpdateOrInsertResult.Inserted"/> 或 <see cref="UpdateOrInsertResult.Updated"/>。</returns>
        public virtual UpdateOrInsertResult UpdateOrInsert(T t)
        {
            if (t is null) throw new ArgumentNullException("t");
            if (Update(t))
            {
                return UpdateOrInsertResult.Updated;
            }
            Insert(t);
            return UpdateOrInsertResult.Inserted;
        }

        /// <summary>
        /// 将对象从数据库删除
        /// </summary>
        /// <param name="t">待删除的对象</param>
        /// <returns>是否成功删除</returns>
        public virtual bool Delete(T t)
        {
            if (t is null) throw new ArgumentNullException("t");
            return DeleteByKeys(GetKeyValues(t));
        }

        /// <summary>
        /// 根据条件删除对象
        /// </summary>
        /// <param name="expr">条件</param>
        /// <returns>删除对象数量</returns>
        public virtual int Delete(LogicExpr? expr)
        {
            var deleteExpr = new DeleteExpr(new TableExpr(ObjectType), expr);
            using var command = MakeExprCommand(deleteExpr);
            return command.ExecuteNonQuery();
        }

        /// <summary>
        /// 根据UpdateExpr更新数据
        /// </summary>
        /// <param name="expr">更新表达式</param>
        /// <returns>更新的记录数</returns>
        public virtual int Update(UpdateExpr expr)
        {
            if (expr is null) throw new ArgumentNullException(nameof(expr));
            expr.Table = new TableExpr(ObjectType) { TableArgs = expr.Table?.TableArgs };
            using var command = MakeExprCommand(expr);
            return command.ExecuteNonQuery();
        }

        /// <summary>
        /// 将指定主键的对象从数据库删除
        /// </summary>
        /// <param name="keys">待删除的对象的主键</param>
        /// <returns>是否成功删除</returns>
        public virtual bool DeleteByKeys(params object[] keys)
        {
            ThrowExceptionIfWrongKeys(keys);
            using var deleteCommand = GetPreparedCommand("Delete", MakeDeleteSql, useCache: !HasConstFilter);
            var parameters = deleteCommand.Parameters;
            var keyColumns = Table.Keys;

            // 参数末尾为固定筛选条件的参数，其值来自元数据，这里只填充主键参数
            for (int i = 0; i < keyColumns.Count; i++)
            {
                parameters[i].Value = keyColumns[i].ToDbValue(keys[i], SqlBuilder);
            }
            return deleteCommand.ExecuteNonQuery() > 0;
        }

        /// <summary>
        /// 批量删除实体对象。
        /// </summary>
        /// <param name="values">要删除的实体对象集合。</param>
        public virtual void BatchDelete(IEnumerable<T> values)
        {
            if (values is null) throw new ArgumentNullException(nameof(values));
            BatchDeleteByKeys(values.Select(GetKeyValues));
        }

        /// <summary>
        /// 批量根据主键删除实体对象。
        /// </summary>
        /// <param name="keys">主键集合。</param>
        public virtual void BatchDeleteByKeys(IEnumerable keys)
        {
            if (keys is null) throw new ArgumentNullException(nameof(keys));

            var keyColumns = TableDefinition.Keys.ToArray();
            int paramsPerDelete = keyColumns.Length;
            if (paramsPerDelete == 0) return;

            var daoContext = GetDaoContext();
            int batchSize = daoContext.ParamCountLimit / 10 / paramsPerDelete * 10;
            if (batchSize == 0) batchSize = Math.Max(daoContext.ParamCountLimit / paramsPerDelete, 1);

            var batch = new List<object[]>(batchSize);
            DbCommandProxy? batchCommand = null;
            try
            {
                foreach (var item in keys)
                {
                    object[] keyValues = NormalizeBatchDeleteKeyValues(item, paramsPerDelete);

                    batch.Add(keyValues);
                    if (batch.Count == batchSize)
                    {
                        batchCommand ??= GetPreparedCommand("BatchDelete" + batchSize, () => MakeBatchDeleteSql(batchSize), useCache: !HasConstFilter);
                        SetBatchDeleteByKeysParameterValues(keyColumns, batch, batchCommand);
                        batchCommand.ExecuteNonQuery();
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
                using var command = MakeNamedParamCommand(MakeBatchDeleteSql(batch.Count));
                SetBatchDeleteByKeysParameterValues(keyColumns, batch, command);
                command.ExecuteNonQuery();
            }
        }

        #endregion
        #region IObjectDAO Members

        bool IObjectDAO.Insert(object o)
        {
            return Insert((T)o);
        }
        void IObjectDAO.BatchInsert(IEnumerable values)
        {
            if (values is IEnumerable<T> typed)
                BatchInsert(typed);
            else
            {
                List<T> list = new List<T>();
                foreach (T entity in values)
                {
                    list.Add((T)entity);
                }
                BatchInsert(list);
            }
        }

        bool IObjectDAO.Update(object o)
        {
            return Update((T)o);
        }

        UpdateOrInsertResult IObjectDAO.UpdateOrInsert(object o)
        {
            return UpdateOrInsert((T)o);
        }

        void IObjectDAO.BatchUpdateOrInsert(IEnumerable values)
        {
            if (values is IEnumerable<T> typed)
                BatchUpdateOrInsert(typed);
            else
            {
                List<T> list = new List<T>();
                foreach (T entity in values)
                {
                    list.Add((T)entity);
                }
                BatchUpdateOrInsert(list);
            }
        }

        void IObjectDAO.BatchUpdate(IEnumerable values)
        {
            if (values is IEnumerable<T> typed)
                BatchUpdate(typed);
            else
            {
                List<T> list = new List<T>();
                foreach (T entity in values)
                {
                    list.Add((T)entity);
                }
                BatchUpdate(list);
            }
        }

        bool IObjectDAO.Delete(object o)
        {
            return Delete((T)o);
        }

        void IObjectDAO.BatchDelete(IEnumerable values)
        {
            if (values is IEnumerable<T> typed)
                BatchDelete(typed);
            else
            {
                List<T> list = new List<T>();
                foreach (object entity in values)
                {
                    list.Add((T)entity);
                }
                BatchDelete(list);
            }
        }

        void IObjectDAO.BatchDeleteByKeys(IEnumerable keys)
        {
            BatchDeleteByKeys(keys);
        }
        #endregion
    }
}
