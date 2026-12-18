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
    /// <summary>
    /// 实体类数据访问对象实现 - 负责增删改等操作
    /// </summary>
    /// <typeparam name="T">实体类型</typeparam>
    /// <remarks>
    /// ObjectDAO&lt;T&gt; 是 IObjectDAO&lt;T&gt; 接口的实现，提供针对特定实体类型的数据访问操作。
    /// 
    /// 主要功能包括：
    /// 1. 插入操作 - 向数据库插入新的实体记录
    /// 2. 更新操作 - 更新现有的实体记录
    /// 3. 删除操作 - 删除指定的实体记录
    /// 4. 批量操作 - 支持批量插入、更新、删除等操作
    /// 5. 事务支持 - 支持事务处理以确保数据一致性
    /// 
    /// 该类继承自 DAOBase，使用泛型参数 T 来指定具体的实体类型，
    /// 提供强类型的数据访问接口。
    /// </remarks>
    [AutoRegister(Lifetime = Lifetime.Scoped)]
    public class ObjectDAO<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] T> : DAOBase, IObjectDAO<T>
        where T : notnull
    {
        /// <summary>
        /// 初始化 <see cref="ObjectDAO{T}"/> 类的新实例。
        /// </summary>
        /// <param name="sessionManager">会话管理器，由依赖注入容器自动解析。</param>
        public ObjectDAO(SessionManager sessionManager)
            : base(sessionManager)
        {
        }

        /// <summary>
        /// 实体对象类型
        /// </summary>
        public override Type ObjectType
        {
            [return: DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
            get { return typeof(T); }
        }
        /// <summary>
        /// 获取实体对应的数据库表元数据。
        /// </summary>
        public override SqlTable Table
        {
            get { return TableInfoProvider.GetTableDefinition(ObjectType)!; }
        }

        /// <summary>
        /// 使用指定的参数创建新的DAO实例
        /// </summary>
        /// <param name="args">表名参数</param>
        /// <returns>新的DAO实例</returns>
        public ObjectDAO<T> WithArgs(params string[]? args)
        {
            ObjectDAO<T> newDAO = (MemberwiseClone() as ObjectDAO<T>)!;
            newDAO.TableArgs = args;
            return newDAO;
        }



        /// <summary>
        /// 获取可插入的列定义数组，排除自增列和不可插入的列。
        /// </summary>
        protected ColumnDefinition[] InsertableColumns => TableDefinition.InsertableColumns;

        /// <summary>
        /// 获取可更新的列定义数组，排除主键列和不可更新的列。
        /// </summary>
        protected ColumnDefinition[] UpdatableColumns => TableDefinition.UpdatableColumns;

        /// <summary>
        /// 识别列
        /// </summary>
        protected ColumnDefinition IdentityColumn => TableDefinition.IdentityColumn!;

        /// <summary>
        /// 时间戳列（用于乐观并发控制）
        /// </summary>
        protected ColumnDefinition TimestampColumn => TableDefinition.TimestampColumn!;

        /// <summary>
        /// 获取或设置用于生成 SQL 的上下文。
        /// </summary>

        public override SqlBuildContext CreateSqlBuildContext(bool initTable = false)
        {
            var context = base.CreateSqlBuildContext(initTable);
            context.SingleTable = true;
            return context;
        }

        #region 预构建Command
        /// <summary>
        /// 实体插入命令
        /// </summary>
        protected virtual PreparedSql MakeInsertSql()
        {
            Span<char> colBuf = stackalloc char[256];
            Span<char> valBuf = stackalloc char[256];
            var strColumns = new ValueStringBuilder(colBuf);
            var strValues = new ValueStringBuilder(valBuf);
            var paramValues = new List<Param>();

            ColumnDefinition[] columns = InsertableColumns;
            int count = columns.Length;
            for (int i = 0; i < count; i++)
            {
                ColumnDefinition column = columns[i];
                if (i > 0)
                {
                    strColumns.Append(",");
                    strValues.Append(",");
                }

                strColumns.Append(ToSqlName(column.Name!));
                strValues.Append(ToSqlParam(i.ToString()));
                paramValues.Add(new Param(i.ToString(), null, column.GetDbValueType(SqlBuilder)));
            }

            string sql = IdentityColumn is null ?
                $"INSERT INTO {ToSqlName(FactTableName)} ({strColumns.ToString()}) \nVALUES ({strValues.ToString()})"
                : SqlBuilder.BuildIdentityInsertSql(IdentityColumn, FactTableName, strColumns.ToString(), strValues.ToString());

            strColumns.Dispose();
            strValues.Dispose();
            return new PreparedSql(sql, paramValues);
        }

        /// <summary>
        /// 构建实体更新命令。
        /// </summary>
        /// <returns>返回更新命令实例。</returns>
        protected virtual PreparedSql MakeUpdateSql(bool withTimestamp)
        {
            Span<char> colBuf = stackalloc char[512];
            var strColumns = new ValueStringBuilder(colBuf);
            var context = CreateSqlBuildContext(true);
            var paramValues = context.OutputParams;
            ColumnDefinition[] columns = UpdatableColumns;
            int count = columns.Length;
            for (int i = 0; i < count; i++)
            {
                ColumnDefinition column = columns[i];
                var paramName = paramValues.Count.ToString();
                if (i > 0) strColumns.Append(",");
                strColumns.Append(ToSqlName(column.Name!));
                strColumns.Append(" = ");
                strColumns.Append(ToSqlParam(paramName));
                paramValues.Add(new Param(paramName, null, column.GetDbValueType(SqlBuilder)));
            }

            // 构建 WHERE 子句
            string where = MakeKeyCondition(paramValues);

            // 处理时间戳条件
            if (withTimestamp)
            {
                if (TimestampColumn == null) throw new InvalidOperationException("Entity does not have a timestamp column for concurrency control.");
                var paramName = paramValues.Count.ToString();
                paramValues.Add(new Param(paramName, null, TimestampColumn.GetDbValueType(SqlBuilder)));
                where += $" AND {ToColumnSql(TimestampColumn)} = {ToSqlParam(paramName)}";
            }

            where = AppendConstFilter(where, context);

            string sql = $"{ExprSqlConverter.BuildCteSql(context)}UPDATE {ToSqlName(FactTableName)} SET {strColumns.ToString()} \nWHERE {where}";
            strColumns.Dispose();
            return new PreparedSql(sql, paramValues);
        }

        /// <summary>
        /// 构建实体删除命令。
        /// </summary>
        /// <returns>返回删除命令实例。</returns>
        protected virtual PreparedSql MakeDeleteSql()
        {
            // 构建 WHERE 子句，固定筛选条件参与限定删除范围
            SqlBuildContext context = CreateSqlBuildContext(true);
            var paramValues = context.OutputParams;
            string where = AppendConstFilter(MakeKeyCondition(paramValues), context);

            string sql = $"{ExprSqlConverter.BuildCteSql(context)}DELETE FROM {ToSqlName(FactTableName)} \nWHERE {where}";
            return new PreparedSql(sql, paramValues);
        }

        /// <summary>
        /// 创建一次性批量插入实体集合的Command
        /// </summary>
        /// <param name="batchSize">要插入的实体集合数量</param>
        /// <remarks>一次性批量插入不支持返回自增列</remarks>
        protected virtual PreparedSql MakeBatchInsertSql(int batchSize)
        {
            Span<char> colBuf = stackalloc char[512];
            var strColumns = new ValueStringBuilder(colBuf);
            List<string> valuesList = new List<string>(batchSize);
            var paramValues = new List<Param>();
            ColumnDefinition[] insertColumns = InsertableColumns;
            int columnCount = insertColumns.Length;

            for (int j = 0; j < columnCount; j++)
            {
                if (j > 0) strColumns.Append(",");
                strColumns.Append(ToSqlName(insertColumns[j].Name!));
            }

            int paramIndex = 0;
            for (int i = 0; i < batchSize; i++)
            {
                var strValuesRepeat = ValueStringBuilder.Create(128);
                for (int j = 0; j < columnCount; j++)
                {
                    if (strValuesRepeat.Length != 0) strValuesRepeat.Append(",");

                    string idxStr = paramIndex.ToString();
                    strValuesRepeat.Append(ToSqlParam(idxStr));
                    paramValues.Add(new Param(idxStr, null, insertColumns[j].GetDbValueType(SqlBuilder)));
                    paramIndex++;
                }
                valuesList.Add($"({strValuesRepeat.ToString()})");
                strValuesRepeat.Dispose();
            }

            string columnsStr = strColumns.ToString();
            string sql = IdentityColumn is not null
                ? SqlBuilder.BuildBatchIdentityInsertSql(IdentityColumn, FactTableName, columnsStr, valuesList)
                : SqlBuilder.BuildBatchInsertSql(FactTableName, columnsStr, valuesList);

            strColumns.Dispose();
            return new PreparedSql(sql, paramValues);
        }

        /// <summary>
        /// 创建批量更新命令。
        /// </summary>
        protected virtual PreparedSql MakeBatchUpdateSql(int batchSize)
        {
            ColumnDefinition[] updatableColumns = UpdatableColumns;
            var keyColumns = TableDefinition.Keys.ToArray();
            SqlBuildContext context = CreateSqlBuildContext(true);
            // 批量更新语句给目标表起了别名（见 BatchTargetTableAlias），固定筛选条件须按该别名限定；基础方言没有别名，保持不限定
            context.DefaultTableAliasName = SqlBuilder.BatchTargetTableAlias;
            context.SingleTable = SqlBuilder.BatchTargetTableAlias is null;
            var paramValues = context.OutputParams;

            int paramCount = 0;
            for (int b = 0; b < batchSize; b++)
            {
                foreach (var col in updatableColumns)
                {
                    paramValues.Add(new Param(paramCount.ToString(), null, col.GetDbValueType(SqlBuilder)));
                    paramCount++;
                }
                foreach (var key in keyColumns)
                {
                    paramValues.Add(new Param(paramCount.ToString(), null, key.GetDbValueType(SqlBuilder)));
                    paramCount++;
                }
            }

            string? constFilter = MakeConstFilterCondition(context);
            string sql = $"{ExprSqlConverter.BuildCteSql(context)}{SqlBuilder.BuildBatchUpdateSql(FactTableName, updatableColumns, keyColumns, batchSize, constFilter)}";

            return new PreparedSql(sql, paramValues);
        }

        /// <summary>
        /// 创建批量ID查询命令。
        /// </summary>
        protected virtual PreparedSql MakeBatchIDExistsSql(int batchSize)
        {
            var keyColumns = TableDefinition.Keys;
            SqlBuildContext context = CreateSqlBuildContext(true);
            var paramValues = context.OutputParams;

            int paramCount = 0;
            for (int b = 0; b < batchSize; b++)
            {
                foreach (var key in keyColumns)
                {
                    paramValues.Add(new Param(paramCount.ToString(), null, key.GetDbValueType(SqlBuilder)));
                    paramCount++;
                }
            }          
            string? constFilter = MakeConstFilterCondition(context);
            string sql = $"{ExprSqlConverter.BuildCteSql(context)}{SqlBuilder.BuildBatchIDExistsSql(FactTableName, keyColumns, batchSize, constFilter)}";
            return new PreparedSql(sql, paramValues);
        }

        /// <summary>
        /// 创建批量删除命令。
        /// </summary>
        protected virtual PreparedSql MakeBatchDeleteSql(int batchSize)
        {
            ColumnDefinition[] keyColumns = TableDefinition.Keys.ToArray();
            SqlBuildContext context = CreateSqlBuildContext(true);
            var paramValues = context.OutputParams; 

            int paramCount = 0;
            for (int b = 0; b < batchSize; b++)
            {
                foreach (var key in keyColumns)
                {
                    paramValues.Add(new Param(paramCount.ToString(), null, key.GetDbValueType(SqlBuilder)));
                    paramCount++;
                }
            }
            string? constFilter = MakeConstFilterCondition(context);
            string sql = $"{ExprSqlConverter.BuildCteSql(context)}{SqlBuilder.BuildBatchDeleteSql(FactTableName, keyColumns, batchSize, constFilter)}";
            return new PreparedSql(sql, paramValues);
        }

        #endregion

        #region Helpers

        private void SetBatchInsertParameterValues(ColumnDefinition[] insertableColumns, List<T> batch, DbCommandProxy command)
        {
            int paramIndex = 0;
            var parameters = command.Parameters;
            int columnCount = insertableColumns.Length;
            int batchCount = batch.Count;

            for (int i = 0; i < batchCount; i++)
            {
                T item = batch[i];
                for (int j = 0; j < columnCount; j++)
                {
                    ColumnDefinition column = insertableColumns[j];
                    var param = parameters[paramIndex++];
                    param.Value = column.GetToDbValue(item);
                }
            }
        }

        /// <summary>
        /// 更新批量操作中的实体 ID。
        /// </summary>
        protected virtual void UpdateBatchIds(List<T> batch, ref long firstId)
        {
            int count = batch.Count;
            for (int i = 0; i < count; i++)
            {
                IdentityColumn.SetFromDbValue(batch[i], firstId);
                firstId += IdentityColumn.IdentityIncreasement;
            }
        }

        /// <summary>
        /// 将对象集合转换为 DataTable。
        /// </summary>
        /// <param name="values">包含要转换的数据的对象集合。</param>
        /// <param name="columns">要在 DataTable 中创建的列定义集合。</param>
        /// <returns>返回填充了集合数据的 DataTable 实例。</returns>
        [UnconditionalSuppressMessage("Trimming", "IL2072",
            Justification = "PropertyType.GetUnderlyingType only inspects Nullable<T> metadata; column types are preserved via [Table] metadata and the source generator.")]
        protected DataTable ToDataTable(IEnumerable<T> values, ColumnDefinition[] columns)
        {
            DataTable dt = new DataTable(FactTableName);
            int columnCount = columns.Length;
            for (int i = 0; i < columnCount; i++)
            {
                dt.Columns.Add(new DataColumn(columns[i].Name, columns[i].PropertyType.GetUnderlyingType()));
            }
            dt.BeginInit();
            foreach (T t in values)
            {
                DataRow dr = dt.NewRow();
                for (int i = 0; i < columnCount; i++)
                {
                    ColumnDefinition column = columns[i];
                    dr[column.Name!] = column.GetToDbValue(t) ?? DBNull.Value;
                }
                dt.Rows.Add(dr);
            }
            dt.EndInit();
            return dt;
        }

        private void SetBatchUpdateParameterValues(ColumnDefinition[] updatableColumns, ColumnDefinition[] keyColumns, List<T> batch, DbCommandProxy command)
        {
            int paramIndex = 0;
            var parameters = command.Parameters;
            int updatableCount = updatableColumns.Length;
            int keyCount = keyColumns.Length;
            int batchCount = batch.Count;

            for (int i = 0; i < batchCount; i++)
            {
                T item = batch[i];
                for (int j = 0; j < updatableCount; j++)
                {
                    ColumnDefinition column = updatableColumns[j];
                    parameters[paramIndex++].Value = column.GetToDbValue(item);
                }
                for (int j = 0; j < keyCount; j++)
                {
                    ColumnDefinition key = keyColumns[j];
                    parameters[paramIndex++].Value = key.GetToDbValue(item);
                }
            }
        }

        private void SetBatchDeleteParameterValues(ColumnDefinition[] keyColumns, List<T> batch, DbCommandProxy command)
        {
            int paramIndex = 0;
            var parameters = command.Parameters;
            int keyCount = keyColumns.Length;
            int batchCount = batch.Count;

            for (int i = 0; i < batchCount; i++)
            {
                T item = batch[i];
                for (int j = 0; j < keyCount; j++)
                {
                    ColumnDefinition key = keyColumns[j];
                    parameters[paramIndex++].Value = key.GetToDbValue(item);
                }
            }
        }

        private void SetBatchDeleteByKeysParameterValues(ColumnDefinition[] keyColumns, List<object[]> batch, DbCommandProxy command)
        {
            int paramIndex = 0;
            var parameters = command.Parameters;
            int keyCount = keyColumns.Length;
            int batchCount = batch.Count;

            for (int i = 0; i < batchCount; i++)
            {
                object[] keys = batch[i];
                for (int j = 0; j < keyCount; j++)
                {
                    ColumnDefinition key = keyColumns[j];
                    parameters[paramIndex++].Value = key.ToDbValue(keys[j], SqlBuilder);
                }
            }
        }
        #endregion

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
                parameters[paramIndex++].Value = TimestampColumn.ToDbValue(timestamp, SqlBuilder);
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
                parameters[paramIndex].Value = timestampCol.ToDbValue(timestamp, SqlBuilder);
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
