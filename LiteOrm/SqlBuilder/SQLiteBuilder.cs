using LiteOrm.Common;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;


namespace LiteOrm
{
    /// <summary>
    /// SQLite SQL 构建器。
    /// </summary>
    public class SQLiteBuilder : SqlBuilder
    {
        /// <summary>
        /// SQLite SQL 构建器实例。
        /// </summary>
        public static readonly new SQLiteBuilder Instance = new SQLiteBuilder();

        /// <summary>
        /// SQLite 要求递归 CTE 必须使用 WITH RECURSIVE 语法显式声明。
        /// </summary>
        public override bool ExplicitRecursive => true;

        /// <summary>
        /// 返回指定类型对应的Sqlite数据库类型。
        /// </summary>
        /// <returns></returns>
        /// <remarks>SQLite 中 DateTime、TimeSpan、DateTimeOffset（含 Date/DateTime2）均映射为 String（以文本存储）。</remarks>
        public override DbType ToDbType(DbValueType dbValueType)
        {
            var scalar = dbValueType.StripArray();
            if (scalar is DbValueType.Date or DbValueType.DateTime or DbValueType.DateTime2
                or DbValueType.Time or DbValueType.DateTimeOffset)
                return DbType.String;
            return base.ToDbType(dbValueType);
        }

        /// <summary>
        /// 将 <see cref="DbValueType"/> 转换为 SQLite CAST 表达式可用的类型名。
        /// SQLite 的 CAST 按类型亲和性解析类型名，日期/时间、GUID、字符串均以文本存储，统一映射为 TEXT。
        /// </summary>
        public override string GetSqlTypeName(DbValueType dbValueType)
        {
            return dbValueType.StripArray() switch
            {
                DbValueType.Int16 or DbValueType.Int32 or DbValueType.Int64
                    or DbValueType.UInt16 or DbValueType.UInt32 or DbValueType.UInt64
                    or DbValueType.Byte or DbValueType.SByte or DbValueType.Boolean => "INTEGER",
                DbValueType.Double or DbValueType.Single => "REAL",
                DbValueType.Decimal or DbValueType.Currency or DbValueType.VarNumeric => "NUMERIC",
                DbValueType.Binary => "BLOB",
                _ => "TEXT"
            };
        }

        /// <summary>
        /// 使用传入的 <see cref="ValueStringBuilder"/> 构建字符串连接 SQL 片段。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="strs">需要连接的sql字符串</param>
        public override void BuildConcatSql(ref ValueStringBuilder sb, params string[] strs)
        {
            for (int i = 0; i < strs.Length; i++)
            {
                if (i > 0) sb.Append("||");
                sb.Append(strs[i]);
            }
        }

        /// <summary>
        /// 构建插入并返回自增标识的 SQL 语句。
        /// </summary>
        public override string BuildIdentityInsertSql(ColumnDefinition identityColumn, string tableName, string strColumns, string strValues)
        {
            return $"INSERT INTO {ToSqlName(tableName)} ({strColumns}) \nVALUES ({strValues});\nSELECT LAST_INSERT_ROWID() AS [ID];";
        }

        /// <summary>
        /// 获取自增标识 SQL 片段。SQLite 的 AUTOINCREMENT 不支持自定义起始值与增量，始终按 rowid 递增。
        /// </summary>
        protected override string GetAutoIncrementSql(ColumnDefinition column) => "AUTOINCREMENT";

        /// <summary>
        /// 获取 SQLite 列类型。对于主键自增列，必须使用 INTEGER。
        /// </summary>
        protected override string GetSqlTypeDefinition(ColumnDefinition column)
        {
            if (column.IsPrimaryKey && column.IsIdentity) return "INTEGER";
            return base.GetSqlTypeDefinition(column);
        }

        /// <summary>
        /// 是否支持带自增列的批量插入并返回首个 ID。
        /// </summary>
        public override bool SupportBatchInsertWithIdentity => true;

        /// <summary>
        /// 生成带标识列的批量插入 SQL，返回首个插入的 ID。
        /// </summary>
        public override string BuildBatchIdentityInsertSql(ColumnDefinition identityColumn, string tableName, string columns, List<string> valuesList)
        {
            return $"{BuildBatchInsertSql(tableName, columns, valuesList)}; SELECT LAST_INSERT_ROWID() - ({valuesList.Count - 1}) * {identityColumn.IdentityIncreasement} AS [ID];";
        }

        /// <summary>
        /// 生成添加多个列的 SQL 语句。
        /// </summary>
        public override string BuildAddColumnsSql(string tableName, IEnumerable<ColumnDefinition> columns)
        {
            var sqlName = ToSqlName(tableName);
            var colSqls = columns.Select(c => $"ALTER TABLE {sqlName} ADD COLUMN {BuildAddColumnDefinitionSql(c)}").ToList();
            if (colSqls.Count == 0) return string.Empty;
            return string.Join("; ", colSqls);
        }

