using LiteOrm.Common;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.RegularExpressions;


namespace LiteOrm
{
    /// <summary>
    /// Oracle 生成 SQL 语句的辅助类。
    /// </summary>
    public class OracleBuilder : SqlBuilder
    {
        /// <summary>
        /// 初始化 <see cref="OracleBuilder"/> 类的新实例。
        /// </summary>
        public OracleBuilder()
        {
            _sqlLikeEscapeReg = new Regex(@"([%_/])");
        }

        /// <summary>
        /// 获取或设置 Oracle 自增值的来源类型。
        /// </summary>
        public OracleIdentitySourceType IdentitySource { get; set; } = OracleIdentitySourceType.Identity;

        /// <summary>
        /// 获取 <see cref="OracleBuilder"/> 的单例实例。
        /// </summary>
        public static readonly new OracleBuilder Instance = new OracleBuilder();

        /// <summary>
        /// 将 <see cref="DbValueType"/> 转换为 Oracle 方言的 <see cref="DbType"/>。
        /// </summary>
        /// <param name="dbValueType">数据库取值类型。</param>
        /// <returns>Oracle 对应的 <see cref="DbType"/>。</returns>
        /// <remarks>Oracle 不支持布尔类型，映射为 Byte；DateTime 映射为 Date。</remarks>
        public override DbType ToDbType(DbValueType dbValueType)
        {
            var scalar = dbValueType.StripArray();
            if (scalar == DbValueType.Boolean) return DbType.Int32;
            if (scalar == DbValueType.DateTime) return DbType.Date;
            // Time 以 TimeSpan 值绑定 INTERVAL DAY TO SECOND 列，交由驱动推断（DbType.Time 会被 ODP.NET 映射为 TIMESTAMP）
            if (scalar == DbValueType.Time) return DbType.Object;
            if (scalar == DbValueType.Guid) return DbType.Binary;
            return base.ToDbType(dbValueType);
        }

        /// <summary>
        /// 将 <see cref="DbValueType"/> 转换为 Oracle CAST 表达式可用的类型名。
        /// </summary>
        public override string GetSqlTypeName(DbValueType dbValueType)
        {
            return dbValueType.StripArray() switch
            {
                DbValueType.String or DbValueType.AnsiString or DbValueType.AnsiStringFixedLength
                    or DbValueType.StringFixedLength or DbValueType.Xml
                    or DbValueType.Json or DbValueType.Jsonb => "VARCHAR2(4000)",
                DbValueType.Int16 => "SMALLINT",
                DbValueType.Int32 => "INT",
                DbValueType.SByte or DbValueType.Byte or DbValueType.Int64
                    or DbValueType.UInt16 or DbValueType.UInt32 or DbValueType.UInt64
                    or DbValueType.Boolean or DbValueType.Decimal or DbValueType.Currency or DbValueType.VarNumeric => "NUMBER",
                DbValueType.DateTime or DbValueType.Date => "DATE",
                DbValueType.DateTime2 => "TIMESTAMP",
                DbValueType.DateTimeOffset => "TIMESTAMP WITH TIME ZONE",
                DbValueType.Time => "INTERVAL DAY TO SECOND",
                DbValueType.Double => "BINARY_DOUBLE",
                DbValueType.Single => "FLOAT",
                DbValueType.Guid => "RAW(16)",
                DbValueType.Binary => "BLOB",
                _ => "VARCHAR2(4000)"
            };
        }

        /// <summary>
        /// 将集合操作类型（UNION/UNION ALL/INTERSECT/EXCEPT）转换为数据库合法的 SQL 关键字。
        /// 子类可覆盖以提供数据库特定的关键字或语法差异。
        /// </summary>
        /// <param name="selectSetOperator">集合操作类型。</param>
        /// <returns>数据库合法的 SQL 关键字。</returns>
        /// <remarks>Oracle 不支持 EXCEPT 操作，使用 MINUS 替代。</remarks>
        public override string ToSetOperatorSql(SetOperator selectSetOperator)
        {
            return selectSetOperator == SetOperator.Except ? "MINUS" : base.ToSetOperatorSql(selectSetOperator);
        }

        /// <summary>
        /// Oracle 通过参数获取自增标识值（使用 RETURNING INTO 语法）。
        /// </summary>
        public override bool ReturnIdentityByParam => true;

        /// <summary>
        /// 批量更新语句中目标表的别名（语句形式为 MERGE INTO 表 t USING (...) s ON ...）。
        /// USING 子查询中的列直接使用真实列名，附加条件必须以别名 t 限定以消除歧义。
        /// </summary>
        public override string? BatchTargetTableAlias => "t";

