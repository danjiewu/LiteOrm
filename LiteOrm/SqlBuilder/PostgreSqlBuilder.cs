using LiteOrm.Common;
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Linq;


namespace LiteOrm
{
    /// <summary>
    /// PostgreSql 生成 SQL 语句的辅助类。
    /// </summary>
    public class PostgreSqlBuilder : SqlBuilder
    {
        /// <summary>
        /// PostgreSql SQL 构建器实例。
        /// </summary>
        public static readonly new PostgreSqlBuilder Instance = new PostgreSqlBuilder();

        /// <summary>
        /// PostgreSQL 要求递归 CTE 必须使用 WITH RECURSIVE 语法显式声明。
        /// </summary>
        public override bool ExplicitRecursive => true;

        /// <summary>
        /// 批量更新语句中目标表的别名（语句形式为 UPDATE 表 u SET ... FROM (VALUES ...) v ...）。
        /// </summary>
        public override string? BatchTargetTableAlias => "u";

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
        /// 构建带有标识列或序列插入的 SQL 语句。
        /// </summary>
        /// <param name="identityColumn">标识列或含有序列的列定义。</param>
        /// <param name="tableName">表名。</param>
        /// <param name="strColumns">插入列名部分。</param>
        /// <param name="strValues">插入值名部分。</param>
        /// <returns>构建后的 SQL 语句。</returns>
        public override string BuildIdentityInsertSql(ColumnDefinition identityColumn, string tableName, string strColumns, string strValues)
        {
            return $"INSERT INTO {ToSqlName(tableName)} ({strColumns}) \nVALUES ({strValues}) RETURNING {ToSqlName(identityColumn.Name!)}";
        }

        /// <summary>
        /// 将通用名称转换为 PostgreSql 限定的参数名称。
        /// </summary>
        /// <param name="nativeName">通用名称</param>
        /// <returns>带@前缀的参数名称</returns>
        public override string ToParamName(string nativeName)
        {
            return $"@{nativeName}";
        }

        /// <summary>
        /// 将参数名称转换为通用名称（去掉 @ 前缀），与 <see cref="ToParamName"/> 互为逆操作。
        /// </summary>
        /// <param name="paramName">参数名称</param>
        /// <returns>通用名称</returns>
        public override string ToNativeName(string paramName)
        {
            return paramName.TrimStart('@');
        }

        /// <summary>
        /// 将 <see cref="DbValueType"/> 转换为 PostgreSQL CAST 表达式可用的类型名。
        /// </summary>
        public override string GetSqlTypeName(DbValueType dbValueType)
        {
            return dbValueType.StripArray() switch
            {
                DbValueType.String or DbValueType.AnsiString or DbValueType.AnsiStringFixedLength
                    or DbValueType.StringFixedLength or DbValueType.Xml
                    or DbValueType.Json or DbValueType.Jsonb => "TEXT",
                DbValueType.Int16 => "SMALLINT",
                DbValueType.Int32 => "INTEGER",
                DbValueType.Int64 => "BIGINT",
                DbValueType.Boolean => "BOOLEAN",
                DbValueType.UInt16 => "INTEGER",
                DbValueType.UInt32 => "BIGINT",
                DbValueType.UInt64 => "NUMERIC(20,0)",
                DbValueType.Byte or DbValueType.SByte => "SMALLINT",
                DbValueType.DateTime or DbValueType.DateTime2 => "TIMESTAMP",
                DbValueType.DateTimeOffset => "TIMESTAMPTZ",
                DbValueType.Date => "DATE",
                DbValueType.Time => "TIME",
                DbValueType.Decimal or DbValueType.Currency or DbValueType.VarNumeric => "DECIMAL",
                DbValueType.Double => "DOUBLE PRECISION",
                DbValueType.Single => "REAL",
                DbValueType.Guid => "UUID",
                DbValueType.Binary => "BYTEA",
                _ => "TEXT"
            };
        }

