using LiteOrm.Common;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text;

namespace LiteOrm
{
    /// <summary>
    /// LiteOrm SQL 函数初始化器，用于注册各个数据库的 SQL 函数处理器。
    /// 通过静态构造函数在首次访问时自动注册函数映射，支持 SqlBuilder 的动态 SQL 生成。
    /// </summary>
    /// <remarks>
    /// 调用 <see cref="Initialize"/> 方法可显式触发静态构造函数，确保函数映射在应用启动时完成注册。
    /// 静态构造函数只会执行一次，因此多次调用 <see cref="Initialize"/> 是安全的。
    /// </remarks>
    public static class LiteOrmSqlFunctionInitializer
    {
        /// <summary>
        /// 静态构造函数，在首次访问类时自动注册所有 SQL 函数映射。
        /// </summary>
        static LiteOrmSqlFunctionInitializer()
        {
            RegisterSqlFunctions();
        }

        /// <summary>
        /// 触发静态构造函数以注册 SQL 函数映射。可在应用启动时调用以确保函数映射已注册。
        /// 多次调用是安全的——静态构造函数只会执行一次。
        /// </summary>
        public static void Initialize() { }

        /// <summary>
        /// 注册各数据库的 SQL 函数处理器映射。
        /// </summary>
        private static void RegisterSqlFunctions()
        {
            RegisterBaseSqlFunctions(SqlBuilder.Instance);
            RegisterSQLiteFunctions(SQLiteBuilder.Instance);
            RegisterMySqlFunctions(MySqlBuilder.Instance);
            RegisterOracleFunctions(OracleBuilder.Instance);
            RegisterPostgreSqlFunctions(PostgreSqlBuilder.Instance);
            RegisterSqlServerFunctions(SqlServerBuilder.Instance);
        }

