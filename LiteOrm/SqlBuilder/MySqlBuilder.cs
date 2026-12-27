using LiteOrm.Common;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;


namespace LiteOrm
{
    /// <summary>
    /// MySQL 生成 SQL 语句的辅助类。
    /// </summary>
    public class MySqlBuilder : SqlBuilder
    {
        /// <summary>
        /// 获取 <see cref="MySqlBuilder"/> 的单例实例。
        /// </summary>
        public static readonly new MySqlBuilder Instance = new MySqlBuilder();

        /// <summary>
        /// MySQL 要求递归 CTE 必须使用 WITH RECURSIVE 语法显式声明。
        /// </summary>
        public override bool ExplicitRecursive => true;

        /// <summary>
        /// 是否支持带自增列的批量插入并返回首个 ID。
        /// </summary>
        public override bool SupportBatchInsertWithIdentity => true;

        /// <summary>
        /// 批量更新语句中目标表的别名（语句形式为 UPDATE 表 T INNER JOIN (...) S ON ... SET ...）。
        /// </summary>
        public override string? BatchTargetTableAlias => "T";

        /// <summary>
        /// 将表名或字段名转换为 SQL 标识符格式（使用反引号包裹）。
        /// </summary>
        /// <param name="sb">字符串构建器</param>
        /// <param name="simpleName">要转换的名称</param>
        public override void ToSqlName(ref ValueStringBuilder sb, ReadOnlySpan<char> simpleName)
        {
            simpleName = simpleName.Trim();
            if (simpleName.IsEmpty) return;
            if (simpleName[0] != '`') sb.Append('`');
            sb.Append(simpleName);
            if (simpleName[simpleName.Length - 1] != '`') sb.Append('`');
        }

        /// <summary>
        /// 构建插入并返回自增标识的 SQL 语句。
        /// </summary>
        /// <param name="identityColumn">标识列定义。</param>
        /// <param name="tableName">表名。</param>
        /// <param name="strColumns">插入列名部分。</param>
        /// <param name="strValues">插入值名部分。</param>
        /// <returns>构建后的 SQL 语句。</returns>
        public override string BuildIdentityInsertSql(ColumnDefinition identityColumn, string tableName, string strColumns, string strValues)
        {
            return $"INSERT INTO {ToSqlName(tableName)} ({strColumns}) \nVALUES ({strValues});\nSELECT LAST_INSERT_ID() AS `ID`;";
        }

        /// <summary>
        /// 生成带标识列的批量插入 SQL，返回首个插入的 ID。
        /// </summary>
        public override string BuildBatchIdentityInsertSql(ColumnDefinition identityColumn, string tableName, string columns, List<string> valuesList)
        {
            var sb = ValueStringBuilder.Create(64);
            sb.Append(BuildBatchInsertSql(tableName, columns, valuesList));
            sb.Append(";\nSELECT LAST_INSERT_ID() AS `ID`;");
            string result = sb.ToString();
            sb.Dispose();
            return result;
        }

        /// <summary>
        /// 参数名称转化为原始名称
        /// </summary>
        /// <param name="paramName">参数名称</param>
        /// <returns>原始名称</returns>
        public override string ToNativeName(string paramName)
        {
            return paramName.TrimStart('@');
        }

        /// <summary>
        /// 原始名称转化为参数名称
        /// </summary>
        /// <param name="nativeName">原始名称</param>
        /// <returns>参数名称</returns>
        public override string ToParamName(string nativeName)
        {
            return $"@{nativeName}";
        }

        /// <summary>
        /// 将列名、表名等替换为数据库合法名称
        /// </summary>
        /// <param name="sql">sql语句</param>
        /// <returns></returns>
        public override string ReplaceSqlName(string sql)
        {
            return ReplaceSqlName(sql, '`', '`');
        }

