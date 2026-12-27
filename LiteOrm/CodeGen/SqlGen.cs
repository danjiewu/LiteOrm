using LiteOrm.Common;
using LiteOrm.Service;
using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace LiteOrm.CodeGen
{
    /// <summary>
    /// SQL 生成器类，负责将抽象表达式树 (Expr) 转换为针对特定数据库方言的 SQL 语句。
    /// </summary>
    /// <remarks>
    /// 该类作为表达式解析的入口，根据目标对象类型获取表元数据，并调用相应的 SqlBuilder 进行翻译。
    /// 支持参数化查询以防止 SQL 注入。
    /// </remarks>
    public class SqlGen : IExprStringBuildContext
    {
        /// <summary>
        /// 初始化 <see cref="SqlGen"/> 类的新实例。
        /// </summary>
        /// <param name="objectType">关联的实体对象类型，用于解析表名和列名。</param>
        public SqlGen(Type objectType)
        {
            ObjectType = objectType;
        }

        /// <summary>
        /// 获取当前操作的目标实体类型。
        /// </summary>
        public Type ObjectType { get; }

        /// <summary>
        /// 获取或设置表别名（例如在多表连接查询中使用）。
        /// </summary>
        public string? Alias { get; set; }

        /// <summary>
        /// 获取或设置表名模板参数（通常用于分表场景，如 Table_{0}）。
        /// </summary>
        public string[]? TableArgs { get; set; }

        /// <summary>
        /// 获取与设置当前实体类型关联的 SQL 构建器实例，用于生成特定数据库方言的 SQL 语句，默认为 LiteOrm.SqlBuilder.Instance 实例。
        /// </summary>
        public ISqlBuilder SqlBuilder { get; set; } = LiteOrm.SqlBuilder.Instance;

        /// <summary>
        /// 获取或设置 SQL 生成过程中使用的用户上下文，默认为 null（未提供身份来源）。
        /// 创建 <see cref="SqlBuildContext"/> 时会将该值传递给上下文的 <see cref="SqlBuildContext.UserContext"/>。
        /// </summary>
        public IUserContext? UserContext { get; set; }

        /// <summary>
        /// 创建一个新的 <see cref="SqlBuildContext"/> 实例，用于在 SQL 生成过程中维护上下文信息。
        /// </summary>
        /// <param name="initTable">指示是否初始化表信息。</param>
        /// <returns>返回一个新的 <see cref="SqlBuildContext"/> 实例。</returns>
        [UnconditionalSuppressMessage("Trimming", "IL2072",
            Justification = "ObjectType (runtime target entity type, guaranteed to be a [Table] type by the caller) is passed to GetTableView; its metadata is preserved via [Table] plus the source generator.")]
        public SqlBuildContext CreateSqlBuildContext(bool initTable = false)
        {
            SqlBuildContext context = initTable
                ? new SqlBuildContext(SqlBuilder, TableInfoProvider.Instance.GetTableView(ObjectType), Constants.DefaultTableAlias, TableArgs)
                : new SqlBuildContext(SqlBuilder) { TableArgs = TableArgs };
            context.UserContext = UserContext;
            return context;
        }

        /// <summary>
        /// 将逻辑表达式转换为具体的 SQL 生成结果。
        /// </summary>
        /// <param name="expr">要转换的表达式（如条件、计算等）。</param>
        /// <returns>包含 SQL 语句文本和对应参数集合的 <see cref="PreparedSql"/>。</returns>
        public PreparedSql ToSql(Expr expr)
        {     
            bool isFull = expr is UpdateExpr || expr is DeleteExpr || expr is QueryExpr;
            var context = CreateSqlBuildContext(!isFull);
            return expr.ToPreparedSql(context);
        }

        /// <summary>
        /// ExprString 方式生成 SQL 语句，直接接受一个格式化的字符串表达式<seealso cref="ExprString"/>。
        /// </summary>
        /// <param name="sqlBody">格式化的字符串表达式。</param>
        /// <returns>包含 SQL 语句文本和对应参数集合的 <see cref="PreparedSql"/>。</returns>
        public PreparedSql ToSql([InterpolatedStringHandlerArgument("")] ExprString sqlBody)
        {
            return new PreparedSql(sqlBody.GetSql(), sqlBody.GetParams());
        }        
    }
}