        private static void RegisterBaseSqlFunctions(SqlBuilder sqlBuilder)
        {
            // 注册 SQL 危险关键字为不可用，预防潜在风险，直接抛出异常提示用户。如确定需要使用，请自行重新注册自定义函数映射。
            sqlBuilder.RegisterFunctionSqlHandler(Constants.ExcludedSqlNames, (ref outSql, expr, context) => throw new NotSupportedException($"Function '{expr.FunctionName}' is not supported. You must register it manually if it is absolutely necessary."));
            // 注册通用的 SQL 映射
            sqlBuilder.RegisterFunctionSqlHandler("Now", (ref outSql, expr, context) => outSql.Append("CURRENT_TIMESTAMP"));
            sqlBuilder.RegisterFunctionSqlHandler("Today", (ref outSql, expr, context) => outSql.Append("CURRENT_DATE"));
            sqlBuilder.RegisterFunctionSqlHandler("CAST", (ref outSql, expr, context) =>
            {
                outSql.Append("CAST(");
                expr.Args[0].ToSql(ref outSql, context);
                outSql.Append(" AS ");
                if (expr.Args.Count > 1 && expr.Args[1] is ValueExpr typeExpr && typeExpr.Value is DbValueType dbType)
                {
                    // 类型名映射是方言构建器自身的扩展点，处理器只会由 SqlBuilder.BuildFunctionSql 调用，故此处按 SqlBuilder 取用
                    outSql.Append(((SqlBuilder)context.SqlBuilder).GetSqlTypeName(dbType));
                }
                else if (expr.Args.Count > 1)
                {
                    expr.Args[1].ToSql(ref outSql, context);
                }
                outSql.Append(")");
            });
            sqlBuilder.RegisterFunctionSqlHandler(["DateDiffDays", "DateDiffHours", "DateDiffMinutes", "DateDiffSeconds", "DateDiffMilliseconds"], (ref outSql, expr, context) =>
            {
                Expr.Func(expr.FunctionName!.Replace("DateDiff", "Total"), expr.Args[0] - expr.Args[1]).ToSql(ref outSql, context);
            });
            sqlBuilder.RegisterFunctionSqlHandler("CASE", (ref outSql, expr, context) =>
            {
                outSql.Append("CASE");
                for (int i = 0; i < expr.Args.Count - 1; i += 2)
                {
                    outSql.Append(" WHEN ");
                    expr.Args[i].ToSql(ref outSql, context);
                    outSql.Append(" THEN ");
                    expr.Args[i + 1].ToSql(ref outSql, context);
                }
                if (expr.Args.Count % 2 == 1)
                {
                    outSql.Append(" ELSE ");
                    expr.Args.Last().ToSql(ref outSql, context);
                }
                outSql.Append(" END");
            });
            sqlBuilder.RegisterFunctionSqlHandler("Over", (ref outSql, expr, context) =>
            {
                // 处理 OVER 函数，支持窗口函数的 SQL 生成
                // 窗口函数格式：FunctionName(args) OVER (partition by ... order by ...)
                expr.Args[0].ToSql(ref outSql, context);
                if (expr.Args.Count > 1)
                {
                    outSql.Append(" OVER (");
                    int begin = outSql.Length;
                    outSql.Append("PARTITION BY ");
                    int cur = outSql.Length;
                    expr.Args[1].ToSql(ref outSql, context);
                    if (outSql.Length == cur)
                    {
                        // 如果没有生成任何内容，说明没有 PARTITION BY
                        outSql.Length = begin;
                    }
                    if (expr.Args.Count > 2)
                    {
                        if (outSql.Length > begin)
                        {
                            begin = outSql.Length;
                            outSql.Append(" ");
                        }
                        outSql.Append("ORDER BY ");
                        cur = outSql.Length;
                        expr.Args[2].ToSql(ref outSql, context);
                        if (outSql.Length == cur)
                        {
                            // 如果没有生成任何内容，说明没有 ORDER BY
                            outSql.Length = begin;
                        }
                        if (expr.Args.Count > 3)
                        {
                            if (outSql.Length == begin) throw new InvalidOperationException("Cannot have frame_clause arguments for OVER function when there is no ORDER BY clause.");
                            outSql.Append(" ");
                            outSql.Append(expr.Args[3].ToSql(context));
                        }
                    }
                    outSql.Append(')');
                }
            });
            sqlBuilder.RegisterFunctionSqlHandler(["RowsBetween", "RangeBetween"], (ref outSql, expr, context) =>
            {
                if (expr.Args.Count == 0) throw new ArgumentException("At least one argument is required for RowsBetween/RangeBetween function.");
                if ("RowsBetween".Equals(expr.FunctionName, StringComparison.OrdinalIgnoreCase))
                    outSql.Append("ROWS ");
                else
                    outSql.Append("RANGE ");
                if (expr.Args.Count == 1)
                {
                    int? pos = expr.Args[0] switch
                    {
                        ValueExpr vte when vte.Value is int intValue => intValue,
                        _ => null!
                    };
                    if (pos == null)
                        outSql.Append(expr.Args[0].ToSql(context));
                    else if (pos < 0)
                        outSql.Append($"{-pos} PRECEDING");
                    else if (pos > 0)
                        outSql.Append($"{pos} FOLLOWING");
                    else
                        outSql.Append("CURRENT ROW");
                }
                else
                {
                    outSql.Append("BETWEEN ");
                    int? begin = expr.Args[0] switch
                    {
                        ValueExpr vte when vte.Value is int intValue => intValue,
                        _ => null!
                    };
                    int? end = expr.Args[1] switch
                    {
                        ValueExpr vte when vte.Value is int intValue => intValue,
                        _ => null!
                    };
                    if (begin == null)
                        outSql.Append("UNBOUNDED PRECEDING");
                    else if (begin < 0)
                        outSql.Append($"{-begin} PRECEDING");
                    else if (begin > 0)
                        outSql.Append($"{begin} FOLLOWING");
                    else
                        outSql.Append("CURRENT ROW");
                    outSql.Append(" AND ");
                    if (end == null)
                        outSql.Append("UNBOUNDED FOLLOWING");
                    else if (end < 0)
                        outSql.Append($"{-end} PRECEDING");
                    else if (end > 0)
                        outSql.Append($"{end} FOLLOWING");
                    else
                        outSql.Append("CURRENT ROW");
                }
            });
            // 额外处理 IndexOf 和 Substring，支持 C# 到 SQL 的索引转换 (0-based -> 1-based)
            sqlBuilder.RegisterFunctionSqlHandler("IndexOf", (ref outSql, expr, context) =>
            {
                if (expr.Args.Count > 2)
                    outSql.Append($"INSTR({expr.Args[0].ToSql(context)}, {expr.Args[1].ToSql(context)}, {expr.Args[2].ToSql(context)}+1)-1");
                else
                    outSql.Append($"INSTR({expr.Args[0].ToSql(context)}, {expr.Args[1].ToSql(context)})-1");
            });
            sqlBuilder.RegisterFunctionSqlHandler("Substring", (ref outSql, expr, context) =>
            {
                if (expr.Args.Count > 2)
                    outSql.Append($"SUBSTR({expr.Args[0].ToSql(context)}, {expr.Args[1].ToSql(context)}+1, {expr.Args[2].ToSql(context)})");
                else
                    outSql.Append($"SUBSTR({expr.Args[0].ToSql(context)}, {expr.Args[1].ToSql(context)}+1)");
            });
            sqlBuilder.RegisterFunctionSqlHandler("Trim", (ref outSql, expr, context) =>
            {
                if (expr.Args.Count == 1)
                    outSql.Append($"TRIM({expr.Args[0].ToSql(context)})");
                else
                    outSql.Append($"TRIM(BOTH {expr.Args[1].ToSql(context)} FROM {expr.Args[0].ToSql(context)})");
            });
            sqlBuilder.RegisterFunctionSqlHandler("TrimStart", (ref outSql, expr, context) =>
            {
                if (expr.Args.Count == 1)
                    outSql.Append($"LTRIM({expr.Args[0].ToSql(context)})");
                else
                    outSql.Append($"LTRIM({expr.Args[0].ToSql(context)}, {expr.Args[1].ToSql(context)})");
            });
            sqlBuilder.RegisterFunctionSqlHandler("TrimEnd", (ref outSql, expr, context) =>
            {
                if (expr.Args.Count == 1)
                    outSql.Append($"RTRIM({expr.Args[0].ToSql(context)})");
                else
                    outSql.Append($"RTRIM({expr.Args[0].ToSql(context)}, {expr.Args[1].ToSql(context)})");
            });
            sqlBuilder.RegisterFunctionSqlHandler("Remove", (ref outSql, expr, context) =>
                outSql.Append($"LEFT({expr.Args[0].ToSql(context)}, {expr.Args[1].ToSql(context)})"));
            sqlBuilder.RegisterFunctionSqlHandler(new[] { "REGEXP_LIKE", "REGEXP_REPLACE", "REGEXP_INSTR", "REGEXP_SUBSTR", "REGEXP_COUNT" });
            sqlBuilder.RegisterSimpleFunctionSqlHandler("Char", (ref outSql, functionName, arguments) =>
                outSql.Append($"CHAR({string.Join(", ", arguments)})"));
            sqlBuilder.RegisterSimpleFunctionSqlHandler("ToLower", (ref outSql, functionName, arguments) =>
                outSql.Append($"LOWER({string.Join(", ", arguments)})"));
            sqlBuilder.RegisterSimpleFunctionSqlHandler("ToUpper", (ref outSql, functionName, arguments) =>
                outSql.Append($"UPPER({string.Join(", ", arguments)})"));
            sqlBuilder.RegisterSimpleFunctionSqlHandler("Pow", (ref outSql, functionName, arguments) =>
                outSql.Append($"POWER({string.Join(", ", arguments)})"));
            sqlBuilder.RegisterSimpleFunctionSqlHandler("Ceiling", (ref outSql, functionName, arguments) =>
                outSql.Append($"CEILING({string.Join(", ", arguments)})"));
            sqlBuilder.RegisterSimpleFunctionSqlHandler("Truncate", (ref outSql, functionName, arguments) =>
                outSql.Append($"TRUNCATE({string.Join(", ", arguments)},0)"));
            sqlBuilder.RegisterSimpleFunctionSqlHandler("Concat", (ref outSql, functionName, arguments) =>
                outSql.Append($"CONCAT({string.Join(", ", arguments)})"));
            sqlBuilder.RegisterFunctionSqlHandler("Max", (ref outSql, expr, context) =>
            {
                outSql.Append(expr.IsAggregate ? "MAX(" : "GREATEST(");
                for (int i = 0; i < expr.Args.Count; i++)
                {
                    if (i > 0) outSql.Append(", ");
                    expr.Args[i].ToSql(ref outSql, context);
                }
                outSql.Append(")");
            });
            sqlBuilder.RegisterFunctionSqlHandler("Min", (ref outSql, expr, context) =>
            {
                outSql.Append(expr.IsAggregate ? "MIN(" : "LEAST(");
                for (int i = 0; i < expr.Args.Count; i++)
                {
                    if (i > 0) outSql.Append(", ");
                    expr.Args[i].ToSql(ref outSql, context);
                }
                outSql.Append(")");
            });
            sqlBuilder.RegisterFunctionSqlHandler("StringAgg", (ref outSql, expr, context) =>
            {
                // LISTAGG(expr, separator) WITHIN GROUP (ORDER BY ...)
                // 与窗口函数一致：先输出聚合函数本身，再按需追加 WITHIN GROUP 子句，
                // 这样配合 Over 处理器即可生成 LISTAGG(...) WITHIN GROUP (...) OVER (...)
                outSql.Append("LISTAGG(");
                expr.Args[0].ToSql(ref outSql, context);
                if (expr.Args.Count > 1)
                {
                    outSql.Append(", ");
                    expr.Args[1].ToSql(ref outSql, context);
                }
                outSql.Append(')');
                if (expr.Args.Count > 2)
                {
                    int begin = outSql.Length;
                    outSql.Append(" WITHIN GROUP (ORDER BY ");
                    int cur = outSql.Length;
                    expr.Args[2].ToSql(ref outSql, context);
                    if (outSql.Length == cur)
                    {
                        // 没有排序项时不输出 WITHIN GROUP 子句
                        outSql.Length = begin;
                    }
                    else
                    {
                        outSql.Append(')');
                    }
                }
            });
        }
        private static void RegisterSQLiteFunctions(SQLiteBuilder sqliteBuilder)
        {
            sqliteBuilder.RegisterFunctionSqlHandler("Now", (ref outSql, expr, context) => outSql.Append("datetime('now', 'localtime')"));
            sqliteBuilder.RegisterFunctionSqlHandler("Today", (ref outSql, expr, context) => outSql.Append("date('now', 'localtime')"));

            sqliteBuilder.RegisterFunctionSqlHandler(["AddSeconds", "AddMinutes", "AddHours", "AddDays", "AddMonths", "AddYears"],
                (ref outSql, expr, context) =>
                    // 使用 strftime 保留时间部分并维持 yyyy-MM-dd HH:mm:ss.fff 存储格式，避免 DATE() 截断到当天 0 点
                    outSql.Append($"strftime('%Y-%m-%d %H:%M:%f', {expr.Args[0].ToSql(context)}, CAST({expr.Args[1].ToSql(context)} AS TEXT)||' {expr.FunctionName!.Substring(3).ToLower()}')"));
            sqliteBuilder.RegisterFunctionSqlHandler(["DateDiffMilliseconds", "DateDiffSeconds", "DateDiffMinutes", "DateDiffHours", "DateDiffDays"], (ref outSql, expr, context) =>
            {
                var e = $"julianday({expr.Args[0].ToSql(context)}) - julianday({expr.Args[1].ToSql(context)})";
                outSql.Append(expr.FunctionName switch
                {
                    "DateDiffDays" => $"({e})",
                    "DateDiffHours" => $"(({e}) * 24.0)",
                    "DateDiffMinutes" => $"(({e}) * 1440.0)",
                    "DateDiffSeconds" => $"(({e}) * 86400.0)",
                    "DateDiffMilliseconds" => $"(({e}) * 86400000.0)",
                    _ => $"({e})"
                });
            });
            sqliteBuilder.RegisterFunctionSqlHandler(["TotalSeconds", "TotalDays", "TotalHours", "TotalMinutes", "TotalMilliseconds"],
                (ref outSql, expr, context) =>
                {
                    var e = expr.Args[0].ToSql(context);
                    // TimeSpan 以 "c" 格式文本存储：[-][d.]hh:mm:ss[.fffffff]。
                    // SQLite 的 julianday 无法直接解析负号与天数前缀，先拆出符号/天数/时间部分再换算为总秒数。
                    string firstColon = $"instr({e},':')";
                    string dotBeforeColon = $"instr(substr({e},1,{firstColon}),'.')";
                    string sign = $"(CASE WHEN substr({e},1,1)='-' THEN -1 ELSE 1 END)";
                    string dayStart = $"(CASE WHEN substr({e},1,1)='-' THEN 2 ELSE 1 END)";
                    string days = $"(CASE WHEN {dotBeforeColon}>0 THEN CAST(substr({e},{dayStart},{dotBeforeColon}-{dayStart}) AS INTEGER) ELSE 0 END)";
                    string timePart = $"(CASE WHEN {dotBeforeColon}>0 THEN substr({e},{dotBeforeColon}+1) WHEN substr({e},1,1)='-' THEN substr({e},2) ELSE {e} END)";
                    string totalSeconds = $"({sign} * ({days} * 86400.0 + (julianday('2000-01-01 ' || {timePart}) - julianday('2000-01-01')) * 86400.0))";
                    outSql.Append(expr.FunctionName switch
                    {
                        "TotalDays" => $"({totalSeconds} / 86400.0)",
                        "TotalHours" => $"({totalSeconds} / 3600.0)",
                        "TotalMinutes" => $"({totalSeconds} / 60.0)",
                        "TotalSeconds" => totalSeconds,
                        "TotalMilliseconds" => $"({totalSeconds} * 1000.0)",
                        _ => e
                    });
                });
            sqliteBuilder.RegisterFunctionSqlHandler("Format", (ref outSql, expr, context) =>
            {
                string valueSql = expr.Args[0].ToSql(context);
                if (expr.Args[1] is ValueExpr ve && ve.Value is string s)
                {
                    AppendSqliteFormatSql(ref outSql, valueSql, s);
                }
                else
                {
                    outSql.Append("strftime(");
                    expr.Args[1].ToSql(ref outSql, context);
                    outSql.Append(", ");
                    outSql.Append(valueSql);
                    outSql.Append(')');
                }
            });
            sqliteBuilder.RegisterFunctionSqlHandler("Concat", (ref outSql, expr, context) =>
            {
                for (int i = 0; i < expr.Args.Count; i++)
                {
                    if (i > 0) outSql.Append("||");
                    expr.Args[i].ToSql(ref outSql, context);
                }
            });
            sqliteBuilder.RegisterFunctionSqlHandler("StringAgg", (ref outSql, expr, context) =>
            {
                // SQLite 使用 group_concat(expr, separator ORDER BY ...)
                outSql.Append("group_concat(");
                expr.Args[0].ToSql(ref outSql, context);
                if (expr.Args.Count > 1)
                {
                    outSql.Append(", ");
                    expr.Args[1].ToSql(ref outSql, context);
                }
                if (expr.Args.Count > 2)
                {
                    int begin = outSql.Length;
                    outSql.Append(" ORDER BY ");
                    int cur = outSql.Length;
                    expr.Args[2].ToSql(ref outSql, context);
                    if (outSql.Length == cur) outSql.Length = begin;
                }
                outSql.Append(')');
            });
            sqliteBuilder.RegisterSimpleFunctionSqlHandler("Max", (ref outSql, functionName, arguments) =>
                outSql.Append($"max({string.Join(", ", arguments)})"));
            sqliteBuilder.RegisterSimpleFunctionSqlHandler("Min", (ref outSql, functionName, arguments) =>
                outSql.Append($"min({string.Join(", ", arguments)})"));
            // SQLite JSON 函数
            sqliteBuilder.RegisterSimpleFunctionSqlHandler("JsonExtract", (ref outSql, functionName, arguments) =>
                outSql.Append($"json_extract({string.Join(", ", arguments)})"));
            sqliteBuilder.RegisterSimpleFunctionSqlHandler("JsonValue", (ref outSql, functionName, arguments) =>
                outSql.Append($"json_extract({string.Join(", ", arguments)})"));
            sqliteBuilder.RegisterSimpleFunctionSqlHandler("JsonQuery", (ref outSql, functionName, arguments) =>
                outSql.Append($"json_extract({string.Join(", ", arguments)})"));
            sqliteBuilder.RegisterSimpleFunctionSqlHandler("JsonObject", (ref outSql, functionName, arguments) =>
                outSql.Append($"json_object({string.Join(", ", arguments)})"));
            sqliteBuilder.RegisterSimpleFunctionSqlHandler("JsonArray", (ref outSql, functionName, arguments) =>
                outSql.Append($"json_array({string.Join(", ", arguments)})"));
            sqliteBuilder.RegisterSimpleFunctionSqlHandler("IsJson", (ref outSql, functionName, arguments) =>
                outSql.Append($"json_valid({string.Join(", ", arguments)})"));
        }

