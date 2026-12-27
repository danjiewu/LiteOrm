using LiteOrm.Common;
using System;
using System.Collections.Generic;

namespace LiteOrm
{

    /// <summary>
    /// SQL Server 生成 SQL 语句的辅助类。
    /// </summary>
    public class SqlServerBuilder : SqlBuilder
    {
        /// <summary>
        /// 获取 <see cref="SqlServerBuilder"/> 的单例实例。
        /// </summary>
        public static readonly new SqlServerBuilder Instance = new SqlServerBuilder();

        /// <summary>
        /// 是否支持带自增列的批量插入并返回首个 ID。
        /// </summary>
        public override bool SupportBatchInsertWithIdentity => true;

        /// <summary>
        /// 获取 SQL Server 列类型。基类类型名面向 MySQL，需替换为 SQL Server 接受的类型。
        /// </summary>
        protected override string GetSqlTypeDefinition(ColumnDefinition column)
        {
            DbValueType dbValueType = column.GetDbValueType(this);
            return dbValueType switch
            {
                DbValueType.Guid => "UNIQUEIDENTIFIER",
                DbValueType.Binary => "VARBINARY(MAX)",
                DbValueType.DateTime2 => "DATETIME2",
                DbValueType.Double => "FLOAT",
                DbValueType.Single => "REAL",
                DbValueType.SByte => "SMALLINT",
                DbValueType.UInt16 => "INT",
                DbValueType.UInt32 => "BIGINT",
                DbValueType.UInt64 => "DECIMAL(20,0)",
                _ => base.GetSqlTypeDefinition(column)
            };
        }

        /// <summary>
        /// 将 <see cref="DbValueType"/> 转换为 SQL Server CAST 表达式可用的类型名。
        /// </summary>
        public override string GetSqlTypeName(DbValueType dbValueType)
        {
            return dbValueType.StripArray() switch
            {
                DbValueType.String or DbValueType.AnsiString or DbValueType.AnsiStringFixedLength
                    or DbValueType.StringFixedLength or DbValueType.Xml
                    or DbValueType.Json or DbValueType.Jsonb => "NVARCHAR(MAX)",
                DbValueType.Int16 => "SMALLINT",
                DbValueType.Int32 => "INT",
                DbValueType.Int64 => "BIGINT",
                DbValueType.Boolean => "BIT",
                DbValueType.UInt16 => "INT",
                DbValueType.UInt32 => "BIGINT",
                DbValueType.UInt64 => "DECIMAL(20,0)",
                DbValueType.Byte => "TINYINT",
                DbValueType.SByte => "SMALLINT",
                DbValueType.DateTime => "DATETIME",
                DbValueType.DateTime2 => "DATETIME2",
                DbValueType.DateTimeOffset => "DATETIMEOFFSET",
                DbValueType.Date => "DATE",
                DbValueType.Time => "TIME",
                DbValueType.Decimal or DbValueType.Currency or DbValueType.VarNumeric => "DECIMAL",
                DbValueType.Double => "FLOAT",
                DbValueType.Single => "REAL",
                DbValueType.Guid => "UNIQUEIDENTIFIER",
                DbValueType.Binary => "VARBINARY(MAX)",
                _ => "NVARCHAR(MAX)"
            };
        }

        /// <summary>
        /// 批量更新语句中目标表的别名（语句形式为 UPDATE T ... FROM 表 T INNER JOIN ...）。
        /// </summary>
        public override string? BatchTargetTableAlias => "T";


        /// <summary>
        /// 使用传入的 <see cref="ValueStringBuilder"/> 构建字符串连接 SQL 片段。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="strs">需要连接的sql字符串</param>
        public override void BuildConcatSql(ref ValueStringBuilder sb, params string[] strs)
        {
            for (int i = 0; i < strs.Length; i++)
            {
                if (i > 0) sb.Append(" + ");
                sb.Append(strs[i]);
            }
        }

