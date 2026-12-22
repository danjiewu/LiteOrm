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
        /// 向 SQL 结果结构中添加 Select 相关的子查询片段。
        /// </summary>
        /// <param name="sql">目标 SQL 结果结构。</param>
        /// <param name="expr">要处理的子查询片段。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void AddSqlSegment(ref SqlValueStringBuilder sql, SelectExpr expr, SqlBuildContext context)
        {
            ToSqlInternal(ref sql.From, expr, context, MaxPriority);
            string aliasName = expr.Alias ?? NextAlias(context);
            sql.From.Append($" {aliasName}");
            context.AddTableAlias(aliasName, null);
        }

        /// <summary>
        /// 向 SQL 结果结构中添加 From 片段，同时合并筛选条件。
        /// </summary>
        /// <param name="sql">目标 SQL 结果结构。</param>
        /// <param name="expr">要处理的 From 片段。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void AddSqlSegment(ref SqlValueStringBuilder sql, FromExpr expr, SqlBuildContext context)
        {
            if (expr.Source == null) throw new InvalidOperationException("FromExpr.Source is required to render a FROM clause.");
            AddSqlSegmentInternal(ref sql, expr.Source, context);
            if (!context.SingleTable && expr.Joins != null)
            {
                foreach (var j in expr.Joins)
                {
                    ToSql(ref sql.From, j, context);
                }
            }
            LogicExpr? whereExpr = GetContextConstFilter(context) & expr.Where;
            if (whereExpr != null)
            {
                if (sql.Where.Length > 0) sql.Where.Append(" AND ");
                ToSqlInternal(ref sql.Where, whereExpr, context);
            }
        }

        /// <summary>
        /// 向 SQL 结果结构中添加数据源片段（表、CTE 等）。
        /// </summary>
        /// <param name="sql">目标 SQL 结果结构。</param>
        /// <param name="expr">要处理的数据源片段。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void AddSqlSegment(ref SqlValueStringBuilder sql, SourceExpr expr, SqlBuildContext context)
        {
            ToSqlInternal(ref sql.From, expr, context);
        }

        /// <summary>
        /// 向 SQL 结果结构中添加 Group By 分组片段。
        /// </summary>
        /// <param name="sql">目标 SQL 结果结构。</param>
        /// <param name="expr">要处理的 Group By 片段。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void AddSqlSegment(ref SqlValueStringBuilder sql, GroupByExpr expr, SqlBuildContext context)
        {
            AddSqlSegmentInternal(ref sql, expr.Source, context);
            if (expr.GroupBys != null && expr.GroupBys.Count > 0)
            {
                for (int i = 0; i < expr.GroupBys.Count; i++)
                {
                    if (sql.GroupBy.Length > 0) sql.GroupBy.Append(", ");
                    ToSqlInternal(ref sql.GroupBy, expr.GroupBys[i], context);
                }
            }
        }

        /// <summary>
        /// 向 SQL 结果结构中添加 Order By 排序片段。
        /// </summary>
        /// <param name="sql">目标 SQL 结果结构。</param>
        /// <param name="expr">要处理的 Order By 片段。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void AddSqlSegment(ref SqlValueStringBuilder sql, OrderByExpr expr, SqlBuildContext context)
        {
            AddSqlSegmentInternal(ref sql, expr.Source, context);
            if (expr.OrderBys != null && expr.OrderBys.Count > 0)
            {
                for (int i = 0; i < expr.OrderBys.Count; i++)
                {
                    if (sql.OrderBy.Length > 0) sql.OrderBy.Append(", ");
                    ToSqlInternal(ref sql.OrderBy, expr.OrderBys[i].Field, context);
                    if (!expr.OrderBys[i].Ascending) sql.OrderBy.Append(" DESC");
                }
            }
        }

        /// <summary>
        /// 向 SQL 结果结构中添加分页相关参数。
        /// </summary>
        /// <param name="sql">目标 SQL 结果结构。</param>
        /// <param name="expr">要处理的 Section 片段。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void AddSqlSegment(ref SqlValueStringBuilder sql, SectionExpr expr, SqlBuildContext context)
        {
            AddSqlSegmentInternal(ref sql, expr.Source, context);
            sql.Skip = expr.Skip;
            sql.Take = expr.Take;
        }

        /// <summary>
        /// 向 SQL 结果结构中添加 Having 过滤片段。
        /// </summary>
        /// <param name="sql">目标 SQL 结果结构。</param>
        /// <param name="expr">要处理的 Having 片段。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void AddSqlSegment(ref SqlValueStringBuilder sql, HavingExpr expr, SqlBuildContext context)
        {
            AddSqlSegmentInternal(ref sql, expr.Source, context);
            if (expr.Having != null)
            {
                ToSqlInternal(ref sql.Having, expr.Having, context);
            }
        }

        /// <summary>
        /// 处理 From 片段，根据 SingleTable 判断生成单表还是视图的 SQL。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="expr">要转换的 From 片段。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, FromExpr expr, SqlBuildContext context)
        {
            if (expr.Source == null) throw new InvalidOperationException("FromExpr.Source is required to render a FROM clause.");
            var sql = new SqlValueStringBuilder();
            try
            {
                AddSqlSegmentInternal(ref sql, expr.Source, context);
                sb.Append(sql.From.ToString());
            }
            finally
            {
                sql.Dispose();
            }
            if (!context.SingleTable && expr.Joins != null)
            {
                foreach (var j in expr.Joins)
                {
                    ToSql(ref sb, j, context);
                }
            }
            if (expr.Where != null)
            {
                sb.Append(" WHERE ");
                ToSqlInternal(ref sb, expr.Where, context);
            }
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
                ToSqlInternal(ref sb, joined.ConstFilter, context, AndPriority);
            }
        }

        /// <summary>
        /// 处理查询表达式，先分派各片段生成 SELECT 主体，再追加后续的集合查询分支。
        /// </summary>
        /// <param name="sb">用于接收 SQL 片段的字符串构建器。</param>
        /// <param name="select">要转换的查询表达式。</param>
        /// <param name="context">生成 SQL 的上下文环境。</param>
        private static void ToSql(ref ValueStringBuilder sb, SelectExpr select, SqlBuildContext context)
        {
            var sql = new SqlValueStringBuilder();
            AddSqlSegmentInternal(ref sql, select.Source, context);

            if (select.Selects == null || select.Selects.Count == 0)
            {
                sql.Select.Append("*");
            }
            else
            {
                for (int i = 0; i < select.Selects.Count; i++)
                {
                    if (i > 0) sql.Select.Append(", ");
                    sql.Select.NewLine(context.Indent, true);
                    ToSqlInternal(ref sql.Select, select.Selects[i], context);
                }
            }
            // 片段链中缺少 Where 片段时需补上常量过滤条件，确保其始终生效
            if (sql.Where.Length == 0) ToSqlInternal(ref sql.Where, GetContextConstFilter(context), context);
            context.SqlBuilder.BuildSelectSql(ref sql, ref sb, context.Indent);
            sql.Dispose();
            foreach (var next in select.NextSelects)
            {
                sb.NewLine(context.Indent);
                sb.Append(context.SqlBuilder.ToSelectSetTypeSql(next.SetType));
                sb.Append(" ");
                // 集合查询分支按 SelectSet 优先级渲染，嵌套集合查询时会自动补括号
                ToSqlInternal(ref sb, next, context, SelectSetPriority);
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
                ToSqlInternal(ref sb, expr.Value, context);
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
                    ToSqlInternal(ref sb, deleteWhere, context);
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
                    ToSqlInternal(ref sb, expr.Source, context);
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
                    ToSqlInternal(ref sb, set.Value, context, AddSubtractPriority);
                }
                LogicExpr? updateWhere = expr.Where & GetContextConstFilter(context);
                if (updateWhere != null)
                {
                    sb.NewLine(context.Indent);
                    sb.Append("WHERE ");
                    ToSqlInternal(ref sb, updateWhere, context);
                }
            }
        }
    }
}