        private static void RegisterMySqlFunctions(MySqlBuilder mySqlBuilder)
        {
            mySqlBuilder.RegisterFunctionSqlHandler("Now", (ref outSql, expr, context) =>
                outSql.Append("NOW()"));
            mySqlBuilder.RegisterFunctionSqlHandler("Today", (ref outSql, expr, context) =>
                outSql.Append("CURDATE()"));
            // MySQL 使用 REGEXP 运算符进行正则匹配（无 REGEXP_LIKE 函数）
            mySqlBuilder.RegisterFunctionSqlHandler("REGEXP_LIKE", (ref outSql, expr, context) =>
            {
                expr.Args[0].ToSql(ref outSql, context);
                outSql.Append(" REGEXP ");
                expr.Args[1].ToSql(ref outSql, context);
            });
            mySqlBuilder.RegisterFunctionSqlHandler("LENGTH", (ref outSql, expr, context) =>
                outSql.Append($"CHAR_LENGTH({expr.Args[0].ToSql(context)})"));
            mySqlBuilder.RegisterFunctionSqlHandler(["AddSeconds", "AddMinutes", "AddHours", "AddDays", "AddMonths", "AddYears"],
                (ref outSql, expr, context) =>
                    outSql.Append($"DATE_ADD({expr.Args[0].ToSql(context)}, INTERVAL {expr.Args[1].ToSql(context)} {expr.FunctionName!.Substring(3).ToUpper().TrimEnd('S')})"));
            mySqlBuilder.RegisterFunctionSqlHandler(["DateDiffSeconds", "DateDiffDays", "DateDiffHours", "DateDiffMinutes"], (ref outSql, expr, context) =>
                outSql.Append($"TIMESTAMPDIFF({expr.FunctionName!.Substring(8).ToUpper().TrimEnd('S')}, {expr.Args[1].ToSql(context)}, {expr.Args[0].ToSql(context)})"));
            mySqlBuilder.RegisterFunctionSqlHandler(["DateDiffMilliseconds"], (ref outSql, expr, context) =>
                 outSql.Append($"(TIMESTAMPDIFF(MICROSECOND, {expr.Args[1].ToSql(context)}, {expr.Args[0].ToSql(context)}) / 1000.0)"));
            mySqlBuilder.RegisterFunctionSqlHandler(["TotalSeconds", "TotalDays", "TotalHours", "TotalMinutes", "TotalMilliseconds"],
                (ref outSql, expr, context) =>
                {
                    var e = expr.Args[0].ToSql(context);
                    outSql.Append(expr.FunctionName switch
                    {
                        "TotalDays" => $"(TIME_TO_SEC({e}) / 86400.0)",
                        "TotalHours" => $"(TIME_TO_SEC({e}) / 3600.0)",
                        "TotalMinutes" => $"(TIME_TO_SEC({e}) / 60.0)",
                        "TotalSeconds" => $"(TIME_TO_SEC({e}) * 1.0)",
                        "TotalMilliseconds" => $"(TIME_TO_SEC({e}) * 1000.0)",
                        _ => e
                    });
                });
            mySqlBuilder.RegisterFunctionSqlHandler("Format", (ref outSql, expr, context) =>
            {
                outSql.Append("DATE_FORMAT(");
                expr.Args[0].ToSql(ref outSql, context);
                outSql.Append(", ");
                if (expr.Args[1] is ValueExpr ve && ve.Value is string s)
                {
                    outSql.Append('\'');
                    ConvertFormat(s, ref outSql, static (c, count) => c switch
                    {
                        'y' => count >= 4 ? "%Y" : "%y",
                        'M' => count >= 4 ? "%M" : count == 3 ? "%b" : count == 2 ? "%m" : "%c",
                        'd' => count >= 4 ? "%W" : count == 3 ? "%a" : count == 2 ? "%d" : "%e",
                        'H' => count >= 2 ? "%H" : "%k",
                        'h' => count >= 2 ? "%h" : "%l",
                        'm' => "%i",
                        's' => "%S",
                        'f' => "%f",
                        't' => "%p",
                        _ => null!
                    });
                    outSql.Append('\'');
                }
                else
                    expr.Args[1].ToSql(ref outSql, context);
                outSql.Append(')');
            });
            // MySQL JSON 函数
            mySqlBuilder.RegisterSimpleFunctionSqlHandler("JsonExtract", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_EXTRACT({string.Join(", ", arguments)})"));
            mySqlBuilder.RegisterSimpleFunctionSqlHandler("JsonValue", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_UNQUOTE(JSON_EXTRACT({string.Join(", ", arguments)}))"));
            mySqlBuilder.RegisterSimpleFunctionSqlHandler("JsonQuery", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_EXTRACT({string.Join(", ", arguments)})"));
            mySqlBuilder.RegisterSimpleFunctionSqlHandler("JsonContains", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_CONTAINS({string.Join(", ", arguments)})"));
            mySqlBuilder.RegisterSimpleFunctionSqlHandler("JsonObject", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_OBJECT({string.Join(", ", arguments)})"));
            mySqlBuilder.RegisterSimpleFunctionSqlHandler("JsonArray", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_ARRAY({string.Join(", ", arguments)})"));
            mySqlBuilder.RegisterSimpleFunctionSqlHandler("IsJson", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_VALID({string.Join(", ", arguments)})"));
            mySqlBuilder.RegisterFunctionSqlHandler("StringAgg", (ref outSql, expr, context) =>
            {
                // MySQL 使用 GROUP_CONCAT(expr ORDER BY ... SEPARATOR ...)
                outSql.Append("GROUP_CONCAT(");
                expr.Args[0].ToSql(ref outSql, context);
                if (expr.Args.Count > 2)
                {
                    int begin = outSql.Length;
                    outSql.Append(" ORDER BY ");
                    int cur = outSql.Length;
                    expr.Args[2].ToSql(ref outSql, context);
                    if (outSql.Length == cur) outSql.Length = begin;
                }
                if (expr.Args.Count > 1)
                {
                    outSql.Append(" SEPARATOR ");
                    expr.Args[1].ToSql(ref outSql, context);
                }
                outSql.Append(')');
            });
        }

        private static void RegisterOracleFunctions(OracleBuilder oracleBuilder)
        {
            oracleBuilder.RegisterFunctionSqlHandler("Now", (ref outSql, expr, context) =>
                outSql.Append("sysdate"));
            oracleBuilder.RegisterFunctionSqlHandler("Today", (ref outSql, expr, context) =>
                outSql.Append("trunc(sysdate)"));
            oracleBuilder.RegisterSimpleFunctionSqlHandler("Char", (ref outSql, functionName, arguments) =>
                outSql.Append($"CHR({string.Join(", ", arguments)})"));
            oracleBuilder.RegisterSimpleFunctionSqlHandler("Ceiling", (ref outSql, functionName, arguments) =>
                outSql.Append($"CEIL({string.Join(", ", arguments)})"));
            oracleBuilder.RegisterSimpleFunctionSqlHandler("Log", (ref outSql, functionName, arguments) =>
                outSql.Append($"LN({string.Join(", ", arguments)})"));
            oracleBuilder.RegisterFunctionSqlHandler("Log10", (ref outSql, expr, context) =>
            {
                outSql.Append("LOG(10,");
                expr.Args[0].ToSql(ref outSql, context);
                outSql.Append(")");
            });
            oracleBuilder.RegisterSimpleFunctionSqlHandler("Truncate", (ref outSql, functionName, arguments) =>
                outSql.Append($"TRUNC({string.Join(", ", arguments)})"));
            oracleBuilder.RegisterFunctionSqlHandler("Concat", (ref outSql, expr, context) =>
            {
                for (int i = 0; i < expr.Args.Count; i++)
                {
                    if (i > 0) outSql.Append("||");
                    expr.Args[i].ToSql(ref outSql, context);
                }
            });
            oracleBuilder.RegisterFunctionSqlHandler(["AddSeconds", "AddMinutes", "AddHours", "AddDays"],
                (ref outSql, expr, context) =>
                    outSql.Append($"({expr.Args[0].ToSql(context)} + NUMTODSINTERVAL({expr.Args[1].ToSql(context)}, '{expr.FunctionName!.Substring(3).ToUpper().TrimEnd('S')}'))"));
            oracleBuilder.RegisterFunctionSqlHandler(["AddMonths", "AddYears"],
                (ref outSql, expr, context) =>
                    outSql.Append($"({expr.Args[0].ToSql(context)} + NUMTOYMINTERVAL({expr.Args[1].ToSql(context)}, '{expr.FunctionName!.Substring(3).ToUpper().TrimEnd('S')}'))"));
            // Oracle 没有直接的 DateDiff 函数，可以通过 (end - start) 来计算日期差，再根据需要转换为其他单位，默认 SqlBuilder 已实现，无需重复注册
            oracleBuilder.RegisterFunctionSqlHandler(["DateDiffDays", "DateDiffHours", "DateDiffMinutes", "DateDiffSeconds", "DateDiffMilliseconds"],
                (ref outSql, expr, context) =>
                {
                    var e0 = expr.Args[0].ToSql(context);
                    var e1 = expr.Args[1].ToSql(context);
                    var daysExpr = $"({e0} - {e1})";
                    outSql.Append(expr.FunctionName switch
                    {
                        "DateDiffDays" => daysExpr,
                        "DateDiffHours" => $"({daysExpr} * 24)",
                        "DateDiffMinutes" => $"({daysExpr} * 1440)",
                        "DateDiffSeconds" => $"({daysExpr} * 86400)",
                        "DateDiffMilliseconds" => $"({daysExpr} * 86400000)",
                        _ => daysExpr
                    });
                });
            oracleBuilder.RegisterFunctionSqlHandler(["TotalSeconds", "TotalDays", "TotalHours", "TotalMinutes", "TotalMilliseconds"],
                (ref outSql, expr, context) =>
                {
                    var e = expr.Args[0].ToSql(context);
                    // TimeSpan 存储为 INTERVAL DAY TO SECOND，直接用 EXTRACT 拆解天/时/分/秒
                    var totalSec = $"((EXTRACT(DAY FROM {e}) * 86400 + EXTRACT(HOUR FROM {e}) * 3600 + EXTRACT(MINUTE FROM {e}) * 60 + EXTRACT(SECOND FROM {e})))";
                    outSql.Append(expr.FunctionName switch
                    {
                        "TotalDays" => $"({totalSec} / 86400.0)",
                        "TotalHours" => $"({totalSec} / 3600.0)",
                        "TotalMinutes" => $"({totalSec} / 60.0)",
                        "TotalSeconds" => totalSec,
                        "TotalMilliseconds" => $"({totalSec} * 1000.0)",
                        _ => e
                    });
                });
            oracleBuilder.RegisterFunctionSqlHandler("Format", (ref outSql, expr, context) =>
            {
                outSql.Append("TO_CHAR(");
                expr.Args[0].ToSql(ref outSql, context);
                outSql.Append(", ");
                if (expr.Args[1] is ValueExpr ve && ve.Value is string s)
                {
                    outSql.Append('\'');
                    ConvertFormat(s, ref outSql, static (c, count) => c switch
                    {
                        'y' => count >= 4 ? "YYYY" : "YY",
                        'M' => count >= 4 ? "MONTH" : count == 3 ? "MON" : "MM",
                        'd' => count >= 4 ? "DAY" : count == 3 ? "DY" : "DD",
                        'H' => "HH24",
                        'h' => "HH12",
                        'm' => "MI",
                        's' => "SS",
                        'f' => "FF3",
                        't' => "AM",
                        _ => null!
                    }, '"');
                    outSql.Append('\'');
                }
                else
                    expr.Args[1].ToSql(ref outSql, context);
                outSql.Append(')');
            });
            // Oracle JSON 函数
            oracleBuilder.RegisterSimpleFunctionSqlHandler("JsonExtract", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_QUERY({string.Join(", ", arguments)})"));
            oracleBuilder.RegisterSimpleFunctionSqlHandler("JsonValue", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_VALUE({string.Join(", ", arguments)})"));
            oracleBuilder.RegisterSimpleFunctionSqlHandler("JsonQuery", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_QUERY({string.Join(", ", arguments)})"));
            oracleBuilder.RegisterSimpleFunctionSqlHandler("JsonObject", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_OBJECT({string.Join(", ", arguments)})"));
            oracleBuilder.RegisterSimpleFunctionSqlHandler("JsonArray", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_ARRAY({string.Join(", ", arguments)})"));
            oracleBuilder.RegisterSimpleFunctionSqlHandler("IsJson", (ref outSql, functionName, arguments) =>
                outSql.Append($"({string.Join(", ", arguments)} IS JSON)"));
        }

        private static void RegisterPostgreSqlFunctions(PostgreSqlBuilder postgreSqlBuilder)
        {
            postgreSqlBuilder.RegisterFunctionSqlHandler("Now", (ref outSql, expr, context) =>
                outSql.Append("Now()"));
            postgreSqlBuilder.RegisterFunctionSqlHandler("Today", (ref outSql, expr, context) =>
                outSql.Append("CURRENT_DATE"));
            // PostgreSQL 使用 POSIX 正则运算符 ~ 进行大小写敏感匹配（无 REGEXP_LIKE 函数）
            postgreSqlBuilder.RegisterFunctionSqlHandler("REGEXP_LIKE", (ref outSql, expr, context) =>
            {
                expr.Args[0].ToSql(ref outSql, context);
                outSql.Append(" ~ ");
                expr.Args[1].ToSql(ref outSql, context);
            });
            postgreSqlBuilder.RegisterSimpleFunctionSqlHandler("Char", (ref outSql, functionName, arguments) =>
                outSql.Append($"CHR({string.Join(", ", arguments)})"));
            postgreSqlBuilder.RegisterSimpleFunctionSqlHandler("Ceiling", (ref outSql, functionName, arguments) =>
                outSql.Append($"CEIL({string.Join(", ", arguments)})"));
            postgreSqlBuilder.RegisterSimpleFunctionSqlHandler("Log", (ref outSql, functionName, arguments) =>
                outSql.Append($"LN({string.Join(", ", arguments)})"));
            postgreSqlBuilder.RegisterSimpleFunctionSqlHandler("Log10", (ref outSql, functionName, arguments) =>
                outSql.Append($"LOG({string.Join(", ", arguments)})"));
            postgreSqlBuilder.RegisterSimpleFunctionSqlHandler("Truncate", (ref outSql, functionName, arguments) =>
                outSql.Append($"TRUNC({string.Join(", ", arguments)})"));
            postgreSqlBuilder.RegisterFunctionSqlHandler("IndexOf", (ref outSql, expr, context) =>
                outSql.Append($"POSITION({expr.Args[1].ToSql(context)} IN {expr.Args[0].ToSql(context)})-1"));
            postgreSqlBuilder.RegisterFunctionSqlHandler("Substring", (ref outSql, expr, context) =>
            {
                if (expr.Args.Count > 2)
                    outSql.Append($"SUBSTRING({expr.Args[0].ToSql(context)} FROM {expr.Args[1].ToSql(context)}+1 FOR {expr.Args[2].ToSql(context)})");
                else
                    outSql.Append($"SUBSTRING({expr.Args[0].ToSql(context)} FROM {expr.Args[1].ToSql(context)}+1)");
            });
            postgreSqlBuilder.RegisterFunctionSqlHandler(["AddSeconds", "AddMinutes", "AddHours", "AddDays", "AddMonths", "AddYears"],
                (ref outSql, expr, context) =>
                    outSql.Append($"({expr.Args[0].ToSql(context)} + ({expr.Args[1].ToSql(context)} || ' {expr.FunctionName!.Substring(3).ToLower()}')::interval)"));
            //PostgreSql 没有直接的 DateDiff 函数，可以通过 EXTRACT(EPOCH FROM (end - start)) 来计算秒数差，再根据需要转换为其他单位，默认 SqlBuilder 已实现，无需重复注册
            postgreSqlBuilder.RegisterFunctionSqlHandler(["TotalSeconds", "TotalDays", "TotalHours", "TotalMinutes", "TotalMilliseconds"],
                (ref outSql, expr, context) =>
                {
                    var e = expr.Args[0].ToSql(context);
                    outSql.Append(expr.FunctionName switch
                    {
                        "TotalDays" => $"(EXTRACT(EPOCH FROM {e}) / 86400.0)",
                        "TotalHours" => $"(EXTRACT(EPOCH FROM {e}) / 3600.0)",
                        "TotalMinutes" => $"(EXTRACT(EPOCH FROM {e}) / 60.0)",
                        "TotalSeconds" => $"EXTRACT(EPOCH FROM {e})",
                        "TotalMilliseconds" => $"(EXTRACT(EPOCH FROM {e}) * 1000.0)",
                        _ => e
                    });
                });
            postgreSqlBuilder.RegisterFunctionSqlHandler("Format", (ref outSql, expr, context) =>
            {
                outSql.Append("TO_CHAR(");
                expr.Args[0].ToSql(ref outSql, context);
                outSql.Append(", ");
                if (expr.Args[1] is ValueExpr ve && ve.Value is string s)
                {
                    outSql.Append('\'');
                    ConvertFormat(s, ref outSql, static (c, count) => c switch
                    {
                        'y' => count >= 4 ? "YYYY" : "YY",
                        'M' => count >= 4 ? "Month" : count == 3 ? "Mon" : "MM",
                        'd' => count >= 4 ? "Day" : count == 3 ? "Dy" : "DD",
                        'H' => "HH24",
                        'h' => "HH12",
                        'm' => "MI",
                        's' => "SS",
                        'f' => "MS",
                        't' => "AM",
                        _ => null!
                    }, '"');
                    outSql.Append('\'');
                }
                else
                    expr.Args[1].ToSql(ref outSql, context);
                outSql.Append(')');
            });

            // PostgreSQL 数组函数
            postgreSqlBuilder.RegisterFunctionSqlHandler("ANY", (ref outSql, expr, context) =>
            {
                outSql.Append("ANY(");
                if (expr.Args.Count > 0 && expr.Args[0] is ValueExpr ve && ve.Value is System.Collections.IEnumerable && !(ve.Value is string))
                {
                    // 数组作为单个参数绑定（不展开为 (p0,p1,...)）
                    string paramName = context.OutputParams.Count.ToString();
                    context.OutputParams.Add(new Param(context.SqlBuilder.ToParamName(paramName), ve.Value, DbValueTypeMap.InferFromPropertyType(ve.Value.GetType())));
                    outSql.Append(context.SqlBuilder.ToSqlParam(paramName));
                }
                else if (expr.Args.Count > 0)
                {
                    expr.Args[0].ToSql(ref outSql, context);
                }
                outSql.Append(")");
            });
            postgreSqlBuilder.RegisterFunctionSqlHandler("array_to_string");
            postgreSqlBuilder.RegisterFunctionSqlHandler("array_append");

            // PostgreSQL JSON / JSONB 专用函数
            postgreSqlBuilder.RegisterFunctionSqlHandler("jsonb_contains", (ref outSql, expr, context) =>
            {
                expr.Args[0].ToSql(ref outSql, context);
                outSql.Append(" @> ");
                expr.Args[1].ToSql(ref outSql, context);
            });
            postgreSqlBuilder.RegisterFunctionSqlHandler(new[] { "jsonb_extract_path", "jsonb_extract_path_text", "jsonb_build_object", "jsonb_build_array" });

            // 通用 JSON 函数映射到 PostgreSQL 语法：
            // 常量 JSONPath（如 $.a.b[0]）转换为 text[] 路径字面量后使用 #>（JSON 片段）/ #>>（文本值）；
            // 动态路径表达式回退为 jsonb_path_query_first 按 JSONPath 求值。
            postgreSqlBuilder.RegisterFunctionSqlHandler("JsonExtract", (ref outSql, expr, context) =>
                AppendPostgresJsonPathSql(ref outSql, expr, context, valueAsText: false));
            postgreSqlBuilder.RegisterFunctionSqlHandler("JsonValue", (ref outSql, expr, context) =>
                AppendPostgresJsonPathSql(ref outSql, expr, context, valueAsText: true));
            postgreSqlBuilder.RegisterFunctionSqlHandler("JsonQuery", (ref outSql, expr, context) =>
                AppendPostgresJsonPathSql(ref outSql, expr, context, valueAsText: false));
            postgreSqlBuilder.RegisterFunctionSqlHandler("JsonContains", (ref outSql, expr, context) =>
            {
                expr.Args[0].ToSql(ref outSql, context);
                outSql.Append(" @> ");
                expr.Args[1].ToSql(ref outSql, context);
            });
            postgreSqlBuilder.RegisterSimpleFunctionSqlHandler("JsonObject", (ref outSql, functionName, arguments) =>
                outSql.Append($"jsonb_build_object({string.Join(", ", arguments)})"));
            postgreSqlBuilder.RegisterSimpleFunctionSqlHandler("JsonArray", (ref outSql, functionName, arguments) =>
                outSql.Append($"jsonb_build_array({string.Join(", ", arguments)})"));
            postgreSqlBuilder.RegisterFunctionSqlHandler("StringAgg", (ref outSql, expr, context) =>
            {
                // PostgreSQL 使用 STRING_AGG(expr, separator ORDER BY ...)
                outSql.Append("STRING_AGG(");
                expr.Args[0].ToSql(ref outSql, context);
                if (expr.Args.Count > 1)
                {
                    outSql.Append(", ");
                    expr.Args[1].ToSql(ref outSql, context);
                }
                if (expr.Args.Count > 2)
                {
                    int begin = outSql.Length;
                    outSql.Append(" ORDER BY ");
                    int cur = outSql.Length;
                    expr.Args[2].ToSql(ref outSql, context);
                    if (outSql.Length == cur) outSql.Length = begin;
                }
                outSql.Append(')');
            });
        }

        private static void RegisterSqlServerFunctions(SqlServerBuilder sqlServerBuilder)
        {
            sqlServerBuilder.RegisterFunctionSqlHandler("Now", (ref outSql, expr, context) =>
                outSql.Append("GETDATE()"));
            sqlServerBuilder.RegisterFunctionSqlHandler("Today", (ref outSql, expr, context) =>
                outSql.Append("CAST(GETDATE() AS DATE)"));
            sqlServerBuilder.RegisterFunctionSqlHandler("Length", (ref outSql, expr, context) =>
                outSql.Append($"LEN({expr.Args[0].ToSql(context)})"));
            sqlServerBuilder.RegisterSimpleFunctionSqlHandler("Atan2", (ref outSql, functionName, arguments) =>
                outSql.Append($"ATN2({string.Join(", ", arguments)})"));
            sqlServerBuilder.RegisterSimpleFunctionSqlHandler("Truncate", (ref outSql, functionName, arguments) =>
                outSql.Append($"ROUND({string.Join(", ", arguments)},0,1)"));
            sqlServerBuilder.RegisterFunctionSqlHandler("IndexOf", (ref outSql, expr, context) =>
            {
                if (expr.Args.Count > 2)
                    outSql.Append($"CHARINDEX({expr.Args[1].ToSql(context)}, {expr.Args[0].ToSql(context)}, {expr.Args[2].ToSql(context)}+1)-1");
                else
                    outSql.Append($"CHARINDEX({expr.Args[1].ToSql(context)}, {expr.Args[0].ToSql(context)})-1");
            });
            sqlServerBuilder.RegisterFunctionSqlHandler("Substring", (ref outSql, expr, context) =>
            {
                if (expr.Args.Count > 2)
                    outSql.Append($"SUBSTRING({expr.Args[0].ToSql(context)}, {expr.Args[1].ToSql(context)}+1, {expr.Args[2].ToSql(context)})");
                else
                    outSql.Append($"SUBSTRING({expr.Args[0].ToSql(context)}, {expr.Args[1].ToSql(context)}+1, LEN({expr.Args[0].ToSql(context)}))");
            });
            sqlServerBuilder.RegisterFunctionSqlHandler(["AddSeconds", "AddMinutes", "AddHours", "AddDays", "AddMonths", "AddYears"],
                (ref outSql, expr, context) =>
                    outSql.Append($"DATEADD({expr.FunctionName!.Substring(3).ToLower().TrimEnd('s')}, {expr.Args[1].ToSql(context)}, {expr.Args[0].ToSql(context)})"));
            sqlServerBuilder.RegisterFunctionSqlHandler(["DateDiffSeconds", "DateDiffDays", "DateDiffHours", "DateDiffMinutes", "DateDiffMilliseconds"], (ref outSql, expr, context) =>
                outSql.Append($"DATEDIFF({expr.FunctionName!.Substring(8).ToUpper().TrimEnd('S')}, {expr.Args[1].ToSql(context)}, {expr.Args[0].ToSql(context)})"));
            sqlServerBuilder.RegisterFunctionSqlHandler(["TotalSeconds", "TotalDays", "TotalHours", "TotalMinutes", "TotalMilliseconds"],
                (ref outSql, expr, context) =>
                {
                    var e = expr.Args[0].ToSql(context);
                    outSql.Append(expr.FunctionName switch
                    {
                        "TotalDays" => $"(DATEDIFF(MILLISECOND, '00:00:00', {e}) / 86400000.0)",
                        "TotalHours" => $"(DATEDIFF(MILLISECOND, '00:00:00', {e}) / 3600000.0)",
                        "TotalMinutes" => $"(DATEDIFF(MILLISECOND, '00:00:00', {e}) / 60000.0)",
                        "TotalSeconds" => $"(DATEDIFF(MILLISECOND, '00:00:00', {e}) / 1000.0)",
                        "TotalMilliseconds" => $"(DATEDIFF(MILLISECOND, '00:00:00', {e}) * 1.0)",
                        _ => e
                    });
                });
            // SQL Server FORMAT() 原生支持 .NET 格式字符串，无需转换
            sqlServerBuilder.RegisterFunctionSqlHandler("Format", (ref outSql, expr, context) =>
            {
                outSql.Append("FORMAT(");
                expr.Args[0].ToSql(ref outSql, context);
                outSql.Append(", ");
                if (expr.Args[1] is ValueExpr ve && ve.Value is string s)
                    outSql.Append($"'{s}'");
                else
                    expr.Args[1].ToSql(ref outSql, context);
                outSql.Append(')');
            });

            // SQL Server JSON 函数
            sqlServerBuilder.RegisterSimpleFunctionSqlHandler("JsonExtract", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_QUERY({string.Join(", ", arguments)})"));
            sqlServerBuilder.RegisterSimpleFunctionSqlHandler("JsonValue", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_VALUE({string.Join(", ", arguments)})"));
            sqlServerBuilder.RegisterSimpleFunctionSqlHandler("JsonQuery", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_QUERY({string.Join(", ", arguments)})"));
            sqlServerBuilder.RegisterSimpleFunctionSqlHandler("JsonObject", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_OBJECT({string.Join(", ", arguments)})"));
            sqlServerBuilder.RegisterSimpleFunctionSqlHandler("JsonArray", (ref outSql, functionName, arguments) =>
                outSql.Append($"JSON_ARRAY({string.Join(", ", arguments)})"));
            sqlServerBuilder.RegisterSimpleFunctionSqlHandler("IsJson", (ref outSql, functionName, arguments) =>
                outSql.Append($"ISJSON({string.Join(", ", arguments)})"));
            sqlServerBuilder.RegisterFunctionSqlHandler("StringAgg", (ref outSql, expr, context) =>
            {
                // SQL Server 使用 STRING_AGG(expr, separator) WITHIN GROUP (ORDER BY ...)
                outSql.Append("STRING_AGG(");
                expr.Args[0].ToSql(ref outSql, context);
                if (expr.Args.Count > 1)
                {
                    outSql.Append(", ");
                    expr.Args[1].ToSql(ref outSql, context);
                }
                outSql.Append(')');
                if (expr.Args.Count > 2)
                {
                    int begin = outSql.Length;
                    outSql.Append(" WITHIN GROUP (ORDER BY ");
                    int cur = outSql.Length;
                    expr.Args[2].ToSql(ref outSql, context);
                    if (outSql.Length == cur)
                    {
                        // 没有排序项时不输出 WITHIN GROUP 子句
                        outSql.Length = begin;
                    }
                    else
                    {
                        outSql.Append(')');
                    }
                }
            });
        }

        /// <summary>
        /// 将 C# 日期格式字符串转换为目标数据库格式，直接写入目标构建器。
        /// </summary>
        /// <param name="csFormat">C# 日期格式字符串。</param>
        /// <param name="outSql">目标构建器，用于输出转换后的格式字符串。</param>
        /// <param name="tokenMap">格式化字符映射委托，接收字符和连续出现次数，返回目标格式字符串；返回 null 时保留原字符。</param>
        /// <param name="literalWrapper">单引号括起的字面量在输出中使用的包裹字符，默认 '\0' 表示不包裹。</param>
        private static void ConvertFormat(string csFormat, ref ValueStringBuilder outSql,
            Func<char, int, string> tokenMap, char literalWrapper = '\0')
        {
            int i = 0;
            while (i < csFormat.Length)
            {
                if (csFormat[i] == '\'')
                {
                    if (literalWrapper != '\0') outSql.Append(literalWrapper);
                    i++;
                    while (i < csFormat.Length && csFormat[i] != '\'') outSql.Append(csFormat[i++]);
                    if (literalWrapper != '\0') outSql.Append(literalWrapper);
                    if (i < csFormat.Length) i++;
                    continue;
                }
                char c = csFormat[i];
                int count = 0;
                while (i < csFormat.Length && csFormat[i] == c) { count++; i++; }
                outSql.Append(tokenMap(c, count) ?? new string(c, count));
            }
        }

        /// <summary>
        /// 生成 SQLite 的日期格式化 SQL。对于含毫秒（f）或非补零数字（M/d/H/h/m/s 单字符）的格式，
        /// 通过多段 strftime/substr 表达式拼接，避免 SQLite 无对应格式符导致的错误输出。
        /// </summary>
        private static void AppendSqliteFormatSql(ref ValueStringBuilder outSql, string valueSql, string csFormat)
        {
            var segments = ParseSqliteFormat(csFormat);
            bool needExpression = false;
            foreach (var seg in segments)
            {
                if (seg.IsToken && (seg.Token == 'f' || (seg.Count == 1 && "MdhHms".IndexOf(seg.Token) >= 0)))
                {
                    needExpression = true;
                    break;
                }
            }

            if (!needExpression)
            {
                outSql.Append("strftime('");
                ConvertFormat(csFormat, ref outSql, static (c, count) => c switch
                {
                    'y' => count >= 4 ? "%Y" : "%y",
                    'M' => count >= 4 ? "%B" : count == 3 ? "%b" : "%m",
                    'd' => count >= 4 ? "%A" : count == 3 ? "%a" : "%d",
                    'H' => "%H",
                    'h' => "%I",
                    'm' => "%M",
                    's' => "%S",
                    't' => "%p",
                    _ => null!
                });
                outSql.Append("', ");
                outSql.Append(valueSql);
                outSql.Append(')');
                return;
            }

            var fragments = new List<string>();
            foreach (var seg in segments)
            {
                if (!seg.IsToken)
                {
                    if (seg.Literal!.Length > 0)
                        fragments.Add("'" + seg.Literal.Replace("'", "''") + "'");
                    continue;
                }

                string? spec = seg.Token switch
                {
                    'y' => seg.Count >= 4 ? "%Y" : "%y",
                    'M' => seg.Count >= 4 ? "%B" : seg.Count == 3 ? "%b" : "%m",
                    'd' => seg.Count >= 4 ? "%A" : seg.Count == 3 ? "%a" : "%d",
                    'H' => "%H",
                    'h' => "%I",
                    'm' => "%M",
                    's' => "%S",
                    't' => "%p",
                    _ => null
                };
                if (seg.Token == 'f')
                {
                    // SQLite %f 输出 SS.SSS，截取第 4 位起的毫秒部分；超过 3 位时补零
                    fragments.Add(seg.Count <= 3
                        ? $"substr(strftime('%f', {valueSql}), 4, {seg.Count})"
                        : $"substr(strftime('%f', {valueSql}) || '0000000', 4, {seg.Count})");
                }
                else if (spec != null && seg.Count == 1 && "MdhHms".IndexOf(seg.Token) >= 0)
                {
                    // 单字符格式不补零：转为整数再去掉前导零
                    fragments.Add($"CAST(CAST(strftime('{spec}', {valueSql}) AS INTEGER) AS TEXT)");
                }
                else if (spec != null)
                {
                    fragments.Add($"strftime('{spec}', {valueSql})");
                }
            }

            if (fragments.Count == 0)
            {
                outSql.Append("''");
                return;
            }
            for (int i = 0; i < fragments.Count; i++)
            {
                if (i > 0) outSql.Append(" || ");
                outSql.Append(fragments[i]);
            }
        }

        /// <summary>
        /// 将 C# 日期格式串拆分为字面量与格式符片段，供 SQLite 格式化 SQL 生成使用。
        /// </summary>
        private static List<(bool IsToken, char Token, int Count, string Literal)> ParseSqliteFormat(string csFormat)
        {
            var segments = new List<(bool IsToken, char Token, int Count, string Literal)>();
            int i = 0;
            while (i < csFormat.Length)
            {
                if (csFormat[i] == '\'')
                {
                    i++;
                    var literal = new StringBuilder();
                    while (i < csFormat.Length && csFormat[i] != '\'') literal.Append(csFormat[i++]);
                    if (i < csFormat.Length) i++;
                    segments.Add((false, '\0', 0, literal.ToString()));
                    continue;
                }

                char c = csFormat[i];
                if ("yMdhHmsft".IndexOf(c) >= 0)
                {
                    int count = 0;
                    while (i < csFormat.Length && csFormat[i] == c) { count++; i++; }
                    segments.Add((true, c, count, string.Empty));
                }
                else
                {
                    int start = i;
                    while (i < csFormat.Length && csFormat[i] != '\'' && "yMdhHmsft".IndexOf(csFormat[i]) < 0) i++;
                    segments.Add((false, '\0', 0, csFormat.Substring(start, i - start)));
                }
            }
            return segments;
        }

        /// <summary>
        /// 生成 PostgreSQL 的 JSON 路径提取 SQL。
        /// 常量 JSONPath 转换为 text[] 路径字面量后使用 <c>#&gt;</c> / <c>#&gt;&gt;</c>；
        /// 动态路径表达式回退为 <c>jsonb_path_query_first</c>。
        /// </summary>
        private static void AppendPostgresJsonPathSql(ref ValueStringBuilder outSql, FunctionExpr expr, SqlBuildContext context, bool valueAsText)
        {
            if (expr.Args.Count == 0) return;
            string sourceSql = expr.Args[0].ToSql(context);
            if (expr.Args.Count < 2)
            {
                if (valueAsText) outSql.Append($"({sourceSql} #>> '{{}}')");
                else outSql.Append(sourceSql);
                return;
            }

            if (expr.Args[1] is ValueExpr { Value: string path } && TryConvertJsonPathToPgArrayLiteral(path) is { } arrayLiteral)
            {
                outSql.Append(sourceSql);
                outSql.Append(valueAsText ? " #>> " : " #> ");
                outSql.Append(arrayLiteral);
                return;
            }

            string pathSql = expr.Args[1].ToSql(context);
            if (valueAsText)
                outSql.Append($"(jsonb_path_query_first(({sourceSql})::jsonb, {pathSql}) #>> '{{}}')");
            else
                outSql.Append($"jsonb_path_query_first(({sourceSql})::jsonb, {pathSql})");
        }

        /// <summary>
        /// 尝试将 <c>$.a.b[0]</c> 形式的 JSONPath 转换为 PostgreSQL text[] 路径字面量（如 <c>'{"a","b","0"}'</c>）。
        /// 无法识别时返回 null。
        /// </summary>
        private static string? TryConvertJsonPathToPgArrayLiteral(string path)
        {
            if (string.IsNullOrEmpty(path) || path[0] != '$') return null;
            var segments = new List<string>();
            int i = 1;
            while (i < path.Length)
            {
                if (path[i] == '.')
                {
                    i++;
                    int start = i;
                    while (i < path.Length && path[i] != '.' && path[i] != '[') i++;
                    if (i == start) return null;
                    segments.Add(path.Substring(start, i - start));
                }
                else if (path[i] == '[')
                {
                    int end = path.IndexOf(']', i + 1);
                    if (end < 0) return null;
                    string index = path.Substring(i + 1, end - i - 1);
                    if (index.Length == 0) return null;
                    segments.Add(index);
                    i = end + 1;
                }
                else
                {
                    return null;
                }
            }

            var sb = new StringBuilder();
            sb.Append('{');
            for (int k = 0; k < segments.Count; k++)
            {
                if (k > 0) sb.Append(',');
                sb.Append('"');
                foreach (char ch in segments[k])
                {
                    if (ch == '"' || ch == '\\') sb.Append('\\');
                    sb.Append(ch);
                }
                sb.Append('"');
            }
            sb.Append('}');
            return "'" + sb.ToString().Replace("'", "''") + "'";
        }
    }
}