        /// <summary>
        /// 批量插入时，如果标识列来源是序列或表达式，则自动将标识列添加到插入列和对应的值中。
        /// </summary>
        /// <param name="identityColumn">标识列或含有序列的列定义。</param>
        /// <param name="tableName">表名。</param>
        /// <param name="columns">插入列名部分。</param>
        /// <param name="valuesList">每个实体的占位符集合。</param>
        /// <returns>构建后的 SQL 语句。</returns>
        public override string BuildBatchIdentityInsertSql(ColumnDefinition identityColumn, string tableName, string columns, List<string> valuesList)
        {
            if (IdentitySource == OracleIdentitySourceType.Sequence || IdentitySource == OracleIdentitySourceType.Expression)
            {
                columns += "," + ToSqlName(identityColumn.Name!);
                string? identityValue = IdentitySource == OracleIdentitySourceType.Sequence
                    ? tableName + "_seq.nextval" : identityColumn.IdentityExpression;

                var sb = ValueStringBuilder.Create(2048);
                sb.Append("INSERT INTO ");
                sb.Append(ToSqlName(tableName));
                sb.Append(" (");
                sb.Append(columns);
                sb.Append(")\n");
                sb.Append("SELECT T.*, ");
                sb.Append(identityValue);
                sb.Append(" \nFROM(\n");
                for (int i = 0; i < valuesList.Count; i++)
                {
                    if (i > 0) sb.Append(" UNION ALL\n");
                    sb.Append(" SELECT ");
                    string values = valuesList[i];
                    if (values.StartsWith("(") && values.EndsWith(")"))
                    {
                        sb.Append(values.AsSpan(1, values.Length - 2));
                    }
                    else
                    {
                        sb.Append(values);
                    }
                    sb.Append(" FROM DUAL");
                }
                sb.Append(") T");
                string result = sb.ToString();
                sb.Dispose();
                return result;
            }
            else
                return base.BuildBatchIdentityInsertSql(identityColumn, tableName, columns, valuesList);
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
            if (IdentitySource == OracleIdentitySourceType.Sequence)
            {
                strColumns += "," + ToSqlName(identityColumn.Name!);
                strValues += "," + tableName + "_seq.nextval";
            }
            else if (IdentitySource == OracleIdentitySourceType.Expression)
            {
                strColumns += "," + ToSqlName(identityColumn.Name!);
                strValues += "," + identityColumn.IdentityExpression;
            }
            return $"INSERT INTO {ToSqlName(tableName)} \n({strColumns})\nVALUES ({strValues}) \nRETURNING {ToSqlName(identityColumn.Name!)} INTO {ToSqlParam(Constants.IdentityParamName)}";
        }

        /// <summary>
        /// 生成 Oracle 专用的批量插入 SQL 语句 (使用 SELECT UNION ALL)。
        /// </summary>
        /// <param name="tableName">目标表名。</param>
        /// <param name="columns">插入的列名集合（逗号分隔的 SQL 名称）。</param>
        /// <param name="valuesList">每个实体的占位符集合（例如 "(:p0,:p1,:p2)"）。</param>
        /// <returns>返回 Oracle 可执行的批量插入 SQL 字符串。</returns>
        public override string BuildBatchInsertSql(string tableName, string columns, List<string> valuesList)
        {
            if (valuesList == null || valuesList.Count == 0) return string.Empty;

            var sb = ValueStringBuilder.Create(2048);
            sb.Append("INSERT INTO ");
            sb.Append(ToSqlName(tableName));
            sb.Append(" (");
            sb.Append(columns);
            sb.Append(")\n");

            for (int i = 0; i < valuesList.Count; i++)
            {
                if (i > 0) sb.Append(" UNION ALL\n");
                sb.Append(" SELECT ");
                string values = valuesList[i];
                if (values.StartsWith("(") && values.EndsWith(")"))
                {
                    sb.Append(values.AsSpan(1, values.Length - 2));
                }
                else
                {
                    sb.Append(values);
                }
                sb.Append(" FROM DUAL");
            }
            string result = sb.ToString();
            sb.Dispose();
            return result;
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
        /// 将列名、表名等替换为数据库合法名称
        /// </summary>
        /// <param name="sql">sql语句</param>
        /// <returns></returns>
        public override string ReplaceSqlName(string sql)
        {
            return ReplaceSqlName(sql, '"', '"');
        }

        /// <summary>
        /// 将表名或字段名转换为 SQL 标识符格式（使用双引号包裹并转为大写）。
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
                sb.Append(char.ToUpperInvariant(simpleName[i]));
            }