        /// <summary>
        /// 将结构化的 SQL 片段组装成最终的 SELECT 语句 (SQLite 实现)。
        /// 使用 LIMIT n OFFSET m 语法进行分页。
        /// </summary>
        public override void BuildQuerySql(ref SqlValueStringBuilder subSelect, ref ValueStringBuilder result, int indent)
        {
            if (subSelect.Select.Length == 0) result.Append("SELECT *");
            else
            {
                result.Append("SELECT ");
                result.Append(subSelect.Select.AsSpan());
            }

            if (subSelect.From.Length > 0)
            {
                result.NewLine(indent);
                result.Append("FROM ");
                result.Append(subSelect.From.AsSpan());
            }

            if (subSelect.Where.Length > 0)
            {
                result.NewLine(indent);
                result.Append("WHERE ");
                result.Append(subSelect.Where.AsSpan());
            }

            if (subSelect.GroupBy.Length > 0)
            {
                result.NewLine(indent);
                result.Append("GROUP BY ");
                result.Append(subSelect.GroupBy.AsSpan());
            }

            if (subSelect.Having.Length > 0)
            {
                result.NewLine(indent);
                result.Append("HAVING ");
                result.Append(subSelect.Having.AsSpan());
            }

            if (subSelect.OrderBy.Length > 0)
            {
                result.NewLine(indent);
                result.Append("ORDER BY ");
                result.Append(subSelect.OrderBy.AsSpan());
            }

            if (subSelect.Take > 0 || subSelect.Skip > 0)
            {
                result.NewLine(indent);
                result.Append("LIMIT ");
                result.Append(subSelect.Take > 0 ? subSelect.Take.ToString() : "-1");
                if (subSelect.Skip > 0)
                {
                    result.Append(" OFFSET ");
                    result.Append(subSelect.Skip.ToString());
                }
            }
        }

        /// <summary>
        /// 生成 SQLite 专用的批量更新 SQL 语句，使用 CTE + Values 方式批量更新。
        /// </summary>
        /// <param name="tableName">目标表名。</param>
        /// <param name="updatableColumns">可更新列集合。</param>
        /// <param name="keyColumns">主键列集合。</param>
        /// <param name="batchSize">批次大小。</param>
        /// <param name="constFilterSql">附加过滤条件的 SQL 片段，须置于 EXISTS 子查询之外；为 null 时表示无附加条件。</param>
        public override string BuildBatchUpdateSql(string tableName, ColumnDefinition[] updatableColumns, ColumnDefinition[] keyColumns, int batchSize, string? constFilterSql)
        {
            if (batchSize <= 0) throw new ArgumentOutOfRangeException(nameof(batchSize), "Batch size must be greater than 0");
            if (keyColumns.Length == 0) throw new ArgumentException("At least one key column is required", nameof(keyColumns));
            if (updatableColumns.Length == 0) throw new ArgumentException("At least one updatable column is required", nameof(updatableColumns));

            int paramsPerRecord = updatableColumns.Length + keyColumns.Length;
            var sb = ValueStringBuilder.Create(256 + batchSize * paramsPerRecord * 10);
            string sqlTableName = ToSqlName(tableName);

            // 1. 构建CTE部分 (WITH clause)
            sb.Append("WITH batch_data(");

            // 先更新列，后键列
            for (int i = 0; i < updatableColumns.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(ToSqlName(updatableColumns[i].Name!));
            }

            for (int k = 0; k < keyColumns.Length; k++)
            {
                sb.Append(", ");
                sb.Append(ToSqlName(keyColumns[k].Name!));
            }

            sb.Append(") AS (\n    VALUES ");

            // 2. 构建VALUES部分，使用数字参数名
            for (int b = 0; b < batchSize; b++)
            {
                if (b > 0) sb.Append(",\n           ");
                sb.Append("(");

                int paramBase = b * paramsPerRecord;

                // 更新列参数
                for (int i = 0; i < updatableColumns.Length; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(ToSqlParam($"{paramBase + i}"));
                }

                // 键列参数 
                for (int k = 0; k < keyColumns.Length; k++)
                {
                    sb.Append(", ");
                    sb.Append(ToSqlParam($"{paramBase + updatableColumns.Length + k}"));
                }

                sb.Append(")");
            }

            sb.Append("\n)\n");

            // 3. 构建UPDATE语句
            sb.Append("UPDATE ");
            sb.Append(sqlTableName);
            sb.Append("\nSET\n");

            // 构建SET子句：每个可更新列对应一个子查询
            for (int i = 0; i < updatableColumns.Length; i++)
            {
                if (i > 0) sb.Append(",\n");
                sb.Append("    ");
                sb.Append(ToSqlName(updatableColumns[i].Name!));
                sb.Append(" = (\n        SELECT ");
                sb.Append(ToSqlName(updatableColumns[i].Name!));
                sb.Append("\n        FROM batch_data\n        WHERE ");

                // 构建WHERE条件连接主键
                for (int k = 0; k < keyColumns.Length; k++)
                {
                    if (k > 0) sb.Append("\n          AND ");
                    sb.Append(sqlTableName);
                    sb.Append(".");
                    sb.Append(ToSqlName(keyColumns[k].Name!));
                    sb.Append(" = batch_data.");
                    sb.Append(ToSqlName(keyColumns[k].Name!));
                }

                sb.Append("\n    )");
            }

            // 4. 构建WHERE子句
            sb.Append("\nWHERE EXISTS (\n    SELECT 1\n    FROM batch_data\n    WHERE ");

            for (int k = 0; k < keyColumns.Length; k++)
            {
                if (k > 0) sb.Append("\n      AND ");
                sb.Append(sqlTableName);
                sb.Append(".");
                sb.Append(ToSqlName(keyColumns[k].Name!));
                sb.Append(" = batch_data.");
                sb.Append(ToSqlName(keyColumns[k].Name!));
            }

            // 附加过滤条件加在 EXISTS 之外：batch_data 的列名与真实列名相同，写进子查询会产生歧义
            sb.Append("\n)");
            if (!String.IsNullOrEmpty(constFilterSql))
            {
                sb.Append(" AND ");
                sb.Append(constFilterSql);
            }
            sb.Append(";");

            string result = sb.ToString();
            sb.Dispose();
            return result;
        }