        /// <summary>
        /// 将表名或字段名转换为 SQL 标识符格式（使用双引号包裹并转为小写）。
        /// </summary>
        /// <param name="sb">字符串构建器</param>
        /// <param name="simpleName">要转换的名称</param>
        public override void ToSqlName(ref ValueStringBuilder sb, ReadOnlySpan<char> simpleName)
        {
            simpleName = simpleName.Trim();
            if (simpleName.IsEmpty) return;
            bool hasQuote = simpleName[0] == '"';
            if (!hasQuote) sb.Append('"');

            for (int i = 0; i < simpleName.Length; i++)
            {
                sb.Append(char.ToLowerInvariant(simpleName[i]));
            }

            if (!hasQuote || simpleName[simpleName.Length - 1] != '"')
            {
                if (sb.AsSpan()[sb.Length - 1] != '"') sb.Append('"');
            }
        }

        /// <summary>
        /// 获取自增标识 SQL 片段。PostgreSQL 通过 SERIAL/BIGSERIAL 类型实现自增，列级无需附加片段。
        /// </summary>
        protected override string GetAutoIncrementSql(ColumnDefinition column) => "";

        /// <summary>
        /// 获取 PostgreSql 列类型。
        /// </summary>
        [UnconditionalSuppressMessage("Trimming", "IL2072",
            Justification = "column.PropertyType (a framework property) carries no annotation; column types are preserved via [Table] metadata plus the source generator.")]
        protected override string GetSqlTypeDefinition(ColumnDefinition column)
        {
            if (column.IsIdentity)
            {
                var dbType = column.GetDbType(this);
                return dbType == DbType.Int64 ? "BIGSERIAL" : "SERIAL";
            }

            DbValueType dbValueType = column.GetDbValueType(this);
            if (dbValueType.HasArray())
            {
                Type? elementType = DbConverterHelper.GetCollectionElementType(column.PropertyType) ?? typeof(object);
                DbValueType elementDbValueType = DbValueTypeMap.GetDbValueType(elementType);
                return GetPostgresArrayElementType(elementDbValueType) + "[]";
            }
            if (dbValueType == DbValueType.Json) return "JSON";
            if (dbValueType == DbValueType.Jsonb) return "JSONB";
            return dbValueType switch
            {
                DbValueType.Boolean => "BOOLEAN",
                DbValueType.Byte or DbValueType.SByte => "SMALLINT",
                DbValueType.UInt16 => "INTEGER",
                DbValueType.UInt32 => "BIGINT",
                DbValueType.UInt64 => "NUMERIC(20,0)",
                DbValueType.Guid => "UUID",
                DbValueType.Binary => "BYTEA",
                DbValueType.DateTimeOffset => "TIMESTAMPTZ",
                DbValueType.DateTime or DbValueType.DateTime2 => "TIMESTAMP",
                DbValueType.Double => "DOUBLE PRECISION",
                _ => base.GetSqlTypeDefinition(column)
            };
        }

        /// <summary>
        /// 将数组元素的 <see cref="DbValueType"/> 映射为 PostgreSQL 标量类型名。
        /// </summary>
        private static string GetPostgresArrayElementType(DbValueType elementType)
        {
            switch (elementType)
            {
                case DbValueType.String:
                case DbValueType.AnsiString:
                case DbValueType.AnsiStringFixedLength:
                case DbValueType.StringFixedLength:
                case DbValueType.Xml: return "text";
                case DbValueType.Int16: return "smallint";
                case DbValueType.Int32: return "integer";
                case DbValueType.Int64: return "bigint";
                case DbValueType.Boolean: return "boolean";
                case DbValueType.Byte:
                case DbValueType.SByte: return "smallint";
                case DbValueType.UInt16: return "integer";
                case DbValueType.UInt32: return "bigint";
                case DbValueType.UInt64: return "numeric";
                case DbValueType.Double: return "double precision";
                case DbValueType.Single: return "real";
                case DbValueType.Decimal:
                case DbValueType.Currency:
                case DbValueType.VarNumeric: return "numeric";
                case DbValueType.DateTime:
                case DbValueType.DateTime2: return "timestamp";
                case DbValueType.Date: return "date";
                case DbValueType.Time: return "time";
                case DbValueType.DateTimeOffset: return "timestamptz";
                case DbValueType.Guid: return "uuid";
                case DbValueType.Binary: return "bytea";
                case DbValueType.Json:
                case DbValueType.Jsonb: return "jsonb";
                default: return "text";
            }
        }

