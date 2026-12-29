using LiteOrm.Common;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace LiteOrm
{
    /// <summary>
    /// 实体类的查询数据访问对象实现
    /// </summary>
    /// <typeparam name="T">实体类型</typeparam>
    /// <remarks>
    /// ObjectViewDAO&lt;T&gt; 是 IObjectViewDAO&lt;T&gt; 接口的实现，提供针对特定实体类型的查询操作。
    /// 
    /// 主要功能包括：
    /// 1. 单对象查询 - 根据主键获取单个实体对象
    /// 2. 列表查询 - 根据条件获取实体对象列表
    /// 3. 分页查询 - 支持带分页参数的查询操作
    /// 4. 存在性检查 - 检查实体是否存在于数据库中
    /// 5. 关联查询 - 支持多表关联查询以获取关联的实体数据
    /// 6. 异步查询 - 提供基于 Task 的异步查询方法
    /// 7. 动态条件查询 - 支持使用 Lambda 表达式或 Expr 对象构建动态查询条件
    /// 
    /// 该类继承自 DAOBase 并实现了相应的查询接口，
    /// 处理复杂的SQL生成、参数处理和数据映射工作。
    /// 它支持与 TableJoinAttribute 定义的多表关联进行查询。
    /// </remarks>
    [AutoRegister(Lifetime = Lifetime.Scoped)]
    public class ObjectViewDAO<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] T> : DAOBase, IObjectViewDAO<T>, IQuerySourceExecutor<T>
    {
        /// <summary>
        /// 初始化 <see cref="ObjectViewDAO{T}"/> 类的新实例。
        /// </summary>
        /// <param name="sessionManager">会话管理器，由依赖注入容器自动解析。</param>
        public ObjectViewDAO(SessionManager sessionManager)
            : base(sessionManager)
        {
        }

        #region 属性
        /// <summary>
        /// 实体对象类型
        /// </summary>
        public override Type ObjectType
        {
            [return: DynamicallyAccessedMembers(Constants.RegistedMemberTypes)]
            get { return typeof(T); }
        }

        /// <summary>
        /// 查询关联表
        /// </summary>
        public override SqlTable Table
        {
            get { return TableInfoProvider.GetTableView(ObjectType)!; }
        }

        /// <summary>
        /// <see cref="ObjectViewDAO{T}"/> 为视图DAO，视图DAO不支持增删改操作
        /// </summary>
        protected override bool IsView => true;

        /// <summary>
        /// 使用指定的参数创建新的DAO实例
        /// </summary>
        /// <param name="args">表名参数</param>
        /// <returns>新的DAO实例</returns>
        public ObjectViewDAO<T> WithArgs(params string[]? args)
        {
            if ((args is null || args.Length == 0) && (TableArgs is null || TableArgs.Length == 0))
                return this;
            ObjectViewDAO<T> newDAO = (MemberwiseClone() as ObjectViewDAO<T>)!;
            newDAO.TableArgs = args;
            return newDAO;
        }
        #endregion

        #region 预定义Command
        /// <summary>
        /// 实现获取对象操作的IDbCommand
        /// </summary>
        protected virtual PreparedSql MakeGetObjectSql()
        {           
            SqlBuildContext context = CreateSqlBuildContext(true);
            var paramValues = context.OutputParams;
            string where = MakeKeyCondition(context);

            string sql = $"{ExprSqlConverter.BuildCteSql(context)}SELECT {AllFields} \nFROM {From} \nWHERE {where}";
            return new PreparedSql(sql, paramValues);
        }


        /// <summary>
        /// 实现检查对象是否存在操作的IDbCommand
        /// </summary>
        protected virtual PreparedSql MakeObjectExistsSql()
        {
            ThrowExceptionIfNoKeys();            

            SqlBuildContext context = CreateSqlBuildContext(true);
            var paramValues = context.OutputParams;
            string where = MakeKeyCondition(context);

            string sql = $"{ExprSqlConverter.BuildCteSql(context)}SELECT 1 \nFROM {From} \nWHERE {where}";
            return new PreparedSql(sql, paramValues);
        }
        #endregion

        #region 方法

        /// <summary>
        /// 根据主键获取对象
        /// </summary>
        /// <param name="keys">主键，多个主键按照主键名顺序排列</param>
        /// <returns>可枚举结果对象，可通过FirstOrDefault()和FirstOrDefaultAsync()获取结果</returns>
        public virtual EnumerableResult<T> GetObject(params object[] keys)
        {
            ThrowExceptionIfWrongKeys(keys);
            var getObjectCommand = GetPreparedCommand("GetObject", MakeGetObjectSql, useCache: !HasConstFilter && !HasColumnExpressionExpr);
            for (int i = 0; i < TableDefinition.Keys.Count; i++)
            {
                var key = TableDefinition.Keys[i];
                getObjectCommand.Parameters[i].Value = key.ToDbValue(keys[i], SqlBuilder);
            }
            return new EnumerableResult<T>(getObjectCommand, DataReaderConverter.GetConverterByTable<T>(SqlBuilder));
        }


        /// <summary>
        /// 获取符合条件的对象个数
        /// </summary>
        /// <param name="expr">属性名与值的列表，若为null则表示没有条件</param>
        /// <returns>值结果对象，可通过GetValue()和GetValueAsync()获取结果</returns>
        public virtual ValueResult<int> Count(Expr expr)
        {
            QueryExpr query = expr.ToSource<T>();
            var countItem = new SelectItemExpr(Expr.Aggregate("Count", Expr.Const(1)));
            QueryExpr selectExpr = query.SetBranches.Count > 0
                ? new QueryExpr { Source = query, Selects = new List<SelectItemExpr> { countItem } }
                : query;
            if (selectExpr == query) query.Selects = new List<SelectItemExpr> { countItem };
            var prepared = selectExpr.ToPreparedSql(CreateSqlBuildContext());
            return new ValueResult<int>(this, prepared);
        }

        /// <summary>
        /// 判断对象是否存在
        /// </summary>
        /// <param name="o">对象</param>
        /// <returns>值结果对象，可通过GetValue()和GetValueAsync()获取结果</returns>
        public virtual ValueResult<bool> Exists(object o)
        {
            if (o is null) throw new ArgumentNullException("o");
            return ExistsKey(GetKeyValues(o));
        }

        /// <summary>
        /// 判断对象是否存在
        /// </summary>
        /// <param name="o">对象</param>
        /// <returns>值结果对象，可通过GetValue()和GetValueAsync()获取结果</returns>
        public virtual ValueResult<bool> Exists(T o)
        {
            if (o is null) throw new ArgumentNullException("o");
            return ExistsKey(GetKeyValues(o));
        }

        /// <summary>
        /// 判断主键对应的对象是否存在
        /// </summary>
        /// <param name="keys">主键，多个主键按照名称顺序排列</param>
        /// <returns>值结果对象，可通过GetValue()和GetValueAsync()获取结果</returns>
        public virtual ValueResult<bool> ExistsKey(params object[] keys)
        {
            ThrowExceptionIfWrongKeys(keys);
            // 只取常量 1，不含计算列；仅固定筛选影响缓存
            var objectExistsCommand = GetPreparedCommand("ExistsKey", MakeObjectExistsSql, useCache: !HasConstFilter);
            for (int i = 0; i < TableDefinition.Keys.Count; i++)
            {
                var key = TableDefinition.Keys[i];
                objectExistsCommand.Parameters[i].Value = key.ToDbValue(keys[i], SqlBuilder);
            }
            return new ValueResult<bool>(objectExistsCommand, (obj) => obj != null && Convert.ToInt32(obj) > 0);
        }

        /// <summary>
        /// 判断符合条件的对象是否存在
        /// </summary>
        /// <param name="expr">属性名与值的列表，若为null则表示没有条件</param>
        /// <returns>值结果对象，可通过GetValue()和GetValueAsync()获取结果</returns>
        public virtual ValueResult<bool> Exists(Expr expr)
        {
            QueryExpr query = expr.ToSource<T>();
            var existsItem = new SelectItemExpr(Expr.Const(1));
            QueryExpr selectExpr = query.SetBranches.Count > 0
                ? new QueryExpr { Source = query, Selects = new List<SelectItemExpr> { existsItem } }
                : query;
            if (selectExpr == query) query.Selects = new List<SelectItemExpr> { existsItem };
            var prepared = selectExpr.ToPreparedSql(CreateSqlBuildContext());
            return new ValueResult<bool>(this, prepared, (obj) => obj != null);
        }


        /// <summary>
        /// 根据条件查询对象集合。
        /// </summary>
        /// <param name="expr">查询表达式，为 null 时表示没有条件。</param>
        /// <returns>符合条件的对象集合。</returns>
        public virtual EnumerableResult<T> Search(Expr? expr = null)
        {
            expr = ToQueryExpr(expr!);
            var prepared = expr.ToPreparedSql(CreateSqlBuildContext());
            return new EnumerableResult<T>(this, prepared, DataReaderConverter.GetConverterByTable<T>(SqlBuilder));
        }

        /// <summary>
        /// 根据 Lambda 表达式查询对象集合。
        /// </summary>
        /// <param name="expr">Lambda 表达式，用于生成 SQL 查询。</param>
        /// <returns>符合条件的对象集合。</returns>
        public virtual EnumerableResult<T> Search(Expression<Func<IQueryable<T>, IQueryable<T>>> expr)
        {
            var seg = LambdaExprConverter.ToSqlSegment(expr);
            seg = ToQueryExpr(seg);
            var prepared = seg.ToPreparedSql(CreateSqlBuildContext());
            return new EnumerableResult<T>(this, prepared, DataReaderConverter.GetConverterByTable<T>(SqlBuilder));
        }

        /// <summary>
        /// 根据自定义 SELECT 表达式查询并转换为指定类型集合。
        /// </summary>
        /// <typeparam name="TResult">结果类型。</typeparam>
        /// <param name="selectExpr">SELECT 表达式。</param>
        /// <param name="readerFunc">读取器转换函数，为 null 时使用默认转换。</param>
        /// <returns>自定义类型的集合。</returns>
        public virtual EnumerableResult<TResult> SearchAs<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] TResult>(QueryExpr selectExpr, Func<AutoLockDataReader, TResult>? readerFunc = null)
        {
            selectExpr = ToQueryExpr(selectExpr);
            var prepared = selectExpr.ToPreparedSql(CreateSqlBuildContext());
            return new EnumerableResult<TResult>(this, prepared, readerFunc);
        }

        /// <summary>
        /// 根据自定义 SELECT 表达式查询并返回按列名投影的字典集合。
        /// </summary>
        /// <param name="selectExpr">SELECT 表达式。</param>
        /// <returns>每行一个按列名/别名作为 key 的字典集合。</returns>
        public virtual EnumerableResult<Dictionary<string, object?>> SearchAsDict(QueryExpr selectExpr)
        {
            selectExpr = ToQueryExpr(selectExpr);
            var prepared = selectExpr.ToPreparedSql(CreateSqlBuildContext());
            return new EnumerableResult<Dictionary<string, object?>>(this, prepared, DataReaderConverter.CreateDictionaryRowReader());
        }

        /// <summary>
        /// 执行 Lambda 表达式，并返回自定义类型集合。
        /// </summary>
        /// <typeparam name="TResult">结果类型</typeparam>
        /// <param name="expr">Lambda 表达式，用于生成 SQL 查询</param>
        /// <param name="readerFunc">用于从 IDataReader 读取结果的函数，为空时默认使用 <see cref="DataReaderConverter.GetConverterByTable{TResult}(IDbConverter)"/></param>
        /// <returns></returns>
        public virtual EnumerableResult<TResult> SearchAs<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] TResult>(Expression<Func<IQueryable<T>, IQueryable<TResult>>> expr, Func<AutoLockDataReader, TResult>? readerFunc = null)
        {
            var seg = LambdaExprConverter.ToSqlSegment(expr);
            seg = ToQueryExpr(seg);
            var prepared = seg.ToPreparedSql(CreateSqlBuildContext());
            return new EnumerableResult<TResult>(this, prepared, readerFunc);
        }

        /// <summary>
        /// 执行已构建好的 <see cref="IQueryable{T}"/> 查询，并返回指定结果类型集合。
        /// 查询根可以是任意 <see cref="IQueryable{T}"/>，不要求来自 <see cref="Expr.From{T}(string[])"/>。
        /// </summary>
        /// <typeparam name="TResult">结果元素类型，投影后类型或实体类型</typeparam>
        /// <param name="query">查询对象</param>
        /// <param name="readerFunc">用于从 IDataReader 读取结果的函数，为空时实体按列位置映射、投影按列名映射</param>
        /// <returns>符合条件的对象枚举，同时支持同步和异步操作</returns>
        public virtual EnumerableResult<TResult> SearchAs<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] TResult>(
            IQueryable<TResult> query, Func<AutoLockDataReader, TResult>? readerFunc = null)
        {
            if (query is null) throw new ArgumentNullException(nameof(query));

            SqlSegment segment = QuerySourceExprConverter.ToExpr(query);
            EnsureQueryRootType(segment);
            bool hasExplicitSelect = segment is QueryExpr q && (q.Selects.Count > 0 || q.SetBranches.Count > 0);
            bool mapAsEntity = typeof(TResult) == ObjectType && !hasExplicitSelect;
            QueryExpr selectExpr = ToQueryExpr(segment);
            var prepared = selectExpr.ToPreparedSql(CreateSqlBuildContext());
            readerFunc ??= mapAsEntity ? DataReaderConverter.GetConverterByTable<TResult>(SqlBuilder) : null;
            return new EnumerableResult<TResult>(this, prepared, readerFunc);
        }

        /// <summary>
        /// 执行已构建好的 <see cref="IQueryable{T}"/> 查询，并返回实体集合。
        /// </summary>
        /// <param name="query">查询对象</param>
        /// <returns>符合条件的实体枚举，同时支持同步和异步操作</returns>
        public virtual EnumerableResult<T> Search(IQueryable<T> query) => SearchAs<T>(query);

        #region IQuerySourceExecutor

        /// <summary>
        /// 把查询表达式包装成结果对象。实体类型按列位置映射，投影类型按列名映射。
        /// </summary>
        /// <typeparam name="TResult">结果元素类型。</typeparam>
        /// <param name="query">查询表达式。</param>
        /// <returns>可执行的结果对象。</returns>
        private EnumerableResult<TResult> CreateQueryResult<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] TResult>(Expr query)
        {
            EnsureQueryRootType(query);

            // 未显式 Select 时 ToQueryExpr 会用全列补齐，此时 TResult 是实体，必须按列位置映射；
            // 按列名映射（GetConverterBySchema）在 [Column("USER_NAME")] Name 这类映射上会失配
            bool hasExplicitSelect = query is QueryExpr q && (q.Selects.Count > 0 || q.SetBranches.Count > 0);
            bool mapAsEntity = typeof(TResult) == ObjectType && !hasExplicitSelect;
            QueryExpr selectExpr = ToQueryExpr(query);
            PreparedSql prepared = selectExpr.ToPreparedSql(CreateSqlBuildContext());
            Func<AutoLockDataReader, TResult>? readerFunc =
                mapAsEntity ? DataReaderConverter.GetConverterByTable<TResult>(SqlBuilder) : null;
            return new EnumerableResult<TResult>(this, prepared, readerFunc);
        }

        /// <summary>
        /// 校验查询的根表类型与当前 DAO 的实体类型一致，避免跨实体误用被 ToSource 静默改写。
        /// </summary>
        /// <param name="query">查询表达式。</param>
        private void EnsureQueryRootType(Expr query)
        {
            SqlSegment? current = query as SqlSegment;
            while (current?.Source is SqlSegment next) current = next;
            if (current is TableExpr table && table.Type is not null && table.Type != ObjectType)
                throw new ArgumentException(
                    $"The query is rooted at '{table.Type.Name}' but this DAO is for '{ObjectType.Name}'.");
        }

        /// <inheritdoc/>
        public IEnumerable<TResult> AsEnumerable<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] TResult>(Expr query)
        {
            using var result = CreateQueryResult<TResult>(query);
            foreach (TResult item in result) yield return item;
        }

        /// <inheritdoc/>
        public async IAsyncEnumerable<TResult> AsAsyncEnumerable<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] TResult>(
            Expr query, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            using var result = CreateQueryResult<TResult>(query);
            await foreach (TResult item in result.WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return item;
        }

        /// <inheritdoc/>
        public async Task<List<TResult>> ToListAsync<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] TResult>(
            Expr query, CancellationToken cancellationToken = default)
        {
            using var result = CreateQueryResult<TResult>(query);
            return await result.ToListAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public TResult FirstOrDefault<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] TResult>(Expr query)
        {
            using var result = CreateQueryResult<TResult>(query);
            return result.FirstOrDefault();
        }

        /// <inheritdoc/>
        public async Task<TResult> FirstOrDefaultAsync<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] TResult>(
            Expr query, CancellationToken cancellationToken = default)
        {
            using var result = CreateQueryResult<TResult>(query);
            return await result.FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public IEnumerable<T> AsEnumerable(Expr query) => AsEnumerable<T>(query);

        /// <inheritdoc/>
        public IAsyncEnumerable<T> AsAsyncEnumerable(Expr query, CancellationToken cancellationToken = default)
            => AsAsyncEnumerable<T>(query, cancellationToken);

        /// <inheritdoc/>
        public Task<List<T>> ToListAsync(Expr query, CancellationToken cancellationToken = default)
            => ToListAsync<T>(query, cancellationToken);

        /// <inheritdoc/>
        public T FirstOrDefault(Expr query) => FirstOrDefault<T>(query);

        /// <inheritdoc/>
        public Task<T> FirstOrDefaultAsync(Expr query, CancellationToken cancellationToken = default)
            => FirstOrDefaultAsync<T>(query, cancellationToken);

        #endregion

        /// <summary>
        /// 使用带参数的SQL查询
        /// </summary>
        /// <param name="sqlBody">查询SQL，使用插值字符串格式，可插入普通变量或 Expr。<see cref="LiteOrm.Common.ExprString"/></param>
        /// <param name="isFull">传入的是否是完整SQL，默认为 false</param>
        /// <returns>符合条件的对象枚举，同时支持同步和异步操作</returns>
        /// <example>
        /// <code>
        /// var users = objectViewDAO.Search($"WHERE {Expr.Prop("Age") > 20 }");
        /// </code>
        /// </example>
        public virtual EnumerableResult<T> Search([InterpolatedStringHandlerArgument("")] ref ExprString sqlBody, bool isFull = false)
        {
            string sql = isFull ? sqlBody.GetSql() : $"SELECT {AllFields} \nFROM {From} \n{sqlBody.GetSql()}";
            var prepared = new PreparedSql(sql, sqlBody.GetParams());
            return new EnumerableResult<T>(this, prepared, DataReaderConverter.GetConverterByTable<T>(SqlBuilder));
        }

        /// <summary>
        /// 使用带参数的SQL查询
        /// </summary>
        /// <param name="sqlBody">查询SQL，使用插值字符串格式，可插入普通变量或 Expr。<see cref="LiteOrm.Common.ExprString"/></param>
        /// <returns>符合条件的对象枚举，同时支持同步和异步操作</returns>
        /// <example>
        /// <code>
        /// var users = objectViewDAO.SearchAs&lt;User&gt;($"WHERE {Expr.Prop("Age") > 20 }");
        /// </code>
        /// </example>
        public virtual EnumerableResult<TResult> SearchAs<[DynamicallyAccessedMembers(Constants.RegistedMemberTypes)] TResult>([InterpolatedStringHandlerArgument("")] ref ExprString sqlBody)
        {
            return new EnumerableResult<TResult>(this, sqlBody.GetResult());
        }

        /// <summary>
        /// 使用带参数的 SQL 查询并返回按列名投影的字典集合。
        /// </summary>
        /// <param name="sqlBody">完整的查询SQL，使用插值字符串格式，可插入普通变量或 Expr。<see cref="LiteOrm.Common.ExprString"/></param>
        /// <returns>每行一个按列名/别名作为 key 的字典集合。</returns>
        public virtual EnumerableResult<Dictionary<string, object?>> SearchAsDict([InterpolatedStringHandlerArgument("")] ref ExprString sqlBody)
        {
            return new EnumerableResult<Dictionary<string, object?>>(this, sqlBody.GetResult(), DataReaderConverter.CreateDictionaryRowReader());
        }

        #endregion

        #region IObjectViewDAO Members

        /// <summary>
        /// 根据主键获取对象（接口实现）
        /// </summary>
        /// <param name="keys">主键，多个主键按照主键名顺序排列</param>
        /// <returns>对象，若存在则返回null</returns>
        IEnumerableResult IObjectViewDAO.GetObject(params object[] keys)
        {
            return GetObject(keys);
        }

        /// <summary>
        /// 根据条件查询，多个条件以逻辑与连接（接口实现）
        /// </summary>
        /// <param name="expr">属性名与值的列表，若为null则表示没有条件</param>
        /// <returns>符合条件的对象列表</returns>
        IEnumerableResult IObjectViewDAO.Search(Expr expr)
        {
            return Search(expr);
        }

        /// <summary>
        /// 使用带参数的SQL查询
        /// </summary>
        /// <param name="sqlBody">查询SQL，使用插值字符串格式，可插入普通变量或 Expr。<see cref="LiteOrm.Common.ExprString"/></param>
        /// <param name="isFull">传入的是否是完整SQL，默认为 false</param>
        /// <returns>符合条件的对象枚举，同时支持同步和异步操作</returns>
        /// <seealso cref="Search(ref ExprString, bool)"/>
        IEnumerableResult IObjectViewDAO.Search(ref ExprString sqlBody, bool isFull)
        {
            return Search(ref sqlBody, isFull);
        }


        #endregion

    }
}