            if (!hasQuote || simpleName[simpleName.Length - 1] != '"')
            {
                if (sb.AsSpan()[sb.Length - 1] != '"') sb.Append('"');
            }
        }

        /// <summary>
        /// 将原始名称转换为数据库参数形式（加冒号前缀）。
        /// </summary>
        /// <param name="nativeName">原始名称。</param>
        /// <returns>数据库参数。</returns>
        public override string ToSqlParam(string nativeName)
        {
            if (nativeName is null) throw new ArgumentNullException("nativeName");
            return $":{nativeName}";
        }

        /// <summary>
        /// 将通用名称转换为 Oracle 限定的参数名称。
        /// </summary>
        /// <param name="nativeName">通用名称。</param>
        /// <returns>参数名称。</returns>
        public override string ToParamName(string nativeName)
        {
            if (nativeName is null) throw new ArgumentNullException("nativeName");
            return nativeName;
        }

        /// <summary>
        /// 获取自增标识 SQL 片段。
        /// </summary>
        protected override string GetAutoIncrementSql(ColumnDefinition column) => IdentitySource == OracleIdentitySourceType.Identity ? $"GENERATED AS IDENTITY (START WITH {column.IdentityStart} INCREMENT BY {column.IdentityIncreasement})" : "";

        /// <summary>
        /// 获取 Oracle 列 type。
        /// </summary>
        protected override string GetSqlTypeDefinition(ColumnDefinition column)
        {
            var dbValueType = column.GetDbValueType(this);
            // 数组列在 Oracle 中回退为 CLOB（文本 JSON 存储）
            if (dbValueType.HasArray()) return "CLOB";
            if (dbValueType == DbValueType.Json || dbValueType == DbValueType.Jsonb) return "CLOB";
            // TimeSpan 使用 Oracle 原生间隔类型存储
            if (dbValueType == DbValueType.Time) return "INTERVAL DAY TO SECOND";
            // ToDbType 将 Guid 映射为 Binary 以便按字节写入，此处需显式生成 RAW(16)
            if (dbValueType == DbValueType.Guid) return "RAW(16)";
            if (dbValueType == DbValueType.DateTimeOffset) return "TIMESTAMP WITH TIME ZONE";

            var dbType = ToDbType(dbValueType);
            switch (dbType)
            {
                case DbType.String:
                case DbType.AnsiString:
                    if (column.Length <= 0) return "VARCHAR2(255)";
                    else if (column.Length <= 4000) return $"VARCHAR2({column.Length})";
                    else return "CLOB";
                case DbType.SByte:
                case DbType.Byte:
                case DbType.Int16:
                case DbType.Int32:
                case DbType.Int64:
                case DbType.UInt16:
                case DbType.UInt32:
                case DbType.UInt64:
                    return "NUMBER";
                case DbType.DateTime:
                    return "DATE";
                case DbType.Double:
                    return "BINARY_DOUBLE";
                case DbType.Boolean:
                    return "NUMBER(1)";
                default:
                    return base.GetSqlTypeDefinition(column);
            }
        }

        /// <summary>
        /// 将 Oracle 参数名转换为通用名称（去掉冒号前缀）。
        /// </summary>
        /// <param name="paramName">参数名称。</param>
        /// <returns>通用名称。</returns>
        public override string ToNativeName(string paramName)
        {
            if (paramName is null) throw new ArgumentNullException("paramName");
            return paramName.TrimStart(':');
        }

        /// <summary>
        /// 生成添加多个列的 SQL 语句。
        /// </summary>
        public override string BuildAddColumnsSql(string tableName, IEnumerable<ColumnDefinition> columns)
        {
            var colSqls = columns.Select(BuildAddColumnDefinitionSql).ToList();
            if (colSqls.Count == 0) return string.Empty;
            return $"ALTER TABLE {ToSqlName(tableName)} ADD ({string.Join(", ", colSqls)})";
        }

        /// <summary>
        /// 返回 Oracle 专用的 DEFAULT 值 SQL 字面量。
        /// 日期类型使用 Oracle 的 <c>TIMESTAMP '...'</c> 语法。
        /// </summary>
        public override string GetDefaultValueSql(ColumnDefinition column)
        {
            if (column.GetDbValueType(this) == DbValueType.Time)
                return "INTERVAL '0' DAY";
            var dbType = column.GetDbType(this);
            switch (dbType)
            {
                case DbType.DateTime:
                case DbType.DateTime2:
                case DbType.Date:
                    return "TIMESTAMP '1900-01-01 00:00:00'";
                default:
                    return base.GetDefaultValueSql(column);
            }
        }

