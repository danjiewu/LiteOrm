using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LiteOrm.Common
{
    public static partial class ExprSqlConverter
    {
        /// <summary>
        /// 将逻辑二元表达式转换为 SQL。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的逻辑二元表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, LogicBinaryExpr expr, SqlBuildContext context)
        {
            if (!_logicOperatorSymbols.TryGetValue(expr.Operator, out string? op))
            {
                throw new NotSupportedException($"Logic operator {expr.Operator} is not supported.");
            }
            bool isOpposite = expr.Operator.IsNot();
            string escape = Constants.LikeEscapeChar.ToString();
            int curPriority = GetPriority(expr);
            using (context.BeginPriority(curPriority))
            {
                switch (expr.OriginOperator)
                {
                    case LogicOperator.In:
                        int begin = sb.Length;
                        ToSqlInternal(ref sb, expr.Left, context);
                        sb.Append(" ");
                        sb.Append(op);
                        sb.Append(" ");
                        int valuesBegin = sb.Length;
                        ToSqlInternal(ref sb, expr.Right, context);
                        if (valuesBegin == sb.Length)
                        {
                            // IN 后面没有内容，视为空集合
                            sb.Length = begin;
                            if (!isOpposite) sb.Append("0=1");
                        }
                        break;
                    case LogicOperator.RegexpLike:
                        // 通过构造 FunctionExpr 委托给 SqlBuilder 中注册的函数处理器生成各方言 SQL
                        if (isOpposite) sb.Append("NOT ");
                        var regexpFunc = Expr.Func(RegexpLikeFunctionName, expr.Left!, expr.Right!);
                        using (context.BeginPriority(RootPriority))
                        {
                            ToSqlInternal(ref sb, regexpFunc, context);
                        }
                        break;
                    case LogicOperator.Equal:
                        // 特殊处理 NULL 值的比较：在 SQL 中 a = NULL 始终为假，必须使用 IS NULL
                        if (expr.Right is null || expr.Right is ValueExpr rightValue && rightValue.Value is null)
                        {
                            ToSqlInternal(ref sb, expr.Left, context);
                            sb.Append(isOpposite ? " IS NOT NULL" : " IS NULL");
                        }
                        else if (expr.Left is null || expr.Left is ValueExpr leftValue && leftValue.Value is null)
                        {
                            ToSqlInternal(ref sb, expr.Right, context);
                            sb.Append(isOpposite ? " IS NOT NULL" : " IS NULL");
                        }
                        else
                        {
                            ToSqlInternal(ref sb, expr.Left, context);
                            sb.Append(" ");
                            sb.Append(op);
                            sb.Append(" ");
                            ToSqlInternal(ref sb, expr.Right, context);
                        }
                        break;
                    case LogicOperator.Contains:
                    case LogicOperator.StartsWith:
                    case LogicOperator.EndsWith:
                        if (expr.Right is ValueExpr likeValue && likeValue.Value is not Expr)
                        {
                            ToSqlInternal(ref sb, expr.Left, context);
                            sb.Append(" ");
                            sb.Append(op);
                            sb.Append(" ");
                            string rawValue = likeValue.Value?.ToString() ?? string.Empty;
                            bool needEscape = likeValue.Value is string && context.SqlBuilder.NeedLikeEscape(rawValue);
                            string val = needEscape ? context.SqlBuilder.ToSqlLikeValue(rawValue) : rawValue;
                            val = expr.OriginOperator switch
                            {
                                LogicOperator.StartsWith => $"{val}%",
                                LogicOperator.EndsWith => $"%{val}",
                                LogicOperator.Contains => $"%{val}%",
                                _ => val
                            };
                            AppendParam(ref sb, context, val);
                            if (needEscape)
                            {
                                sb.Append($" ESCAPE '{escape}'");
                            }
                        }
                        else
                        {
                            if (expr.OriginOperator == LogicOperator.Contains)
                            {
                                var compExpr = Expr.Func(IndexOfFunctionName, expr.Left!, expr.Right!) >= Expr.Const(0);
                                if (isOpposite) compExpr = compExpr.Not();
                                ToSqlInternal(ref sb, compExpr, context);
                            }
                            else if (expr.OriginOperator == LogicOperator.StartsWith)
                            {
                                var compExpr = Expr.Func(IndexOfFunctionName, expr.Left!, expr.Right!) == Expr.Const(0);
                                if (isOpposite) compExpr = compExpr.Not();
                                ToSqlInternal(ref sb, compExpr, context);
                            }
                            else
                            {
                                // EndsWith 无法通过单次调用表达式转换实现，需要生成嵌套 REPLACE 转义特殊字符后再用 LIKE 匹配结尾
                                ToSqlInternal(ref sb, expr.Left, context);
                                sb.Append(" ");
                                sb.Append(op);
                                sb.Append(" ");
                                var nestedRightSb = ValueStringBuilder.Create(64);
                                using (context.BeginPriority(RootPriority))
                                {
                                    ToSqlInternal(ref nestedRightSb, expr.Right, context);
                                }
                                string nestedRight = nestedRightSb.ToString();
                                nestedRightSb.Dispose();

                                string escapedRight = $"REPLACE(REPLACE({nestedRight},'{escape}', '{escape}{escape}'),'_', '{escape}_')";
                                string right = $"REPLACE(REPLACE(REPLACE({escapedRight},'%', '{escape}%'),'[', '{escape}['),']', '{escape}]')";
                                context.SqlBuilder.BuildConcatSql(ref sb, "'%'", right);
                                sb.Append($" ESCAPE '{escape}'");
                            }
                        }
                        break;
                    default:
                        ToSqlInternal(ref sb, expr.Left, context);
                        sb.Append(" ");
                        sb.Append(op);
                        sb.Append(" ");
                        ToSqlInternal(ref sb, expr.Right, context);
                        break;
                }
            }
        }

        /// <summary>
        /// 将值二元表达式（如加减乘除）转换为 SQL。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的值二元表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, ValueBinaryExpr expr, SqlBuildContext context)
        {
            if (!_valueOperatorSymbols.TryGetValue(expr.Operator, out string? op))
            {
                throw new NotSupportedException($"Value operator {expr.Operator} is not supported.");
            }
            int curPriority = GetPriority(expr);
            using (context.BeginPriority(curPriority))
            {
                if (expr.Operator == ValueOperator.Concat)
                {
                    ToSqlInternal(ref sb, new ValueSet(ValueJoinType.Concat, expr.Left, expr.Right), context);
                }
                else
                {
                    // 对于非交换运算符（减、除、取模），右操作数相同优先级也需要括号，以保证左结合性
                    bool isCommutative = expr.Operator is ValueOperator.Add or ValueOperator.Multiply;
                    ToSqlInternal(ref sb, expr.Left, context);
                    sb.Append(" ");
                    sb.Append(op);
                    sb.Append(" ");
                    if (isCommutative)
                    {
                        ToSqlInternal(ref sb, expr.Right, context);
                    }
                    else
                    {
                        using (context.BeginPriority(curPriority + 1))
                        {
                            ToSqlInternal(ref sb, expr.Right, context);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 处理 NOT 表达式。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的 NOT 表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, NotExpr expr, SqlBuildContext context)
        {
            int curPriority = GetPriority(expr);
            sb.Append("NOT ");
            using (context.BeginPriority(curPriority))
            {
                ToSqlInternal(ref sb, expr.Operand, context);
            }
        }

        /// <summary>
        /// 处理一元表达式（如取负、位取反）。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的一元表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, UnaryExpr expr, SqlBuildContext context)
        {
            bool isUnaryOperator = expr.Operator is UnaryOperator.Nagive or UnaryOperator.BitwiseNot;
            switch (expr.Operator)
            {
                case UnaryOperator.Nagive:
                    sb.Append("-");
                    break;
                case UnaryOperator.BitwiseNot:
                    sb.Append("~");
                    break;
                case UnaryOperator.Distinct:
                    sb.Append("DISTINCT ");
                    break;
                default:
                    throw new NotSupportedException($"Unary operator {expr.Operator} is not supported.");
            }
            // 一元运算符的操作数优先级高于其自身，低优先级表达式与嵌套一元运算需补括号（避免 -(a+b) 变成 -a+b、-(-a) 变成 --a）
            using (context.BeginPriority(isUnaryOperator ? UnaryPriority + 1 : RootPriority))
            {
                ToSqlInternal(ref sb, expr.Operand, context);
            }
        }

        /// <summary>
        /// 将值表达式转换为 SQL，并支持参数化。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的值表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, ValueExpr expr, SqlBuildContext context)
        {
            object? value = expr.Value;
            if (expr.IsConst && value is Enum enumValue)
            {
                value = EnumUtil.EnumToUnderlying(enumValue);
            }
            if (value == null)
            {
                sb.Append("NULL");
            }
            else if (expr.IsConst && value is bool b)
            {
                sb.Append(b ? "1" : "0");
            }
            else if (expr.IsConst && value is char c)
            {
                if (!context.SqlBuilder.TryAppendSqlLiteral(ref sb, c.ToString()))
                {
                    AppendParam(ref sb, context, c.ToString());
                }
            }
            else if (expr.IsConst && value.GetType().IsPrimitive)
            {
                // 数值类型常量直接以字面量形式输出，较为高效
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
            }
            else if (expr.IsConst && value is string s)
            {
                // 字符串常量尝试直接输出为字面量，如果不支持则使用参数化
                if (!context.SqlBuilder.TryAppendSqlLiteral(ref sb, s))
                {
                    AppendParam(ref sb, context, s);
                }
            }
            else if (value is Expr innerExpr)
            {
                using (context.BeginPriority(RootPriority))
                {
                    ToSqlInternal(ref sb, innerExpr, context);
                }
            }
            else if (value is IEnumerable enumerable && !(value is string))
            {
                using (context.BeginPriority(RootPriority))
                {
                    bool first = true;
                    foreach (var item in enumerable)
                    {
                        if (first) sb.Append('(');
                        else sb.Append(',');
                        if (item is Expr e)
                        {
                            ToSqlInternal(ref sb, e, context);
                        }
                        else
                        {
                            AppendParam(ref sb, context, item);
                        }
                        first = false;
                    }
                    if (!first) sb.Append(')');
                }
            }
            else
            {
                // 其他类型（如字符串、日期）通过参数化处理以保证安全
                AppendParam(ref sb, context, value);
            }
        }

        /// <summary>
        /// 处理属性名称表达式，映射为数据库列名。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的属性表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        /// <param name="columnAlias">列别名，与列名不同时输出 AS 子句。</param>
        private static void ToSql(ref ValueStringBuilder sb, PropertyExpr expr, SqlBuildContext context, string? columnAlias = null)
        {
            var table = context.GetTable(expr.TableAlias);
            var column = table?.GetColumn(expr.PropertyName!);
            var columnName = column?.Name ?? expr.PropertyName;

            if (column != null)
            {
                using (context.BeginPriority(RootPriority))
                {
                    if (expr.TableAlias != null)
                    {
                        // 指定了表别名时临时切换默认别名，使计算列等表达式按该别名解析
                        var prevDefaultAlias = context.DefaultTableAliasName;
                        context.DefaultTableAliasName = expr.TableAlias;
                        column.ToSql(ref sb, context);
                        context.DefaultTableAliasName = prevDefaultAlias;
                    }
                    else
                    {
                        column.ToSql(ref sb, context);
                    }
                }
            }
            else
            {
                // 无列定义时，直接使用 PropertyName 作为列名，仅按显式指定的表别名限定，
                // 不再自动使用上下文默认表别名，避免给 SELECT 别名、CTE/派生表列或原生字段错误加限定
                if (!string.IsNullOrEmpty(expr.TableAlias))
                {
                    sb.Append(context.SqlBuilder.ToSqlName(expr.TableAlias!));
                    sb.Append(".");
                }
                sb.Append(context.SqlBuilder.ToSqlName(columnName!));
            }
            if (columnAlias != null && !string.Equals(columnName, columnAlias, StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(" AS ");
                sb.Append(context.SqlBuilder.ToSqlName(columnAlias));
            }
        }
        /// <summary>
        /// 处理关联表过滤表达式（EXISTS 查询）。
        /// 完全通过 InnerExpr 控制关联条件。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="foreignExpr">要转换的关联表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, ForeignExpr foreignExpr, SqlBuildContext context)
        {
            if (foreignExpr.Foreign == null) throw new InvalidOperationException("ForeignExpr.Foreign is required.");

            var foreignTable = TableInfoProvider.Instance.GetTableView(foreignExpr.Foreign);
            if (foreignTable == null) throw new InvalidOperationException($"Table info not found for type {foreignExpr.Foreign}");

            string foreignAlias = string.IsNullOrEmpty(foreignExpr.Alias) ? NextAlias(context) : foreignExpr.Alias!;
            LogicExpr? joinedExpr = null;
            if (foreignExpr.AutoRelated && context.Table is not null)
            {
                // 关联条件按外键元数据推断，推断不到时退化为不带关联条件的 EXISTS
                string rootAlias = context.DefaultTableAliasName ?? Constants.DefaultTableAlias;
                joinedExpr = Expr.BuildRelatedLogic(context.Table.DefinitionType, rootAlias, foreignExpr.Foreign, foreignAlias);
            }

            using (context.BeginScope())
            {
                context.AddTableAlias(foreignAlias, foreignTable);
                context.TableArgs = foreignExpr.TableArgs;

                sb.Append("EXISTS(SELECT 1 FROM ");
                sb.Append(context.SqlBuilder.ToSqlName(context.FormatTableName(foreignTable.Definition.Name!)));
                sb.Append(" ");
                sb.Append(context.SqlBuilder.ToSqlName(foreignAlias));

                LogicExpr? whereExpr = foreignTable.Definition.ConstFilter & joinedExpr & foreignExpr.InnerExpr;
                sb.NewLine(context.Indent);
                int whereBegin = sb.Length;
                sb.Append("WHERE ");
                int lenBefore = sb.Length;
                using (context.BeginPriority(RootPriority))
                {
                    ToSqlInternal(ref sb, whereExpr, context);
                }
                // 过滤条件全为空时回退掉已输出的 WHERE 关键字
                if (sb.Length == lenBefore) sb.Length = whereBegin;

                sb.Append(")");
            }
        }

        /// <summary>
        /// 处理数据库函数表达式。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的函数表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, FunctionExpr expr, SqlBuildContext context)
        {
            context.SqlBuilder.BuildFunctionSql(ref sb, expr, context);
        }

        /// <summary>
        /// 处理 Lambda 封装表达式。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的 Lambda 表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, LambdaExpr expr, SqlBuildContext context)
        {
            using (context.BeginPriority(RootPriority))
            {
                ToSqlInternal(ref sb, expr.InnerExpr, context);
            }
        }

        /// <summary>
        /// 处理动态生成的 SQL 片段。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的动态片段表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, GenericSqlExpr expr, SqlBuildContext context)
        {
            sb.Append(expr.GenerateSql(context));
        }

        /// <summary>
        /// 处理 AND 表达式组合。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的 AND 表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, AndExpr expr, SqlBuildContext context)
        {
            int count = expr.Count;
            if (count == 0) return;
            int curPriority = GetPriority(expr);

            using (context.BeginPriority(curPriority))
            {
                bool first = true;
                for (int i = 0; i < count; i++)
                {
                    int lenBefore = sb.Length;
                    sb.NewLine(context.Indent, true);
                    if (!first) sb.Append(" AND ");
                    int lenWithJoin = sb.Length;

                    ToSqlInternal(ref sb, expr[i], context);

                    if (sb.Length == lenWithJoin)
                    {
                        // 当前项未产生任何输出，回退掉换行与连接符
                        sb.Length = lenBefore;
                    }
                    else
                    {
                        first = false;
                    }
                }
            }
        }

        /// <summary>
        /// 处理 OR 表达式组合。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的 OR 表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, OrExpr expr, SqlBuildContext context)
        {
            int count = expr.Count;
            if (count == 0) return;
            int curPriority = GetPriority(expr);
            using (context.BeginPriority(curPriority))
            {
                bool first = true;
                for (int i = 0; i < count; i++)
                {
                    int lenBefore = sb.Length;
                    sb.NewLine(context.Indent, true);
                    if (!first) sb.Append(" OR ");
                    int lenWithJoin = sb.Length;

                    ToSqlInternal(ref sb, expr[i], context);

                    if (sb.Length == lenWithJoin)
                    {
                        // 当前项未产生任何输出，回退掉换行与连接符
                        sb.Length = lenBefore;
                    }
                    else
                    {
                        first = false;
                    }
                }
            }
        }

        /// <summary>
        /// 处理值集合。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的值集合。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, ValueSet expr, SqlBuildContext context)
        {
            int count = expr.Count;
            if (count == 0) return;

            using (context.BeginPriority(RootPriority))
            {
                if (expr.JoinType == ValueJoinType.Concat)
                {
                    var subExprs = new List<string>();
                    var subSb = ValueStringBuilder.Create(64);
                    // 把累积的内容切分成独立的拼接项，其余表达式一律走标准转换路径
                    void Flush(ref ValueStringBuilder buffer)
                    {
                        if (buffer.Length > 0)
                        {
                            subExprs.Add(buffer.ToString());
                            buffer.Length = 0;
                        }
                    }
                    for (int i = 0; i < count; i++)
                    {
                        // 字符串常量优先输出为字面量，无法字面量化时回退到参数化
                        if (expr[i] is ValueExpr { IsConst: true, Value: string str }
                            && context.SqlBuilder.TryAppendSqlLiteral(ref subSb, str))
                        {
                            continue;
                        }
                        Flush(ref subSb);
                        ToSqlInternal(ref subSb, expr[i], context);
                        Flush(ref subSb);
                    }
                    Flush(ref subSb);
                    subSb.Dispose();
                    context.SqlBuilder.BuildConcatSql(ref sb, subExprs.ToArray());
                    return;
                }

                string joinStr = expr.JoinType == ValueJoinType.Blank ? " " : ",";
                bool first = true;
                for (int i = 0; i < count; i++)
                {
                    if (!first) sb.Append(joinStr);
                    ToSqlInternal(ref sb, expr[i], context);
                    first = false;
                }
            }
        }

        /// <summary>
        /// 处理排序项，渲染为 "field" 或 "field DESC"。
        /// </summary>
        private static void ToSql(ref ValueStringBuilder sb, OrderByItemExpr expr, SqlBuildContext context)
        {
            using (context.BeginPriority(RootPriority))
            {
                ToSqlInternal(ref sb, expr.Field, context);
            }
            if (!expr.Ascending) sb.Append(" DESC");
        }
    }
}