        /// <summary>
        /// 生成创建表的 SQL 语句。SQLite 要求 AUTOINCREMENT 必须在 PRIMARY KEY 之后。
        /// </summary>
        public override string BuildCreateTableSql(string tableName, IEnumerable<ColumnDefinition> columns)
        {
            // 计算列（非实际列）不生成物理列
            var columnList = columns.Where(c => !c.IsComputed).ToList();
            var keyColumns = columnList.Where(c => c.IsPrimaryKey).ToList();
            keyColumns.Sort(ColumnDefinitionExtensions.CompareKeyOrder);
            bool hasCompositeKeys = keyColumns.Count > 1;
            var sb = ValueStringBuilder.Create(512);
            sb.Append("CREATE TABLE ");
            sb.Append(ToSqlName(tableName));
            sb.Append(" (");
            bool first = true;
            foreach (var column in columnList)
            {
                if (!first) sb.Append(",");
                sb.Append("\n  ");
                sb.Append(BuildCreateColumnDefinitionSql(column, column.IsPrimaryKey && !hasCompositeKeys, hasCompositeKeys && column.IsPrimaryKey));
                first = false;
            }
            if (hasCompositeKeys)
            {
                sb.Append(",\n  PRIMARY KEY (");
                for (int i = 0; i < keyColumns.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(ToSqlName(keyColumns[i].Name!));
                }
                sb.Append(")");
            }
            sb.Append("\n)");
            string result = sb.ToString();
            sb.Dispose();
            return result;
        }

        /// <summary>
        /// SQLite 要求 AUTOINCREMENT 紧跟在 PRIMARY KEY 之后，且单列主键不需要额外追加 NOT NULL。
        /// </summary>
        protected override string BuildCreateColumnDefinitionSql(ColumnDefinition column, bool inlinePrimaryKey, bool forceNotNull)
        {
            var sb = ValueStringBuilder.Create(64);
            sb.Append(ToSqlName(column.Name!));
            sb.Append(" ");
            sb.Append(GetSqlTypeDefinition(column));

            if (inlinePrimaryKey) sb.Append(" PRIMARY KEY");
            if (inlinePrimaryKey && column.IsIdentity)
            {
                string autoIncrementSql = GetAutoIncrementSql(column);
                if (!string.IsNullOrEmpty(autoIncrementSql))
                {
                    sb.Append(" ");
                    sb.Append(autoIncrementSql);
                }
            }
            if (!column.IsIdentity && !string.IsNullOrEmpty(column.DefaultValue))
            {
                sb.Append(" DEFAULT ");
                sb.Append(column.DefaultValue);
            }
            if ((forceNotNull || !column.AllowNull) && !inlinePrimaryKey) sb.Append(" NOT NULL");

            string result = sb.ToString();
            sb.Dispose();
            return result;
        }
    }
}