        /// <summary>
        /// 生成 Oracle 专用的批量更新 SQL 语句（使用 MERGE 语句）。
        /// 针对 Oracle 优化：使用 MERGE 语句批量处理更新操作，提高性能。
        /// </summary>
        /// <param name="tableName">目标表名。</param>
        /// <param name="updatableColumns">可更新列集合。</param>
        /// <param name="keyColumns">主键列集合。</param>
        /// <param name="batchSize">批次大小。</param>
        /// <param name="constFilterSql">附加过滤条件的 SQL 片段，列名须以别名 t 限定；为 null 时表示无附加条件。</param>
        /// <returns>返回 Oracle 可执行的批量更新 SQL 字符串。</returns>
        public override string BuildBatchUpdateSql(string tableName, ColumnDefinition[] updatableColumns, ColumnDefinition[] keyColumns, int batchSize, string? constFilterSql)
        {
            if (batchSize <= 0) throw new ArgumentOutOfRangeException(nameof(batchSize), "Batch size must be greater than 0");
            if (keyColumns.Length == 0) throw new ArgumentException("At least one key column is required", nameof(keyColumns));
            if (updatableColumns.Length == 0) throw new ArgumentException("At least one updatable column is required", nameof(updatableColumns));


            int paramsPerRecord = updatableColumns.Length + keyColumns.Length;
            var sb = ValueStringBuilder.Create(128 + paramsPerRecord * batchSize * 16);

            // 构建 MERGE INTO 语句
            sb.Append("MERGE INTO ");
            sb.Append(ToSqlName(tableName));
            sb.Append(" t\n");

            // 构建 USING 子句
            sb.Append("USING (\n");

            for (int b = 0; b < batchSize; b++)
            {
                if (b > 0) sb.Append("    UNION ALL\n");
                sb.Append("    SELECT ");

                // 添加主键列的参数
                for (int k = 0; k < keyColumns.Length; k++)
                {
                    if (k > 0) sb.Append(", ");                    
                    string keyParam = ":" + (b * paramsPerRecord + updatableColumns.Length + k);
                    sb.Append(keyParam);
                    sb.Append(" AS ");
                    sb.Append(ToSqlName(keyColumns[k].Name!));
                }

                // 添加可更新列的参数
                for (int i = 0; i < updatableColumns.Length; i++)
                {
                    sb.Append(", ");
                    string valParam = ":" + (b * paramsPerRecord + i);
                    sb.Append(valParam);
                    sb.Append(" AS ");
                    sb.Append(ToSqlName(updatableColumns[i].Name!));
                }
                sb.Append(" FROM DUAL\n");
            }

            sb.Append(") s\n");

            // 构建 ON 子句
            sb.Append("ON (");
            for (int k = 0; k < keyColumns.Length; k++)
            {
                if (k > 0) sb.Append(" AND ");
                sb.Append("t.");
                sb.Append(ToSqlName(keyColumns[k].Name!));
                sb.Append(" = s.");
                sb.Append(ToSqlName(keyColumns[k].Name!));
            }
            
            sb.Append(")\n");

            // 构建 WHEN MATCHED THEN UPDATE SET 子句
            sb.Append("WHEN MATCHED THEN\n");
            sb.Append("    UPDATE SET ");
            for (int i = 0; i < updatableColumns.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append("t.");
                sb.Append(ToSqlName(updatableColumns[i].Name!));
                sb.Append(" = s.");
                sb.Append(ToSqlName(updatableColumns[i].Name!));
            }

            // 附加过滤条件与主键条件同在 ON 上，只有匹配的行才会被更新
            if (!String.IsNullOrEmpty(constFilterSql))
            {
                sb.Append("\nWHERE ");
                sb.Append(constFilterSql);
            }

            string result = sb.ToString();
            sb.Dispose();
            return result;
        }
    }

    /// <summary>
    /// Oracle 标识列（自增值）来源类型。
    /// </summary>
    public enum OracleIdentitySourceType
    {
        /// <summary>
        /// 使用 Identity 字段 (Oracle 12c+)。
        /// </summary>
        Identity,
        /// <summary>
        /// 使用序列 (Sequence)。
        /// </summary>
        Sequence,
        /// <summary>
        /// 使用 SQL 表达式。
        /// </summary>
        Expression
    }
}