        /// <summary>
        /// 生成带标识列的批量插入 SQL，返回首个插入的 ID。
        /// </summary>
        public override string BuildBatchIdentityInsertSql(ColumnDefinition identityColumn, string tableName, string columns, List<string> valuesList)
        {
            return $"{BuildBatchInsertSql(tableName, columns, valuesList)}; SELECT SCOPE_IDENTITY() - ({valuesList.Count - 1}) * {identityColumn.IdentityIncreasement} AS [ID];";
        }

        /// <summary>
        /// 生成 SQL Server 专用的批量更新 SQL 语句（使用 UPDATE ... SET ... FROM ... INNER JOIN (VALUES ...) 方式）。
        /// 针对 SQL Server 优化：使用 VALUES 子句和 INNER JOIN 批量处理更新操作，提高性能。
        /// </summary>
        /// <param name="tableName">目标表名。</param>
        /// <param name="updatableColumns">可更新列集合。</param>
        /// <param name="keyColumns">主键列集合。</param>
        /// <param name="batchSize">批次大小。</param>
        /// <param name="constFilterSql">附加过滤条件的 SQL 片段，列名须以别名 T 限定；为 null 时表示无附加条件。</param>
        /// <returns>返回 SQL Server 可执行的批量更新 SQL 字符串。</returns>
        public override string BuildBatchUpdateSql(string tableName, ColumnDefinition[] updatableColumns, ColumnDefinition[] keyColumns, int batchSize, string? constFilterSql)
        {
            if (batchSize <= 0) throw new ArgumentOutOfRangeException(nameof(batchSize), "Batch size must be greater than 0");
            if (keyColumns.Length == 0) throw new ArgumentException("At least one key column is required", nameof(keyColumns));
            if (updatableColumns.Length == 0) throw new ArgumentException("At least one updatable column is required", nameof(updatableColumns));

           
            string sqlTableName = ToSqlName(tableName);
            int paramsPerRecord = updatableColumns.Length + keyColumns.Length;
            var sb = ValueStringBuilder.Create(128+paramsPerRecord*batchSize*8);

            // 构建 UPDATE 语句
            sb.Append("UPDATE T SET ");
            for (int i = 0; i < updatableColumns.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(ToSqlName(updatableColumns[i].Name!));
                sb.Append(" = S.v");
                sb.Append(i.ToString());
            }

            // 构建 FROM 子句
            sb.Append("\nFROM ");
            sb.Append(sqlTableName);
            sb.Append(" T");

            // 构建 INNER JOIN 子句和 VALUES 子查询
            sb.Append("\nINNER JOIN (");
            sb.Append("VALUES ");
            for (int b = 0; b < batchSize; b++)
            {
                if (b > 0) sb.Append(", ");
                sb.Append("(");
                for (int i = 0; i < paramsPerRecord; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(ToSqlParam((b * paramsPerRecord + i).ToString()));
                }
                sb.Append(")");
            }
            sb.Append(") AS S (");

            // 定义 VALUES 子句的列名
            for (int i = 0; i < updatableColumns.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(ToSqlName("v" + i));
            }
            for (int k = 0; k < keyColumns.Length; k++)
            {
                if (updatableColumns.Length > 0 || k > 0) sb.Append(", ");
                sb.Append(ToSqlName("k" + k));
            }
            sb.Append(") ON (");

            // 构建 ON 子句
            for (int k = 0; k < keyColumns.Length; k++)
            {
                if (k > 0) sb.Append(" AND ");
                sb.Append("T.");
                sb.Append(ToSqlName(keyColumns[k].Name!));
                sb.Append(" = S.k");
                sb.Append(k.ToString());
            }

            // 附加过滤条件与主键条件同在 ON 上，INNER JOIN 下等价于整体过滤
            if (!String.IsNullOrEmpty(constFilterSql))
            {
                sb.Append(" AND ");
                sb.Append(constFilterSql);
            }
            sb.Append(")");

            string result = sb.ToString();
            sb.Dispose();
            return result;
        }
    }
}

