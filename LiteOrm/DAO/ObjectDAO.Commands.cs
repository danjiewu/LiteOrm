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
    }
}