        /// <summary>
        /// 生成添加多个列的 SQL 语句。
        /// </summary>
        public override string BuildAddColumnsSql(string tableName, IEnumerable<ColumnDefinition> columns)
        {
            var colSqls = columns.Select(c => $"ADD COLUMN {BuildAddColumnDefinitionSql(c)}").ToList();
            if (colSqls.Count == 0) return string.Empty;
            return $"ALTER TABLE {ToSqlName(tableName)} {string.Join(", ", colSqls)}";
        }

        /// <summary>
        /// 生成 PostgreSql 专用的批量更新 SQL 语句（采用 UPDATE ... FROM (VALUES ...) 方式）。
        /// </summary>
        /// <param name="tableName">目标表名。</param>
        /// <param name="updatableColumns">可更新列集合。</param>
        /// <param name="keyColumns">主键列集合。</param>
        /// <param name="batchSize">批次大小。</param>
        /// <param name="constFilterSql">附加过滤条件的 SQL 片段，列名须以别名 u 限定；为 null 时表示无附加条件。</param>
        public override string BuildBatchUpdateSql(string tableName, ColumnDefinition[] updatableColumns, ColumnDefinition[] keyColumns, int batchSize, string? constFilterSql)
        {
            if (batchSize <= 0) throw new ArgumentOutOfRangeException(nameof(batchSize), "Batch size must be greater than 0");
            if (keyColumns.Length == 0) throw new ArgumentException("At least one key column is required", nameof(keyColumns));
            if (updatableColumns.Length == 0) throw new ArgumentException("At least one updatable column is required", nameof(updatableColumns));

            // 使用batchSize和paramsPerRecord估算更精确的初始长度
            int paramsPerRecord = updatableColumns.Length + keyColumns.Length;
            var sb = ValueStringBuilder.Create(128 + paramsPerRecord * batchSize * 8);
            string sqlTableName = ToSqlName(tableName);

            // 构建 UPDATE 语句
            sb.Append("UPDATE ");
            sb.Append(sqlTableName);
            sb.Append(" u SET ");
            for (int i = 0; i < updatableColumns.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(ToSqlName(updatableColumns[i].Name!));
                sb.Append(" = v.v");
                sb.Append(i.ToString());
            }

            // 构建 FROM (VALUES ...) 子句
            sb.Append("\nFROM (");
            for (int b = 0; b < batchSize; b++)
            {
                if (b == 0)
                {
                    sb.Append("VALUES ");
                }
                else
                {
                    sb.Append(", ");
                }
                sb.Append("(");
                for (int i = 0; i < paramsPerRecord; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(ToSqlParam((b * paramsPerRecord + i).ToString()));
                }
                sb.Append(")");
            }
            sb.Append(") AS v (");

            // 定义 VALUES 子句的列名
            for (int i = 0; i < updatableColumns.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append("v");
                sb.Append(i.ToString());
            }
            for (int k = 0; k < keyColumns.Length; k++)
            {
                if (updatableColumns.Length > 0 || k > 0) sb.Append(", ");
                sb.Append("k");
                sb.Append(k.ToString());
            }
            sb.Append(")");

            // 构建 WHERE 子句
            sb.Append("\nWHERE ");
            for (int k = 0; k < keyColumns.Length; k++)
            {
                if (k > 0) sb.Append(" AND ");
                sb.Append("u.");
                sb.Append(ToSqlName(keyColumns[k].Name!));
                sb.Append(" = v.k");
                sb.Append(k.ToString());
            }

            // 附加过滤条件
            if (!String.IsNullOrEmpty(constFilterSql))
            {
                sb.Append(" AND ");
                sb.Append(constFilterSql);
            }

            string result = sb.ToString();
            sb.Dispose();
            return result;
        }
    }
}

