using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LiteOrm.Common
{
    /// <summary>
    /// 表达式 SQL 转换器。
    /// </summary>
    public static partial class ExprSqlConverter
    {
        /// <summary>
        /// 逻辑运算符对应的 SQL 符号。
        /// </summary>
        private static readonly Dictionary<LogicOperator, string> _logicOperatorSymbols = new()
        {
            { LogicOperator.Equal, "=" },
            { LogicOperator.NotEqual, "<>" },
            { LogicOperator.GreaterThan, ">" },
            { LogicOperator.GreaterThanOrEqual, ">=" },
            { LogicOperator.LessThan, "<" },
            { LogicOperator.LessThanOrEqual, "<=" },
            { LogicOperator.Like, "LIKE" },
            { LogicOperator.NotLike, "NOT LIKE" },
            { LogicOperator.StartsWith, "LIKE" },
            { LogicOperator.NotStartsWith, "NOT LIKE" },
            { LogicOperator.EndsWith, "LIKE" },
            { LogicOperator.NotEndsWith, "NOT LIKE" },
            { LogicOperator.Contains, "LIKE" },
            { LogicOperator.NotContains, "NOT LIKE" },
            { LogicOperator.RegexpLike, "REGEXP_LIKE" },
            { LogicOperator.NotRegexpLike, "NOT REGEXP_LIKE" },
            { LogicOperator.In, "IN" },
            { LogicOperator.NotIn, "NOT IN" }
        };

        /// <summary>
        /// 值运算符对应的 SQL 符号。
        /// </summary>
        private static readonly Dictionary<ValueOperator, string> _valueOperatorSymbols = new()
        {
            { ValueOperator.Add, "+" },
            { ValueOperator.Subtract, "-" },
            { ValueOperator.Multiply, "*" },
            { ValueOperator.Divide, "/" },
            { ValueOperator.Modulo, "%" },
            { ValueOperator.Concat, "||" }
        };

        /// <summary>
        /// 正则匹配函数名，实际 SQL 由 <see cref="ISqlBuilder"/> 中注册的同名函数处理器生成。
        /// </summary>
        private const string RegexpLikeFunctionName = "REGEXP_LIKE";

        /// <summary>
        /// 子串定位函数名，用于 Contains、StartsWith 在无法直接构造 LIKE 时的等价改写。
        /// </summary>
        private const string SubStringFunctionName = "SubString";

        // 以下优先级常量数值越大表示绑定越紧。
        /// <summary>
        /// 根优先级，表示最外层的表达式优先级。
        /// </summary>
        public const int RootPriority = 0;
        /// <summary>
        /// 表示集合查询，如 SELECT ... UNION SELECT ... 的优先级，通常最低，因为它们需要整个子查询作为一个整体。
        /// </summary>
        public const int SelectSetPriority = 1;
        /// <summary>
        /// 表示普通子查询（如 SELECT ...）的优先级，略高于集合查询，因为它们通常作为一个单独的表达式出现在其他操作中。
        /// </summary>
        public const int SelectPriority = 2;
        /// <summary>
        /// 表示值列表（如 IN (...)）的优先级，通常较低，因为它们需要整个列表作为一个整体进行处理。
        /// </summary>
        public const int ValueListPriority = 4;
        /// <summary>
        /// 表示逻辑 OR 操作的优先级，较低，因为 OR 通常需要整个表达式作为一个整体进行评估。
        /// </summary>
        public const int OrPriority = 11;
        /// <summary>
        /// 表示逻辑 AND 操作的优先级，略高于 OR。
        /// </summary>
        public const int AndPriority = 12;
        /// <summary>
        /// 表示比较操作（如 =、&lt;&gt;、&gt;、&lt;）的优先级，通常高于 AND 和 OR，因为它们需要先评估比较表达式的结果。
        /// </summary>
        public const int ComparisonPriority = 13;
        /// <summary>
        /// 表示字符串拼接操作的优先级，通常高于比较操作，因为它们需要先计算出字符串结果。
        /// </summary>
        public const int ConcatPriority = 14;
        /// <summary>
        /// 表示加减算术操作的优先级，通常高于比较操作，因为它们需要先计算数值结果。
        /// </summary>
        public const int AddSubtractPriority = 15;
        /// <summary>
        /// 表示乘除取模操作的优先级，高于加减计算。
        /// </summary>
        public const int MultiplyDivideModuloPriority = 16;
        /// <summary>
        /// 表示 NOT 操作的优先级，通常高于比较和算术操作。
        /// </summary>
        public const int NotPriority = 17;
        /// <summary>
        /// 表示一元操作（如取负、位取反）的优先级，通常高于 NOT。
        /// </summary>
        public const int UnaryPriority = 18;
        /// <summary>
        /// 最高优先级。
        /// </summary>
        public const int MaxPriority = 1000;

        /// <summary>
        /// 将当前表达式转换为 SQL 字符串片段。
        /// </summary>
        /// <param name="expr">表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境，包含表信息、别名、SQL 构建器与输出参数集合。</param>
        /// <param name="isRoot">
        /// 是否为根节点。为 <c>true</c> 时先调用 <see cref="SqlBuildContext.Init"/> 重置上下文；默认 <c>false</c>，
        /// 适用于函数处理器、<see cref="GenericSqlExpr"/> 回调等嵌套在渲染过程内部的场景。
        /// </param>
        /// <returns>表示该表达式的 SQL 字符串片段，通常带有参数占位符。</returns>
        public static string ToSql(this Expr expr, SqlBuildContext context, bool isRoot = false)
        {
            if (expr == null) return string.Empty;

            // 根节点：先重置上下文，再渲染主体（渲染过程中出现的 CTE 会被收集），最后拼出 WITH 子句
            if (isRoot) context.Init();

            using (context.BeginPriority(RootPriority))
            {
                var sb = ValueStringBuilder.Create(256);
                ToSqlInternal(ref sb, expr, context);
                string sql = sb.ToString();
                sb.Dispose();

                if (isRoot && context.SqlBuilder.SupportCteExpr && context.CommonTableExprs.Count > 0)
                {
                    sql = $"{BuildCteSql(context)}{sql}";
                }
                return sql;
            }
        }

        /// <summary>
        /// 将当前表达式按指定的外层运算符优先级转换为 SQL 字符串片段。
        /// 当表达式自身优先级低于 <paramref name="priority"/> 时会自动补括号，
        /// 便于将结果以该优先级的运算符（如 AND）与其他条件拼接。
        /// </summary>
        /// <param name="expr">表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境，包含表信息、别名、SQL 构建器与输出参数集合。</param>
        /// <param name="priority">外层运算符优先级，如 <see cref="AndPriority"/>。</param>
        /// <returns>表示该表达式的 SQL 字符串片段，必要时带括号。</returns>
        public static string ToSql(this Expr expr, SqlBuildContext context, int priority)
        {
            if (expr == null) return string.Empty;

            using (context.BeginPriority(priority))
            {
                var sb = ValueStringBuilder.Create(256);
                ToSqlInternal(ref sb, expr, context);
                string sql = sb.ToString();
                sb.Dispose();
                return sql;
            }
        }

        /// <summary>
        /// 使用上下文中收集到的 CTE 定义拼出 WITH 子句。
        /// CTE 在收集时已按依赖顺序排列（后序遍历保证依赖的定义先入列），此处按顺序输出即可。
        /// </summary>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        /// <returns>WITH 子句。</returns>
        public static string BuildCteSql(SqlBuildContext context)
        {
            if (!context.SqlBuilder.SupportCteExpr || context.CommonTableExprs.Count == 0) return string.Empty;
            var sb = ValueStringBuilder.Create(256);
            sb.Append(context.SqlBuilder.ExplicitRecursive ? "WITH RECURSIVE " : "WITH ");
            bool first = true;
            int paramCountBefore = context.OutputParams.Count;
            for (int i = 0; i < context.CommonTableExprs.Count; i++)
            {
                CommonTableExpr cte = context.CommonTableExprs[i];
                // 仍为仅别名引用的节点说明整棵树里没有对应定义，视为非法
                if (cte.Source == null) throw new InvalidOperationException($"CTE '{cte.Alias}' is referenced but its definition is not available.");
                if (!first) sb.Append(",");
                first = false;
                sb.Append(context.SqlBuilder.ToSqlName(cte.Alias!));
                sb.Append(" AS ");
                using (context.BeginPriority(MaxPriority))
                {
                    ToSqlInternal(ref sb, cte.Source, context);
                }
                sb.NewLine(0);
            }
            if (context.OutputParams.Count != paramCountBefore)
            {
                // 先物化再清空：Skip/Take/Concat 是延迟查询，直接枚举会读到已清空的集合
                List<Param> moved = context.OutputParams.Skip(paramCountBefore).Concat(context.OutputParams.Take(paramCountBefore)).ToList();
                context.OutputParams.Clear();
                foreach (Param param in moved) context.OutputParams.Add(param);
            }
            string result = sb.ToString();
            sb.Dispose();
            return result;
        }

        /// <summary>
        /// 将 TableJoinExpr 转换为 SQL 片段（JOIN ... ON ...）。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的连接表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, TableJoinExpr expr, SqlBuildContext context)
        {
            if (expr.Source == null) return;

            string joinAlias = expr.Source.Alias ?? NextAlias(context);
            TableExpr? joinTableExpr = expr.Source as TableExpr;
            TableDefinition? joinTable = joinTableExpr?.Type is { } joinType
                ? TableInfoProvider.Instance.GetTableDefinition(joinType)
                : null;
            context.AddTableAlias(joinAlias, joinTable);

            LogicExpr? onExpr = expr.On;
            sb.NewLine(context.Indent);
            sb.Append(expr.JoinType.ToString().ToUpperInvariant());
            sb.Append(" JOIN ");
            if (joinTable != null)
            {
                onExpr &= GetAliasedConstFilter(joinTable.ConstFilter, joinAlias);
                // 连接表自身带分表参数时，仅在该表名格式化期间生效，避免影响后续片段
                string[]? lastTableArgs = context.TableArgs;
                if (joinTableExpr?.TableArgs is { Length: > 0 })
                    context.TableArgs = joinTableExpr.TableArgs;
                string joinTableName = context.FormatTableName(joinTable.Name!);
                context.TableArgs = lastTableArgs;
                sb.Append(context.SqlBuilder.ToSqlName(joinTableName));
                sb.Append(" ");
                sb.Append(context.SqlBuilder.ToSqlName(joinAlias));
            }
            else
            {
                using (context.BeginScope())
                {
                    using (context.BeginPriority(MaxPriority))
                    {
                        ToSqlInternal(ref sb, expr.Source, context);
                    }
                }
            }

            if (onExpr != null)
            {
                sb.Append(" ON ");
                int lenBefore = sb.Length;
                using (context.BeginPriority(RootPriority))
                {
                    ToSqlInternal(ref sb, onExpr, context);
                }
                if (sb.Length == lenBefore) sb.Length = lenBefore;
            }
        }

        /// <summary>
        /// 将 TableExpr 转换为 SQL 片段（表名 别名）。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的表表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, TableExpr expr, SqlBuildContext context)
        {
            if (expr.Type == null) throw new InvalidOperationException("TableExpr.Type is required to render a table name.");
            if (expr.TableArgs != null && expr.TableArgs.Length > 0) context.TableArgs = expr.TableArgs;
            if (context.SingleTable)
            {
                var tableDef = TableInfoProvider.Instance.GetTableDefinition(expr.Type);
                if (tableDef == null) throw new InvalidOperationException($"Table definition not found for type {expr.Type}");
                string tableName = context.FormatTableName(tableDef.Name!);
                sb.Append(context.SqlBuilder.ToSqlName(tableName));
                context.AddTableAlias(tableName, tableDef);
            }
            else
            {
                var tableView = TableInfoProvider.Instance.GetTableView(expr.Type);
                if (tableView == null) throw new InvalidOperationException($"Table view not found for type {expr.Type}");
                string tableName = context.FormatTableName(tableView.Definition.Name!);
                bool isMain = context.Depth == 0 && context.DefaultTableAliasName is null;
                string aliasName = expr.Alias ?? (isMain ? Constants.DefaultTableAlias : NextAlias(context));
                sb.Append(context.SqlBuilder.ToSqlName(tableName));
                sb.Append(" ");
                sb.Append(context.SqlBuilder.ToSqlName(aliasName));
                context.AddTableAlias(aliasName, tableView);
                foreach (var joined in tableView.JoinedTables)
                {
                    if (joined.Used)
                    {
                        ToSql(ref sb, joined, context);
                        context.AddTableAlias(joined.Name!, joined.TableDefinition);
                    }
                }
            }
        }

        /// <summary>
        /// 将当前表达式转换为预编译的 SQL 语句。转换产生的参数集合会写入 <see cref="SqlBuildContext.OutputParams"/>。
        /// </summary>
        /// <param name="expr">表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境，包含表信息、别名、SQL 构建器与输出参数集合。</param>
        /// <returns>包含 SQL 语句和参数列表的 <see cref="PreparedSql"/> 实例。</returns>
        public static PreparedSql ToPreparedSql(this Expr expr, SqlBuildContext context)
        {
            string sql = ToSql(expr, context, true);
            return new PreparedSql(sql, context.OutputParams);
        }

        /// <summary>
        /// 将当前表达式转换为 SQL 字符串片段，结果直接追加到提供的 <see cref="ValueStringBuilder"/> 中。
        /// </summary>
        /// <param name="expr">表达式。</param>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="context">生成 SQL 的上下文环境，包含表信息、别名、SQL 构建器与输出参数集合。</param>
        public static void ToSql(this Expr expr, ref ValueStringBuilder sb, SqlBuildContext context)
        {
            using (context.BeginPriority(RootPriority))
            {
                ToSqlInternal(ref sb, expr, context);
            }
        }

        /// <summary>
        /// 按表达式类型分发到对应的 SQL 转换逻辑，并依据优先级决定是否补括号。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的表达式，为空时不输出任何内容。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSqlInternal(ref ValueStringBuilder sb, Expr? expr, SqlBuildContext context)
        {
            if (expr == null) return;
            expr = expr.Reduce()!;

            int priority = context.Priority;
            int curPriority = GetPriority(expr);
            bool needParen = curPriority < priority;
            if (needParen) sb.Append('(');

            switch (expr)
            {
                case LogicBinaryExpr lb: ToSql(ref sb, lb, context); break;
                case ValueBinaryExpr vb: ToSql(ref sb, vb, context); break;
                case NotExpr lu: ToSql(ref sb, lu, context); break;
                case UnaryExpr vu: ToSql(ref sb, vu, context); break;
                case ValueExpr value: ToSql(ref sb, value, context); break;
                case PropertyExpr prop: ToSql(ref sb, prop, context); break;
                case FunctionExpr func: ToSql(ref sb, func, context); break;
                case LambdaExpr lambda: ToSql(ref sb, lambda, context); break;
                case GenericSqlExpr generic: ToSql(ref sb, generic, context); break;
                case ForeignExpr foreign: ToSql(ref sb, foreign, context); break;
                case AndExpr ae: ToSql(ref sb, ae, context); break;
                case OrExpr oe: ToSql(ref sb, oe, context); break;
                case ValueSet vs: ToSql(ref sb, vs, context); break;
                case OrderByItemExpr obi: ToSql(ref sb, obi, context); break;
                case TableExpr table: ToSql(ref sb, table, context); break;
                case QueryExpr query:
                    if (priority > RootPriority)// 只有在当前表达式作为子表达式才启用作用域，以避免不必要的作用域嵌套
                        using (var scope = context.BeginScope())
                        {
                            ToSql(ref sb, query, context);
                        }
                    else
                        ToSql(ref sb, query, context);
                    break;
                case SelectItemExpr selectItem: ToSql(ref sb, selectItem, context); break;
                case DeleteExpr delete: ToSql(ref sb, delete, context); break;
                case UpdateExpr update: ToSql(ref sb, update, context); break;
                case CommonTableExpr cte: ToSql(ref sb, cte, context); break;
                default: throw new NotSupportedException($"Expression type {expr.GetType().FullName} is not supported as a standalone expression.");
            }

            if (needParen) sb.Append(')');
        }

        /// <summary>
        /// 计算表达式的优先级（用于决定是否需要在生成 SQL 时添加括号）。
        /// 返回值越大表示优先级越高（更紧密结合），在需要时会根据与外层优先级比较决定是否加括号。
        /// 当前层级从低到高大致为：集合查询、普通子查询、值列表、OR、AND、比较、算术、拼接、NOT、一元运算、原子表达式。
        /// </summary>
        /// <param name="expr">要计算优先级的表达式。</param>
        /// <returns>表示表达式优先级的整数值。</returns>
        private static int GetPriority(Expr expr)
        {
            return expr switch
            {
                QueryExpr query => query.SetBranches?.Count > 0 ? SelectSetPriority : SelectPriority,
                ValueSet vs when vs.JoinType != ValueJoinType.Concat => ValueListPriority,
                ValueSet vs when vs.JoinType == ValueJoinType.Concat => ConcatPriority,
                OrExpr _ => OrPriority,
                AndExpr _ => AndPriority,
                LogicBinaryExpr _ => ComparisonPriority,
                ValueBinaryExpr vb => vb.Operator switch
                {
                    ValueOperator.Add or ValueOperator.Subtract => AddSubtractPriority,
                    ValueOperator.Concat => ConcatPriority,
                    _ => MultiplyDivideModuloPriority
                },
                NotExpr _ => NotPriority,
                UnaryExpr _ => UnaryPriority,
                _ => MaxPriority
            };
        }

        /// <summary>
        /// 将 SQL 片段通过递归方式拆解并填充到 SqlValueResult 结构中。
        /// </summary>
        /// <param name="sql">目标 SQL 结果结构。</param>
        /// <param name="sqlSegment">要处理的 SQL 片段。</param>
        /// <param name="context">SQL 构建上下文。</param>
        private static void AddSqlSegmentInternal(ref SqlValueStringBuilder sql, SqlSegment? sqlSegment, SqlBuildContext context)
        {
            if (sqlSegment == null) throw new ArgumentNullException(nameof(sqlSegment));

            switch (sqlSegment)
            {
                case QueryExpr query:
                    AddSqlSegment(ref sql, query, context);
                    break;
                case SourceExpr source:
                    AddSqlSegment(ref sql, source, context);
                    break;
                default:
                    throw new NotSupportedException($"SQL segment type {sqlSegment.GetType().FullName} is not supported.");
            }
        }


        /// <summary>
        /// 解析删除、更新语句的目标表：优先使用表达式自带的表，缺失时回退到上下文的当前表。
        /// </summary>
        /// <param name="table">表达式自带的表，可为空。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        /// <returns>目标表表达式，其 <see cref="TableExpr.Type"/> 保证非空。</returns>
        /// <exception cref="InvalidOperationException">表达式与上下文均无法提供表定义时抛出。</exception>
        private static TableExpr ResolveTargetTable(TableExpr? table, SqlBuildContext context)
        {
            if (table?.Type != null) return table;
            if (context.Table == null)
            {
                throw new InvalidOperationException("Cannot determine the target table because neither the expression nor the context provides a table definition.");
            }
            return new TableExpr(context.Table.DefinitionType);
        }

        /// <summary>
        /// 生成下一个表别名（T1、T2……）。
        /// </summary>
        /// <param name="context">生成 SQL 的上下文环境，提供别名序号。</param>
        /// <returns>新生成的表别名。</returns>
        private static string NextAlias(SqlBuildContext context)
        {
            return $"T{context.Sequence++}";
        }

        /// <summary>
        /// 输出一个参数占位符，并把参数值追加到 <see cref="SqlBuildContext.OutputParams"/>。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        /// <param name="value">参数值。</param>
        private static void AppendParam(ref ValueStringBuilder sb, SqlBuildContext context, object? value)
        {
            string paramName = context.OutputParams.Count.ToString(CultureInfo.InvariantCulture);
            context.OutputParams.Add(new Param(context.SqlBuilder.ToParamName(paramName), value));
            sb.Append(context.SqlBuilder.ToSqlParam(paramName));
        }

        /// <summary>
        /// 获取上下文当前表定义上配置的常量过滤条件。
        /// </summary>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        /// <returns>常量过滤条件，未配置时返回 null。</returns>
        private static LogicExpr? GetContextConstFilter(SqlBuildContext context)
        {
            return context.Table?.Definition?.ConstFilter;
        }

        /// <summary>
        /// 为常量过滤条件中未指定表别名的属性补上指定的表别名。
        /// </summary>
        /// <param name="constFilter">常量过滤条件，可为空。</param>
        /// <param name="tableAlias">要补充的表别名。</param>
        /// <returns>补齐别名后的过滤条件副本，入参为空时返回 null 或原值。</returns>
        private static LogicExpr? GetAliasedConstFilter(LogicExpr? constFilter, string tableAlias)
        {
            if (constFilter == null) return null;
            if (string.IsNullOrEmpty(tableAlias)) return constFilter;

            LogicExpr aliasedFilter = (LogicExpr)constFilter.Clone();
            ExprVisitor.Visit(node =>
            {
                if (node is PropertyExpr propertyExpr && string.IsNullOrEmpty(propertyExpr.TableAlias))
                {
                    propertyExpr.TableAlias = tableAlias;
                }
                return true;
            }, aliasedFilter);
            return aliasedFilter;
        }
    }
}
