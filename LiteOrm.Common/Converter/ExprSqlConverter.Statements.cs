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
        /// 向 SQL 结果结构中添加查询表达式作为子查询数据源。
        /// </summary>
        /// <param name="sql">目标 SQL 结果结构。</param>
        /// <param name="expr">要处理的查询表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void AddSqlSegment(ref SqlValueStringBuilder sql, QueryExpr expr, SqlBuildContext context)
        {
            using (context.BeginPriority(MaxPriority))
            {
                ToSqlInternal(ref sql.From, expr, context);
            }
            string aliasName = expr.Alias ?? NextAlias(context);
            sql.From.Append($" {aliasName}");
            context.AddTableAlias(aliasName, null);
        }

        /// <summary>
        /// 向 SQL 结果结构中添加数据源片段（表、CTE 等）。
        /// </summary>
        /// <param name="sql">目标 SQL 结果结构。</param>
        /// <param name="expr">要处理的数据源片段。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void AddSqlSegment(ref SqlValueStringBuilder sql, SourceExpr expr, SqlBuildContext context)
        {
            using (context.BeginPriority(RootPriority))
            {
                ToSqlInternal(ref sql.From, expr, context);
            }
        }

        /// <summary>
        /// 将查询表达式的各子句填充到 SQL 结构。
        /// </summary>
        /// <param name="sql">目标 SQL 结果结构。</param>
        /// <param name="query">查询表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void FillQueryClauses(ref SqlValueStringBuilder sql, QueryExpr query, SqlBuildContext context)
        {
            if (query.Source == null) throw new InvalidOperationException("QueryExpr.Source is required to render a FROM clause.");
            AddSqlSegmentInternal(ref sql, query.Source, context);
            if (!context.SingleTable && query.Joins != null)
            {
                foreach (var j in query.Joins)
                {
                    ToSql(ref sql.From, j, context);
                }
            }
            LogicExpr? whereExpr = GetContextConstFilter(context) & query.Where;
            if (whereExpr != null)
            {
                if (sql.Where.Length > 0) sql.Where.Append(" AND ");
                using (context.BeginPriority(RootPriority))
                {
                    ToSqlInternal(ref sql.Where, whereExpr, context);
                }
            }
            if (query.GroupBys != null && query.GroupBys.Count > 0)
            {
                for (int i = 0; i < query.GroupBys.Count; i++)
                {
                    if (sql.GroupBy.Length > 0) sql.GroupBy.Append(", ");
                    using (context.BeginPriority(RootPriority))
                    {
                        ToSqlInternal(ref sql.GroupBy, query.GroupBys[i], context);
                    }
                }
            }
            if (query.Having != null)
            {
                using (context.BeginPriority(RootPriority))
                {
                    ToSqlInternal(ref sql.Having, query.Having, context);
                }
            }
            if (query.OrderBys != null && query.OrderBys.Count > 0)
            {
                for (int i = 0; i < query.OrderBys.Count; i++)
                {
                    if (sql.OrderBy.Length > 0) sql.OrderBy.Append(", ");
                    using (context.BeginPriority(RootPriority))
                    {
                        ToSqlInternal(ref sql.OrderBy, query.OrderBys[i].Field, context);
                    }
                    if (!query.OrderBys[i].Ascending) sql.OrderBy.Append(" DESC");
                }
            }
            sql.Skip = query.Skip;
            sql.Take = query.Take;
        }

        /// <summary>
        /// 处理视图的联接表，渲染为 "JOIN 表名 ON 条件"。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="joined">要渲染的联接表。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, JoinedTable joined, SqlBuildContext context)
        {
            sb.NewLine(context.Indent);
            sb.Append(joined.JoinType.ToString().ToUpperInvariant());
            sb.Append(" JOIN ");
            sb.Append(context.SqlBuilder.ToSqlName(context.FormatTableName(joined.TableDefinition.Name!)));
            sb.Append(" ");
            sb.Append(context.SqlBuilder.ToSqlName(joined.Name!));
            sb.Append(" ON ");

            context.AddTableAlias(joined.Name!, joined.TableDefinition);

            bool isFirst = true;
            int count = joined.ForeignKeys.Count;
            for (int i = 0; i < count; i++)
            {
                if (!isFirst) sb.Append(" AND ");
                joined.ForeignKeys[i].ToSql(ref sb, context);
                sb.Append(" = ");
                joined.ForeignPrimeKeys[i].ToSql(ref sb, context);
                isFirst = false;
            }

            if (joined.ConstFilter != null)
            {
                if (!isFirst) sb.Append(" AND ");
                using (context.BeginPriority(AndPriority))
                {
                    ToSqlInternal(ref sb, joined.ConstFilter, context);
                }
            }
        }

        /// <summary>
        /// 处理查询表达式，渲染单个查询块及其集合操作分支。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="query">要转换的查询表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, QueryExpr query, SqlBuildContext context)
        {
            var sql = new SqlValueStringBuilder();
            try
            {
                FillQueryClauses(ref sql, query, context);

                if (query.Selects == null || query.Selects.Count == 0)
                {
                    sql.Select.Append("*");
                }
                else
                {
                    for (int i = 0; i < query.Selects.Count; i++)
                    {
                        if (i > 0) sql.Select.Append(", ");
                        sql.Select.NewLine(context.Indent, true);
                        using (context.BeginPriority(RootPriority))
                        {
                            ToSqlInternal(ref sql.Select, query.Selects[i], context);
                        }
                    }
                }
                context.SqlBuilder.BuildQuerySql(ref sql, ref sb, context.Indent);

                if (query.SetBranches != null && query.SetBranches.Count > 0)
                {
                    foreach (var next in query.SetBranches)
                    {
                        if (next is null) continue;
                        sb.NewLine(context.Indent);
                        sb.Append(context.SqlBuilder.ToSetOperatorSql(next.SetOperator));
                        sb.Append(" ");
                        bool hasBranchClauses = (next.OrderBys != null && next.OrderBys.Count > 0) || next.Skip != 0 || next.Take != 0;
                        using (context.BeginPriority(hasBranchClauses ? MaxPriority : SelectSetPriority))
                        {
                            ToSqlInternal(ref sb, next, context);
                        }
                    }
                }
            }
            finally
            {
                sql.Dispose();
            }
        }

        /// <summary>
        /// 处理查询列项（带有 Alias）。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的查询列项。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, SelectItemExpr expr, SqlBuildContext context)
        {
            if (expr.Value is PropertyExpr propertyExpr)
            {
                ToSql(ref sb, propertyExpr, context, expr.Alias ?? propertyExpr.PropertyName);
            }
            else
            {
                using (context.BeginPriority(RootPriority))
                {
                    ToSqlInternal(ref sb, expr.Value, context);
                }
                if (!string.IsNullOrEmpty(expr.Alias))
                {
                    sb.Append(" AS ");
                    sb.Append(context.SqlBuilder.ToSqlName(expr.Alias!));
                }
            }
        }

        /// <summary>
        /// 生成 DELETE 语句对应的 SQL。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的删除表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, DeleteExpr expr, SqlBuildContext context)
        {
            using (context.BeginScope())
            {
                context.SingleTable = true; // Delete 语句强制单表，禁止生成多表关联的 Delete 语句
                sb.Append("DELETE FROM ");
                ToSql(ref sb, ResolveTargetTable(expr.Table, context), context);
                LogicExpr? deleteWhere = expr.Where & GetContextConstFilter(context);
                if (deleteWhere != null)
                {
                    sb.NewLine(context.Indent);
                    sb.Append("WHERE ");
                    using (context.BeginPriority(RootPriority))
                    {
                        ToSqlInternal(ref sb, deleteWhere, context);
                    }
                }
            }
        }

        /// <summary>
        /// 处理公共表表达式（CTE）。若 SqlBuilder 支持 CTE 则把节点收集到上下文（完整定义稍后统一生成 WITH 子句），
        /// 当前位置只输出别名；否则按内联子查询方式展开。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的 CTE 表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, CommonTableExpr expr, SqlBuildContext context)
        {
            if (context.SqlBuilder.SupportCteExpr)
            {
                if (string.IsNullOrEmpty(expr.Alias))
                {
                    throw new InvalidOperationException("CTE alias cannot be null or empty when rendering a CTE reference.");
                }
                // 收集自身（内部会先递归收集定义主体中引用的 CTE），保证 WITH 中的定义按依赖顺序排列
                context.AddCommonTableExpr(expr);
                sb.Append(context.SqlBuilder.ToSqlName(expr.Alias!));
            }
            else
            {
                if (expr.Source == null)
                {
                    throw new InvalidOperationException($"CTE '{expr.Alias}' cannot be inlined because its definition is unavailable.");
                }

                sb.Append("(");
                using (context.BeginScope())
                {
                    using (context.BeginPriority(RootPriority))
                    {
                        ToSqlInternal(ref sb, expr.Source, context);
                    }
                }
                sb.Append(") ");
                sb.Append(context.SqlBuilder.ToSqlName(expr.Alias!));
            }
        }

        /// <summary>
        /// 生成 UPDATE 语句对应的 SQL。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的更新表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, UpdateExpr expr, SqlBuildContext context)
        {
            TableExpr tableExpr = ResolveTargetTable(expr.Table, context);
            var table = TableInfoProvider.Instance.GetTableDefinition(tableExpr.Type!);
            if (table == null) throw new InvalidOperationException($"Table definition not found for type {tableExpr.Type}");
            using (context.BeginScope())
            {
                context.SingleTable = true; // Update 语句强制单表，禁止生成多表关联的 Update 语句
                sb.Append("UPDATE ");
                ToSql(ref sb, tableExpr, context);
                sb.NewLine(context.Indent);
                sb.Append("SET ");
                for (int i = 0; i < expr.Sets.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.NewLine(context.Indent, true);
                    var set = expr.Sets[i];
                    if (set.Property is null) throw new InvalidOperationException($"SetItem.Property is null at index {i} in UpdateExpr.Sets.");
                    SqlColumn? column = table.GetColumn(set.Property.PropertyName!);
                    if (column == null) throw new InvalidOperationException($"Property \"{set.Property}\" does not exist in type \"{tableExpr.Type!.FullName}\".");
                    sb.Append(context.SqlBuilder.ToSqlName(column.Name!));

                    sb.Append(" = ");
                    // 赋值右侧至少按算术表达式优先级渲染，比较等更低优先级表达式会自动补括号
                    using (context.BeginPriority(AddSubtractPriority))
                    {
                        ToSqlInternal(ref sb, set.Value, context);
                    }
                }
                LogicExpr? updateWhere = expr.Where & GetContextConstFilter(context);
                if (updateWhere != null)
                {
                    sb.NewLine(context.Indent);
                    sb.Append("WHERE ");
                    using (context.BeginPriority(RootPriority))
                    {
                        ToSqlInternal(ref sb, updateWhere, context);
                    }
                }
            }
        }
    }
}