        /// <summary>
        /// 将结构化的 SQL 片段组装成最终的 SELECT 语句 (MySQL 实现)。
        /// 使用 LIMIT [offset,] row_count 语法进行分页。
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
                if (subSelect.Skip > 0)
                {
                    result.Append(subSelect.Skip.ToString());
                    result.Append(",");
                    result.Append(subSelect.Take > 0 ? subSelect.Take.ToString() : "18446744073709551615");
                }
                else
                {
                    result.Append(subSelect.Take.ToString());
                }
            }
        }

        /// <summary>
        /// 获取自增标识 SQL 片段。MySQL 的列级 AUTO_INCREMENT 不支持自定义起始值与增量，需通过表选项设置。
        /// </summary>
        protected override string GetAutoIncrementSql(ColumnDefinition column) => "AUTO_INCREMENT";

        /// <summary>
        /// 将 <see cref="DbValueType"/> 转换为 CAST 表达式接受的 MySQL 类型名。
        /// MySQL 的 <c>CAST</c> 只接受 <c>SIGNED</c> / <c>UNSIGNED</c> / <c>CHAR</c> / <c>DECIMAL</c> /
        /// <c>DOUBLE</c> / <c>DATE</c> / <c>DATETIME</c> / <c>TIME</c> / <c>JSON</c> 等固定类型名，
        /// 不接受 <c>INT</c> / <c>BIGINT</c> / <c>VARCHAR</c> / <c>BIT</c>，故此处不复用基类的通用类型名映射。
        /// </summary>
        public override string GetSqlTypeName(DbValueType dbValueType)
        {
            // 带数组掩码的取值类型先剥离掩码再按标量映射
            return dbValueType.StripArray() switch
            {
                DbValueType.Int16 or DbValueType.Int32 or DbValueType.Int64 => "SIGNED",
                DbValueType.UInt16 or DbValueType.UInt32 or DbValueType.UInt64 => "UNSIGNED",
                DbValueType.Byte or DbValueType.SByte => "UNSIGNED",
                DbValueType.Boolean => "UNSIGNED",
                DbValueType.Decimal or DbValueType.Currency or DbValueType.VarNumeric => "DECIMAL",
                DbValueType.Double => "DOUBLE",
                DbValueType.Single => "FLOAT",
                DbValueType.String or DbValueType.AnsiString or DbValueType.AnsiStringFixedLength
                    or DbValueType.StringFixedLength or DbValueType.Guid or DbValueType.Xml
                    or DbValueType.Json or DbValueType.Jsonb => "CHAR",
                DbValueType.Date => "DATE",
                DbValueType.DateTime or DbValueType.DateTime2 => "DATETIME",
                DbValueType.Time => "TIME",
                _ => "CHAR"
            };
        }

        /// <summary>
        /// 获取 MySQL 列类型。JSON/JSONB 列映射为 MySQL 原生 JSON 类型。
        /// </summary>
        protected override string GetSqlTypeDefinition(ColumnDefinition column)
        {
            DbValueType dbValueType = column.GetDbValueType(this);
            return  dbValueType switch
            {
                DbValueType.Json or DbValueType.Jsonb => "JSON",
                DbValueType.Guid => "CHAR(36)",
                DbValueType.DateTimeOffset => "DATETIME",
                _ => base.GetSqlTypeDefinition(column)
            };
        }

        /// <summary>
        /// 构建 CREATE TABLE 语句。MySQL 通过表级 <c>AUTO_INCREMENT = n</c> 选项设置自增起始值；
        /// 增量步长由会话变量 <c>auto_increment_increment</c> 控制，无法在建表语句中指定。
        /// </summary>
        public override string BuildCreateTableSql(string tableName, IEnumerable<ColumnDefinition> columns)
        {
            var columnList = columns.ToList();
            string baseSql = base.BuildCreateTableSql(tableName, columnList);

            var identityColumn = columnList.FirstOrDefault(c => c.IsIdentity);
            if (identityColumn != null && identityColumn.IdentityStart != 1)
            {
                return $"{baseSql} AUTO_INCREMENT = {identityColumn.IdentityStart}";
            }
            return baseSql;
        }

        /// <summary>
        /// 生成加多个列的 SQL 语句。
        /// </summary>
        public override string BuildAddColumnsSql(string tableName, IEnumerable<ColumnDefinition> columns)
        {
            var colSqls = columns.Select(c => $"ADD {BuildAddColumnDefinitionSql(c)}").ToList();
            if (colSqls.Count == 0) return string.Empty;
            return $"ALTER TABLE {ToSqlName(tableName)} {string.Join(", ", colSqls)}";
        }

        /// <summary>
        /// 生成 MySQL 专用的批量更新 SQL 语句（采用 JOIN 方式）。
        /// </summary>
        /// <param name="tableName">目标表名。</param>
        /// <param name="updatableColumns">可更新列集合。</param>
        /// <param name="keyColumns">主键列集合。</param>
        /// <param name="batchSize">批次大小。</param>
        /// <param name="constFilterSql">附加过滤条件的 SQL 片段，列名须以别名 T 限定；为 null 时表示无附加条件。</param>
        public override string BuildBatchUpdateSql(string tableName, ColumnDefinition[] updatableColumns, ColumnDefinition[] keyColumns, int batchSize, string? constFilterSql)
        {

            string sqlTableName = ToSqlName(tableName);
            int paramsPerRecord = updatableColumns.Length + keyColumns.Length;
            var sb = ValueStringBuilder.Create(128 + paramsPerRecord * batchSize * 8);

            sb.Append("UPDATE ");
            sb.Append(sqlTableName);
            sb.Append(" T");
            sb.Append("\nINNER JOIN (");
            for (int b = 0; b < batchSize; b++)
            {
                if (b > 0) sb.Append("\n  UNION ALL ");
                sb.Append("SELECT ");
                for (int i = 0; i < paramsPerRecord; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(ToSqlParam((b * paramsPerRecord + i).ToString())); 
                    if (b == 0)
                    {
                        sb.Append(" AS ");
                        sb.Append(ToSqlName("v" + i));
                    }
                }
            }
            sb.Append(") S ON ");
            for (int k = 0; k < keyColumns.Length; k++)
            {
                if (k > 0) sb.Append(" AND ");
                sb.Append("T.");
                sb.Append(ToSqlName(keyColumns[k].Name!));
                sb.Append(" = S.");
                sb.Append(ToSqlName("v" + (updatableColumns.Length + k)));
            }

            // 附加过滤条件与主键条件同在 ON 上，INNER JOIN 下等价于整体过滤（该语句没有 WHERE 子句）
            if (!String.IsNullOrEmpty(constFilterSql))
            {
                sb.Append(" AND ");
                sb.Append(constFilterSql);
            }

            sb.Append("\nSET ");
            for (int i = 0; i < updatableColumns.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append("T.");
                sb.Append(ToSqlName(updatableColumns[i].Name!));
                sb.Append(" = S.");
                sb.Append(ToSqlName("v" + i));
            }

            string result = sb.ToString();
            sb.Dispose();
            return result;
        }
    }
}
