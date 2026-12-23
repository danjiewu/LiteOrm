using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace LiteOrm.Common
{
    public partial class LambdaExprConverter
    {
        #region LINQ 方法处理器

        // LINQ 扩展方法处理器
        // LINQ 扩展方法处理器
        /// <summary>
        /// 处理 Where 调用，将条件转换并合并到查询表达式的 Where 或 Having。
        /// </summary>
        /// <param name="node">方法调用表达式节点</param>
        /// <returns>处理后的 Expr</returns>
        private Expr HandleWhere(MethodCallExpression node)
        {
            var src = ConvertInternal(node.Arguments[0]);
            var lambda = UnwrapLambda(node.Arguments[1]);

            if (src is QueryExpr querySource && querySource.Selects.Count == 0 && querySource.SetBranches.Count == 0
                && (querySource.GroupBys.Count > 0 || querySource.Having != null))
            {
                var havingLogic = ConvertHavingLambda(lambda, querySource.GroupBys.ToArray(), GetGroupKeyNames(querySource), querySource);
                querySource.Having &= havingLogic;
                return querySource;
            }

            SqlSegment? source = src as SqlSegment;

            ParameterExpression parameter = lambda.Parameters[0];
            string lastAlias = _currentAlias;
            _parameterAliases[parameter] = _currentAlias;
            // Where 的谓词参数没有独立的查询块，这里把它映射到源上的单表，
            // 使 ((IArged)x).TableArgs == [...] 这类分表条件能落到正确的表。
            bool registeredParamExpr = false;
            if (!_parameterExprs.ContainsKey(parameter))
            {
                TableExpr? predicateTable = GetSingleTable(source);
                if (predicateTable is not null && predicateTable.Alias == _currentAlias)
                {
                    _parameterExprs[parameter] = predicateTable;
                    registeredParamExpr = true;
                }
            }
            // Join 产生的元组参数需要按 Item1..ItemN 还原到各表，才能解析 x.Item2.Name
            ParameterExpression? tupleParam = RegisterTupleElements(lambda, src);

            // 将 Lambda 条件转换为 LogicExpr
            var newCondition = ConvertInternal(lambda.Body).AsLogic();

            if (tupleParam is not null) _tupleTrees.Remove(tupleParam);
            _parameterAliases.Remove(parameter);
            if (registeredParamExpr) _parameterExprs.Remove(parameter);
            _currentAlias = lastAlias;

            // 条件为 null 时（如纯 TableArgs 赋值），直接返回源不添加 WHERE
            if (newCondition is null)
                return src;

            if (source is QueryExpr query)
            {
                if (query.Selects.Count > 0 || query.SetBranches.Count > 0)
                    return new QueryExpr { Source = query, Where = newCondition };
                query.Where &= newCondition;
                return query;
            }

            if (source is SourceExpr sourceExpr)
            {
                return new QueryExpr { Source = sourceExpr, Where = newCondition };
            }

            throw new NotSupportedException($"The query source '{source?.GetType().Name ?? "null"}' does not support Where.");
        }

        /// <summary>
        /// 从查询源中取出唯一的表表达式（跳过嵌套查询块）。
        /// 用于把 Where 谓词参数映射到对应的表，从而支持 TableArgs 分表条件。
        /// </summary>
        /// <param name="source">查询源。</param>
        /// <returns>源是单表查询时返回该表，否则返回 null。</returns>
        private static TableExpr? GetSingleTable(SqlSegment? source)
        {
            SqlSegment? current = source;
            while (current is not null)
            {
                switch (current)
                {
                    case TableExpr tableExpr:
                        return tableExpr;
                    case QueryExpr queryExpr:
                        current = queryExpr.Source;
                        break;
                    default:
                        return null;
                }
            }
            return null;
        }

        /// <summary>
        /// 处理 OrderBy/OrderByDescending 并更新当前查询块或包装外层查询块。
        /// </summary>
        private Expr HandleOrderBy(MethodCallExpression node, bool asc)
        {
            Expr source = ConvertInternal(node.Arguments[0]);
            LambdaExpression lambda = UnwrapLambda(node.Arguments[1]);
            // Join 产生的元组参数需要按 Item1..ItemN 还原到各表，才能解析 x.Item2.Name
            ParameterExpression? tupleParam = RegisterTupleElements(lambda, source);
            // GroupBy 之后按 g.Key / 聚合结果排序时，需要走分组表达式转换
            QueryExpr? groupBySource = GetGroupBySource(source);
            Expr key = groupBySource is not null
                ? ConvertGroupedExpr(lambda.Body, lambda.Parameters[0], groupBySource.GroupBys.ToArray(), GetGroupKeyNames(groupBySource), groupBySource)
                : ConvertInternal(node.Arguments[1]);
            if (tupleParam is not null) _tupleTrees.Remove(tupleParam);
            var item = new OrderByItemExpr(key.AsValue(), asc);
            if (source is QueryExpr query)
            {
                if (query.Selects.Count > 0 || query.SetBranches.Count > 0)
                    return new QueryExpr { Source = query, OrderBys = new List<OrderByItemExpr> { item } };
                query.OrderBys.Add(item);
                return query;
            }
            if (source is SourceExpr sourceExpr)
                return new QueryExpr { Source = sourceExpr, OrderBys = new List<OrderByItemExpr> { item } };
            throw new NotSupportedException($"The query source '{source?.GetType().Name ?? "null"}' does not support OrderBy.");
        }

        /// <summary>
        /// 处理 ThenBy/ThenByDescending 并更新现有的排序列表。
        /// </summary>
        /// <param name="node">方法调用表达式节点</param>
        /// <param name="asc">是否升序</param>
        /// <returns>更新后的查询表达式</returns>
        private Expr HandleThenBy(MethodCallExpression node, bool asc)
        {
            if (ConvertInternal(node.Arguments[0]) is QueryExpr query && query.OrderBys.Count > 0)
            {
                LambdaExpression lambda = UnwrapLambda(node.Arguments[1]);
                ParameterExpression? tupleParam = RegisterTupleElements(lambda, query);
                QueryExpr? groupBySource = GetGroupBySource(query);
                Expr key = groupBySource is not null
                    ? ConvertGroupedExpr(lambda.Body, lambda.Parameters[0], groupBySource.GroupBys.ToArray(), GetGroupKeyNames(groupBySource), groupBySource)
                    : ConvertInternal(node.Arguments[1]);
                if (tupleParam is not null) _tupleTrees.Remove(tupleParam);
                query.OrderBys.Add(new OrderByItemExpr(key.AsValue(), asc));
                return query;
            }
            throw new InvalidOperationException("ThenBy must follow OrderBy.");
        }

        /// <summary>
        /// 从查询源中取出当前分组查询块。
        /// </summary>
        private static QueryExpr? GetGroupBySource(Expr? source)
        {
            if (source is QueryExpr query && query.GroupBys.Count > 0 && query.Selects.Count == 0 && query.SetBranches.Count == 0)
                return query;
            return null;
        }

        /// <summary>
        /// 取出分组表达式的匿名键成员名序列。
        /// </summary>
        private string[]? GetGroupKeyNames(QueryExpr? queryExpr)
            => queryExpr is not null && _groupKeyNames.TryGetValue(queryExpr, out var names) ? names : null;

        /// <summary>
        /// 处理 Skip 调用，转换为查询表达式的 Skip。
        /// </summary>
        /// <param name="node">方法调用表达式节点</param>
        /// <returns>QueryExpr</returns>
        private Expr HandleSkip(MethodCallExpression node)
        {
            var source = ConvertInternal(node.Arguments[0]);
            var v = System.Convert.ToInt32(Evaluate(node.Arguments[1]));
            if (source is QueryExpr query)
            {
                if (query.SetBranches.Count > 0) return new QueryExpr { Source = query, Skip = v };
                query.Skip = v;
                return query;
            }
            if (source is SourceExpr sourceExpr) return new QueryExpr { Source = sourceExpr, Skip = v };
            throw new NotSupportedException($"The query source '{source?.GetType().Name ?? "null"}' does not support Skip.");
        }

        /// <summary>
        /// 处理 Take 调用，转换为查询表达式的 Take。
        /// </summary>
        /// <param name="node">方法调用表达式节点</param>
        /// <returns>QueryExpr</returns>
        private Expr HandleTake(MethodCallExpression node)
        {
            var source = ConvertInternal(node.Arguments[0]);
            var v = System.Convert.ToInt32(Evaluate(node.Arguments[1]));
            if (source is QueryExpr query)
            {
                if (query.SetBranches.Count > 0) return new QueryExpr { Source = query, Take = v };
                query.Take = v;
                return query;
            }
            if (source is SourceExpr sourceExpr) return new QueryExpr { Source = sourceExpr, Take = v };
            throw new NotSupportedException($"The query source '{source?.GetType().Name ?? "null"}' does not support Take.");
        }

        /// <summary>
        /// 处理 GroupBy 调用，将 key 表达式转换为 ValueSet 或单独的 ValueTypeExpr。
        /// </summary>
        /// <param name="node">方法调用表达式节点</param>
        /// <returns>QueryExpr</returns>
        private Expr HandleGroupBy(MethodCallExpression node)
        {
            Expr source = ConvertInternal(node.Arguments[0]);
            if (source is not SourceExpr sourceExpr)
                throw new NotSupportedException($"The query source '{source?.GetType().Name ?? "null"}' does not support GroupBy.");
            LambdaExpression lambda = UnwrapLambda(node.Arguments[1]);
            // Join 产生的元组参数需要按 Item1..ItemN 还原到各表，才能解析 x.Item2.Name
            ParameterExpression? tupleParam = RegisterTupleElements(lambda, source);
            Expr k = ConvertInternal(node.Arguments[1]);
            if (tupleParam is not null) _tupleTrees.Remove(tupleParam);
            var groupByExpr = sourceExpr.GroupBy(k is ValueSet vs ? vs.Cast<ValueTypeExpr>().ToArray() : new[] { k.AsValue() });

            // 匿名键的分组字段名与 GroupBys 顺序一致，记录下来以支持后续 g.Key.Member 访问
            if (groupByExpr is QueryExpr gbe && lambda.Body is NewExpression newExpr && newExpr.Members is not null)
            {
                var names = new string[newExpr.Members.Count];
                for (int i = 0; i < names.Length; i++) names[i] = newExpr.Members[i].Name;
                _groupKeyNames[gbe] = names;
            }

            return groupByExpr;
        }

        /// <summary>
        /// 将针对 GroupBy 的 Lambda 表达式转换为 Having 子句逻辑表达式。
        /// </summary>
        /// <param name="lambda">要转换的 Lambda 表达式</param>
        /// <param name="groupKeys">分组键集合</param>
        /// <param name="groupKeyNames">匿名分组键的成员名序列，可为 null</param>
        /// <param name="groupSource">分组前的查询源，用于解析聚合字段中的元组元素</param>
        /// <returns>转换后的 LogicExpr</returns>
        private LogicExpr ConvertHavingLambda(LambdaExpression lambda, ValueTypeExpr[]? groupKeys, string[]? groupKeyNames = null, Expr? groupSource = null)
        {
            var expr = ConvertGroupedExpr(lambda.Body, lambda.Parameters[0], groupKeys, groupKeyNames, groupSource);
            return expr.AsLogic()!;
        }

        /// <summary>
        /// 处理 Select 调用，支持 GroupBy 后的 Select 情形。
        /// </summary>
        /// <param name="node">方法调用表达式节点</param>
        /// <returns>QueryExpr</returns>
        private Expr HandleSelect(MethodCallExpression node)
        {
            Expr rawSource = ConvertInternal(node.Arguments[0]);
            var lambda = UnwrapLambda(node.Arguments[1]);

            // 检查是否是 GroupBy 后的 Select
            var groupBySource = GetGroupBySource(rawSource);

            // 转换 Select 的选择表达式；Join 产生的元组参数需按 Item1..ItemN 还原到各表
            ParameterExpression? tupleParam = RegisterTupleElements(lambda, rawSource);
            var selectItems = ConvertSelectLambda(lambda, groupBySource?.GroupBys.ToArray(), GetGroupKeyNames(groupBySource), groupBySource);
            if (tupleParam is not null) _tupleTrees.Remove(tupleParam);

            if (rawSource is not SourceExpr sourceExpr)
                throw new NotSupportedException($"The query source '{rawSource?.GetType().Name ?? "null"}' does not support Select.");

            QueryExpr selectExpr;
            if (sourceExpr is QueryExpr query)
            {
                if (query.Selects.Count == 0 && query.SetBranches.Count == 0)
                {
                    query.Selects = selectItems.ToList();
                    selectExpr = query;
                }
                else
                {
                    selectExpr = new QueryExpr { Source = query, Selects = selectItems.ToList() };
                }
            }
            else
            {
                selectExpr = new QueryExpr { Source = sourceExpr, Selects = selectItems.ToList() };
            }

            // 为查询块生成别名
            _currentAlias = selectExpr.Alias = _aliasCounter.NextAlias();

            return selectExpr;
        }

        /// <summary>
        /// 转换 Select Lambda 表达式（支持 GroupBy 后的 Select）
        /// </summary>
        /// <param name="lambda">要转换的 Lambda 表达式</param>
        /// <param name="groupKeys">用于分组时的键集合</param>
        /// <param name="groupKeyNames">匿名分组键的成员名序列，可为 null</param>
        /// <param name="groupSource">分组前的查询源，用于解析聚合字段中的元组元素</param>
        /// <returns>SelectItemExpr 数组</returns>
        private SelectItemExpr[] ConvertSelectLambda(LambdaExpression lambda, ValueTypeExpr[]? groupKeys, string[]? groupKeyNames = null, Expr? groupSource = null)
        {
            var body = lambda.Body;
            var lambdaParam = lambda.Parameters[0];

            // 处理 NewExpression (匿名对象)
            if (body is NewExpression newExpr)
            {
                var items = new List<SelectItemExpr>();
                for (int i = 0; i < newExpr.Arguments.Count; i++)
                {
                    var arg = newExpr.Arguments[i];
                    var item = ConvertGroupedExpr(arg, lambdaParam, groupKeys, groupKeyNames, groupSource);
                    if (item is not null)
                    {
                        var selectItem = new SelectItemExpr(item.AsValue());
                        if (newExpr.Members != null && i < newExpr.Members.Count)
                        {
                            selectItem.Alias = newExpr.Members[i].Name;
                        }
                        items.Add(selectItem);
                    }
                }
                return items.ToArray();
            }

            // 处理 MemberInitExpression（命名类型初始化，如 new MyView { Prop = expr, ... }）
            if (body is MemberInitExpression memberInit)
            {
                var items = new List<SelectItemExpr>();
                foreach (var binding in memberInit.Bindings)
                {
                    if (binding is MemberAssignment assignment)
                    {
                        var item = ConvertGroupedExpr(assignment.Expression, lambdaParam, groupKeys, groupKeyNames, groupSource);
                        if (item is not null)
                            items.Add(new SelectItemExpr(item.AsValue(), assignment.Member.Name));
                    }
                }
                return items.ToArray();
            }

            // 处理单个选择
            var singleItem = ConvertGroupedExpr(body, lambdaParam, groupKeys, groupKeyNames, groupSource);
            return singleItem is not null ? new[] { new SelectItemExpr(singleItem.AsValue()) } : Array.Empty<SelectItemExpr>();
        }

        /// <summary>
        /// 转换分组后的表达式（支持 g.Key 和 g.Count() 等分组特有的访问，也支持二元运算如 g.Count() > 1）
        /// </summary>
        /// <param name="arg">要转换的表达式节点</param>
        /// <param name="lambdaParam">Lambda 表达式的参数</param>
        /// <param name="groupKeys">分组键集合</param>
        /// <param name="groupKeyNames">匿名分组键的成员名序列，可为 null</param>
        /// <param name="groupSource">分组前的查询源，用于解析聚合字段中的元组元素</param>
        /// <returns>转换后的 Expr</returns>
        private Expr ConvertGroupedExpr(Expression arg, ParameterExpression lambdaParam, ValueTypeExpr[]? groupKeys, string[]? groupKeyNames = null, Expr? groupSource = null)
        {
            // 如果是 MemberAccess (如 g.Key) 
            if (arg is MemberExpression memberExpr)
            {
                // 元组元素访问（x.Item2.Name）需要还原到对应表别名，优先于普通列处理
                if (TryResolveTupleElement(memberExpr, out TableExpr? tupleElement))
                {
                    string? elementAlias = tupleElement!.Alias;
                    if (elementAlias == _currentAlias) elementAlias = null;
                    if (memberExpr.Member is PropertyInfo tupleProperty)
                        return new PropertyExpr(tupleProperty.Name) { TableAlias = elementAlias };
                    if (memberExpr.Member is FieldInfo tupleField)
                        return new PropertyExpr(tupleField.Name) { TableAlias = elementAlias };
                }

                // 指向嵌套元组分支时无法映射到列，明确报错而不是渲染成 [Item1]
                if (IsNestedTupleAccess(memberExpr))
                    throw new NotSupportedException(
                        $"'{memberExpr}' refers to a nested tuple element and cannot be used as a column. " +
                        $"Access a concrete table element instead, for example x.Item1.Item2.Column.");

                // g.Key.Member：匿名分组键按成员名映射到对应的分组键表达式
                if (groupKeys is not null && groupKeyNames is not null
                    && memberExpr.Expression is MemberExpression keyAccess
                    && keyAccess.Member.Name == "Key"
                    && IsParameterAccess(keyAccess.Expression, lambdaParam))
                {
                    int keyIndex = Array.IndexOf(groupKeyNames, memberExpr.Member.Name);
                    if (keyIndex >= 0 && keyIndex < groupKeys.Length) return groupKeys[keyIndex];
                }

                // 检查是否是 lambda 参数的成员访问
                if (IsParameterAccess(memberExpr.Expression, lambdaParam))
                {
                    var memberName = memberExpr.Member.Name;

                    // 检查是否是 Key 访问；多字段分组键整体访问时返回值集合
                    if (memberName == "Key" && groupKeys?.Length > 0)
                    {
                        return groupKeys.Length == 1
                            ? groupKeys[0]
                            : new ValueSet(ValueJoinType.List, groupKeys);
                    }

                    // 其他成员访问
                    return Expr.Prop(memberName);
                }
            }

            // 如果是 MethodCallExpression (如 g.Count() 或 Enumerable.Count(g))
            if (arg is MethodCallExpression methodCall)
            {
                // 聚合函数名映射
                var aggregateName = GetAggregateName(methodCall.Method.Name);
                if (aggregateName != null)
                {
                    Expression? aggregateTarget = null;
                    Expression? fieldExpr = null;

                    if (methodCall.Object != null && IsParameterAccess(methodCall.Object, lambdaParam))
                    {
                        aggregateTarget = methodCall.Object;
                        if (methodCall.Arguments.Count > 0) fieldExpr = methodCall.Arguments[0];
                    }
                    else if (methodCall.Arguments.Count > 0 && IsParameterAccess(methodCall.Arguments[0], lambdaParam))
                    {
                        aggregateTarget = methodCall.Arguments[0];
                        if (methodCall.Arguments.Count > 1) fieldExpr = methodCall.Arguments[1];
                        else fieldExpr = methodCall.Arguments[0];
                    }

                    if (aggregateTarget != null)
                    {
                        // 获取聚合字段
                        ValueTypeExpr aggregateArg = Expr.Const(1);

                        // 如果有第二个参数 (字段选择器)
                        if (fieldExpr != null && fieldExpr != aggregateTarget)
                        {
                            if (fieldExpr is LambdaExpression fieldLambda)
                            {
                                // 分组元素可能是 Join 产生的元组，聚合选择器中的 x.ItemN.Column
                                // 需要按分组前的查询源还原到对应表别名。
                                ParameterExpression? aggregateTupleParam = null;
                                if (groupSource is not null)
                                    aggregateTupleParam = RegisterTupleElements(fieldLambda, groupSource);

                                if (aggregateTupleParam is not null)
                                {
                                    try
                                    {
                                        aggregateArg = ConvertInternal(fieldLambda.Body).AsValue();
                                    }
                                    finally
                                    {
                                        _tupleTrees.Remove(aggregateTupleParam);
                                    }
                                }
                                else if (fieldLambda.Body is MemberExpression me)
                                {
                                    aggregateArg = Expr.Prop(me.Member.Name);
                                }
                            }
                            else if (fieldExpr is MemberExpression me2)
                            {
                                aggregateArg = Expr.Prop(me2.Member.Name);
                            }
                        }

                        return new FunctionExpr(aggregateName, aggregateArg) { IsAggregate = true };
                    }
                }
            }

            // 处理二元运算 (如 g.Count() > 1)
            if (arg is BinaryExpression binary)
            {
                var left = ConvertGroupedExpr(binary.Left, lambdaParam, groupKeys, groupKeyNames, groupSource);
                var right = ConvertGroupedExpr(binary.Right, lambdaParam, groupKeys, groupKeyNames, groupSource);

                // Logic operation
                if (binary.NodeType == ExpressionType.AndAlso || binary.NodeType == ExpressionType.And)
                    return left.AsLogic()!.And(right.AsLogic()!);
                if (binary.NodeType == ExpressionType.OrElse || binary.NodeType == ExpressionType.Or)
                    return left.AsLogic()!.Or(right.AsLogic()!);

                // Other binary operators
                var op = binary.NodeType switch
                {
                    ExpressionType.Equal => LogicOperator.Equal,
                    ExpressionType.NotEqual => LogicOperator.NotEqual,
                    ExpressionType.GreaterThan => LogicOperator.GreaterThan,
                    ExpressionType.GreaterThanOrEqual => LogicOperator.GreaterThanOrEqual,
                    ExpressionType.LessThan => LogicOperator.LessThan,
                    ExpressionType.LessThanOrEqual => LogicOperator.LessThanOrEqual,
                    _ => (object?)null
                };

                if (op is LogicOperator lo) return new LogicBinaryExpr(left.AsValue(), lo, right.AsValue());
            }

            // 避免对 naked parameter 调用 ConvertInternal，这会触发 NotSupportedException
            if (IsParameterAccess(arg, lambdaParam)) return null!;

            // 回退到普通转换
            return ConvertInternal(arg);
        }

        /// <summary>
        /// Exists 方法处理器：将 Expr.Exists{T}(lambda) 转换为 ForeignExpr。
        /// </summary>
#if NET8_0_OR_GREATER
        [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "ParameterExpression.Type returns a runtime-known Type; properties are preserved via [Table] entities through the source generator; under AOT, ensure entity types are registered.")]
#endif
        private Expr HandleExists(MethodCallExpression node)
        {
            if (node.Arguments.Count == 1)
            {
                Expression lambdaArg = node.Arguments[0];
                if (lambdaArg is UnaryExpression unaryExpr && unaryExpr.NodeType == ExpressionType.Quote)
                {
                    lambdaArg = unaryExpr.Operand;
                }
                var lambda = lambdaArg as LambdaExpression;
                if (lambda != null)
                {
                    ParameterExpression parameter = lambda.Parameters[0];
                    var lastAlias = _currentAlias;
                    // 为 Lambda 参数生成一个新的别名并缓存
                    _currentAlias = _parameterAliases[parameter] = _aliasCounter.NextAlias();
                    // 创建 ForeignExpr 并缓存到 _parameterArgs
                    var foreignExpr = new ForeignExpr(parameter.Type) { Alias = _currentAlias };
                    // 将参数与 ForeignExpr 关联，以便在转换 Lambda.Body 时正确解析参数访问
                    _parameterExprs[parameter] = foreignExpr;

                    // 转换 Lambda.Body，得到内部的 LogicExpr
                    foreignExpr.InnerExpr = ConvertInternal(lambda.Body).AsLogic();

                    // 转换完成后清理缓存，恢复之前的别名
                    _parameterExprs.Remove(parameter);
                    _parameterAliases.Remove(parameter);
                    _currentAlias = lastAlias;
                    if (node.Method.Name == nameof(Expr.ExistsRelated)) foreignExpr.AutoRelated = true;
                    return foreignExpr;
                }
            }
            return null!;
        }

        /// <summary>
        /// From / FromRelated 方法处理器：将 <c>Expr.From&lt;T&gt;()</c> 转换为 <see cref="TableExpr"/>，
        /// <c>Expr.FromRelated&lt;T&gt;()</c> 在此基础上按关联元数据推断关联条件并包一层带 Where 的 <see cref="QueryExpr"/>。
        /// </summary>
        /// <param name="node">方法调用表达式节点</param>
        /// <returns>表表达式，或带关联条件的筛选表达式</returns>
#if NET8_0_OR_GREATER
        [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Generic argument type comes from the lambda itself; properties are preserved via [Table] entities through the source generator.")]
        [UnconditionalSuppressMessage("Trimming", "IL2062", Justification = "The generic argument type of Expr.From<T> is resolved from the lambda's method call; entity types must be registered via [Table] under AOT.")]
#endif
        private Expr HandleFrom(MethodCallExpression node)
        {
            Type[] genericArgs = node.Method.GetGenericArguments();
            if (genericArgs.Length != 1)
                throw new ArgumentException($"Method {node.Method.Name} must have exactly one generic argument.", nameof(node));

            Type entityType = genericArgs[0];
            string alias = _aliasCounter.NextAlias();
            var tableExpr = new TableExpr(entityType) { Alias = alias };
            if (node.Arguments.Count > 0)
                tableExpr.TableArgs = EvaluateTableArgs(node.Arguments[0]);

            if (node.Method.Name != nameof(Expr.FromRelated)) return tableExpr;

            // FromRelated 以当前根参数的表作为关联源，推断不到关联关系时退化为普通 From
            Type? rootType = _tableExpr?.Type;
            string? rootAlias = _tableExpr?.Alias;
            if (rootType == null || rootAlias == null) return tableExpr;

            LogicExpr? related = Expr.BuildRelatedLogic(rootType, rootAlias, entityType, alias);
            return related is null ? tableExpr : new QueryExpr { Source = tableExpr, Where = related };
        }

        /// <summary>
        /// Join / JoinRelated 方法处理器：把右表以 <see cref="TableJoinExpr"/> 形式追加到 <see cref="QueryExpr"/> 的 Joins 中。
        /// 左源是 <see cref="TableExpr"/> 时新建 <see cref="QueryExpr"/>，已是 <see cref="QueryExpr"/> 时在其上追加，从而支持多级连接。
        /// </summary>
        /// <param name="node">方法调用表达式节点</param>
        /// <returns>包含连接信息的 <see cref="QueryExpr"/></returns>
#if NET8_0_OR_GREATER
        [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Generic argument types come from the join call itself; properties are preserved via [Table] entities through the source generator.")]
        [UnconditionalSuppressMessage("Trimming", "IL2062", Justification = "The right-hand entity types are resolved from the generic arguments of Join; entity types must be registered via [Table] under AOT.")]
#endif
        private Expr HandleJoin(MethodCallExpression node)
        {
            // 每次连接只追加一张表，右表类型即连接方法的泛型实参
            IReadOnlyList<Type> rightTypes = ResolveJoinRightTypes(node);
            // 实例方法的接收者在 Object 上；扩展方法的接收者是第一个参数
            Expression sourceExpression = node.Object
                ?? (node.Arguments.Count > 0 ? node.Arguments[0] : throw new ArgumentException($"Join source is missing on {node.Method.Name}.", nameof(node)));
            Expr left = ConvertInternal(sourceExpression);

            // 左源统一收敛到 QueryExpr：TableExpr 作为主表新建，QueryExpr 直接复用以便追加后续连接
            QueryExpr from;
            if (left is QueryExpr existingQuery) from = existingQuery;
            else if (left is TableExpr tableExpr) from = new QueryExpr { Source = tableExpr };
            else
                throw new ArgumentException($"Join source must be a table or an existing query block, but got {left?.GetType().Name}.", nameof(node));

            var joinTables = new List<TableExpr>(rightTypes.Count);
            foreach (Type rightType in rightTypes)
            {
                joinTables.Add(new TableExpr(rightType) { Alias = _aliasCounter.NextAlias() });
            }

            // 先构造右表别名并计算 ON 条件，再统一追加到连接链
            LambdaExpression? on = GetJoinLambda(node);
            LogicExpr?[] conditions = BuildJoinConditions(node, from, joinTables, on, out TableExpr?[] relatedLeftTables);
            TableJoinType? explicitJoinType = GetJoinTypeArgument(node);
            for (int i = 0; i < joinTables.Count; i++)
            {
                TableExpr joinTable = joinTables[i];
                LogicExpr? condition = conditions[i];
                var joinExpr = new TableJoinExpr(joinTable, condition)
                {
                    // 没有条件的连接段使用 CROSS JOIN，避免生成缺少 ON 的 LEFT JOIN
                    JoinType = condition is null
                        ? TableJoinType.Cross
                        : ResolveJoinType(node.Method.Name, explicitJoinType, relatedLeftTables[i] ?? from.Source as TableExpr, joinTable.Type!)
                };
                from.Joins.Add(joinExpr);
            }
            return from;
        }

        /// <summary>
        /// 从 Join / JoinRelated 的方法泛型实参解析右表类型。
        /// </summary>
        private static IReadOnlyList<Type> ResolveJoinRightTypes(MethodCallExpression node)
        {
            // 连接方法只追加一张表，右表类型即方法自身的泛型实参
            Type[] typeArguments = node.Method.GetGenericArguments();
            if (typeArguments.Length == 0)
                throw new ArgumentException(
                    $"Cannot resolve the joined table type from {node.Method.Name}: the join method has no generic argument.",
                    nameof(node));
            return typeArguments;
        }

        /// <summary>
        /// 构造 Join 的 ON 条件数组。Join 使用显式条件，并按条件中引用到的右表拆分到对应的 JOIN 段；
        /// JoinRelated 使用自动推断的关联条件，若同时提供了显式条件则两者按 AND 合并。
        /// </summary>
        /// <param name="node">Join / JoinRelated 方法调用。</param>
        /// <param name="from">当前连接链。</param>
        /// <param name="joinTables">本次要追加的右表。</param>
        /// <param name="on">显式连接条件，可能为 null。</param>
        /// <param name="relatedLeftTables">JoinRelated 推断出关联关系的左表；Join 时为 null。</param>
        /// <returns>每个右表对应的 ON 条件。</returns>
        private LogicExpr?[] BuildJoinConditions(MethodCallExpression node, QueryExpr from, IReadOnlyList<TableExpr> joinTables, LambdaExpression? on, out TableExpr?[] relatedLeftTables)
        {
            bool isRelated = node.Method.Name == nameof(QuerySource<object>.JoinRelated);
            bool hasExplicitOn = on is not null;
            var conditions = new LogicExpr?[joinTables.Count];
            relatedLeftTables = new TableExpr?[joinTables.Count];

            if (isRelated)
            {
                // 按关联顺序从后向前匹配：优先用最近加入的连接表推断，最后才回退到主表
                var leftCandidates = new List<TableExpr>(from.Joins.Count + 1);
                for (int i = from.Joins.Count - 1; i >= 0; i--)
                {
                    if (from.Joins[i].Source is TableExpr joinedTable)
                        leftCandidates.Add(joinedTable);
                }
                if (from.Source is TableExpr rootTable)
                    leftCandidates.Add(rootTable);

                if (leftCandidates.Count == 0)
                    throw new InvalidOperationException($"{node.Method.Name} requires a table as the join source.");

                for (int i = 0; i < joinTables.Count; i++)
                {
                    TableExpr joinTable = joinTables[i];
                    LogicExpr? autoRelated = null;
                    TableExpr? matchedLeftTable = null;
                    foreach (TableExpr candidate in leftCandidates)
                    {
                        if (candidate.Type is null || candidate.Alias is null) continue;
                        autoRelated = Expr.BuildRelatedLogic(candidate.Type, candidate.Alias, joinTable.Type!, joinTable.Alias!);
                        if (autoRelated is not null)
                        {
                            matchedLeftTable = candidate;
                            break;
                        }
                    }
                    if (autoRelated is null && !hasExplicitOn)
                        throw new InvalidOperationException(
                            $"No relation between the joined tables and {joinTable.Type!.Name} is found in metadata. " +
                            $"Annotate the association with [ForeignType] / [TableJoin], or use Join with an explicit condition.");
                    conditions[i] = autoRelated;
                    relatedLeftTables[i] = matchedLeftTable;
                }
            }

            if (on is null) return conditions;

            // 连接条件的参数按顺序一表一个：已连接的每张表（主表 + 各 JOIN 表）在前，新右表在后
            var leftTables = new List<TableExpr>(from.Joins.Count + 1);
            if (from.Source is not TableExpr mainTable)
                throw new InvalidOperationException($"{node.Method.Name} requires a table as the join source.");
            leftTables.Add(mainTable);
            foreach (TableJoinExpr join in from.Joins)
            {
                if (join.Source is not TableExpr joinedTable)
                    throw new InvalidOperationException($"{node.Method.Name} requires a table as the join source.");
                leftTables.Add(joinedTable);
            }

            int expectedParameters = leftTables.Count + joinTables.Count;
            if (on.Parameters.Count != expectedParameters)
                throw new ArgumentException(
                    $"The join condition for {node.Method.Name} expects {expectedParameters} parameters (one per joined table in order), " +
                    $"but got {on.Parameters.Count}.",
                    nameof(node));

            ParameterExpression leftParam = on.Parameters[0];
            var leftParams = new ParameterExpression[leftTables.Count];
            for (int i = 0; i < leftParams.Length; i++) leftParams[i] = on.Parameters[i];
            var rightParams = new ParameterExpression[joinTables.Count];
            for (int i = 0; i < rightParams.Length; i++) rightParams[i] = on.Parameters[leftParams.Length + i];

            string? lastAlias = _currentAlias;
            string leftAliasName = mainTable.Alias ?? _currentAlias
                ?? throw new InvalidOperationException($"{node.Method.Name} requires an alias on the join source.");

            for (int i = 0; i < leftTables.Count; i++)
            {
                _parameterAliases[leftParams[i]] = leftTables[i].Alias ?? leftAliasName;
                _parameterExprs[leftParams[i]] = leftTables[i];
            }
            for (int i = 0; i < joinTables.Count; i++)
            {
                _parameterAliases[rightParams[i]] = joinTables[i].Alias!;
                _parameterExprs[rightParams[i]] = joinTables[i];
            }
            _currentAlias = leftAliasName;

            try
            {
                var explicitParts = new List<LogicExpr>[joinTables.Count];
                for (int i = 0; i < explicitParts.Length; i++) explicitParts[i] = new List<LogicExpr>();

                // 按 AND 拆分条件，并把每个分支放到引用到的最右侧 JOIN 段：
                // (o.CustomerId == c.Id) && (c.RegionId == r.Id) 会分别成为 C 和 R 的 ON 条件。
                foreach (Expression conjunct in SplitConjuncts(on.Body))
                {
                    int targetIndex = DetermineJoinIndex(conjunct, leftParam, rightParams);
                    if (targetIndex < 0) targetIndex = 0;
                    LogicExpr? explicitPart = ConvertInternal(conjunct).AsLogic();
                    if (explicitPart is not null) explicitParts[targetIndex].Add(explicitPart);
                }

                for (int i = 0; i < joinTables.Count; i++)
                {
                    if (explicitParts[i].Count == 0) continue;
                    LogicExpr explicitOn = explicitParts[i].Count == 1
                        ? explicitParts[i][0]
                        : new AndExpr(explicitParts[i]);
                    LogicExpr? autoRelated = conditions[i];
                    conditions[i] = autoRelated is null ? explicitOn : new AndExpr(autoRelated, explicitOn);
                }
            }
            finally
            {
                foreach (ParameterExpression leftTableParam in leftParams)
                {
                    _parameterAliases.Remove(leftTableParam);
                    _parameterExprs.Remove(leftTableParam);
                }
                foreach (ParameterExpression rightParam in rightParams)
                {
                    _parameterAliases.Remove(rightParam);
                    _parameterExprs.Remove(rightParam);
                }
                _currentAlias = lastAlias!;
            }

            return conditions;
        }

        /// <summary>
        /// 将一个布尔表达式按顶层 <see cref="ExpressionType.AndAlso"/> 拆成多个独立条件。
        /// </summary>
        private static IEnumerable<Expression> SplitConjuncts(Expression expression)
        {
            if (expression is BinaryExpression binary && binary.NodeType == ExpressionType.AndAlso)
            {
                foreach (Expression part in SplitConjuncts(binary.Left)) yield return part;
                foreach (Expression part in SplitConjuncts(binary.Right)) yield return part;
            }
            else
            {
                yield return expression;
            }
        }

        /// <summary>
        /// 判断条件引用了最右侧的哪个 Join 参数，用于把多表显式条件拆分到各 JOIN 段。
        /// 只引用左源时返回 -1。
        /// </summary>
        private static int DetermineJoinIndex(Expression expression, ParameterExpression leftParam, IReadOnlyList<ParameterExpression> rightParams)
        {
            var visitor = new JoinParameterVisitor(leftParam, rightParams);
            visitor.Visit(expression);
            return visitor.MaxRightIndex;
        }

        /// <summary>
        /// 收集表达式中引用到的 Join 参数，记录最右侧右表参数的下标。
        /// </summary>
        private sealed class JoinParameterVisitor : ExpressionVisitor
        {
            private readonly ParameterExpression _leftParam;
            private readonly IReadOnlyList<ParameterExpression> _rightParams;

            public JoinParameterVisitor(ParameterExpression leftParam, IReadOnlyList<ParameterExpression> rightParams)
            {
                _leftParam = leftParam;
                _rightParams = rightParams;
            }

            /// <summary>引用到的最右侧右表参数下标；仅引用左源时为 -1。</summary>
            public int MaxRightIndex { get; private set; } = -1;

            /// <inheritdoc/>
            protected override Expression VisitParameter(ParameterExpression node)
            {
                if (node != _leftParam)
                {
                    for (int i = 0; i < _rightParams.Count; i++)
                    {
                        if (node == _rightParams[i])
                        {
                            if (i > MaxRightIndex) MaxRightIndex = i;
                            break;
                        }
                    }
                }
                return node;
            }
        }

        /// <summary>
        /// 提取 Join / JoinRelated 的显式条件 Lambda。
        /// 实例方法的条件从第一个参数开始，扩展方法的第一个参数是接收者，条件位于其后。
        /// </summary>
        private static LambdaExpression? GetJoinLambda(MethodCallExpression node)
        {
            int start = node.Object is null ? 1 : 0;
            for (int i = start; i < node.Arguments.Count; i++)
            {
                Expression argument = node.Arguments[i];
                if (argument is UnaryExpression { NodeType: ExpressionType.Quote } || argument is LambdaExpression)
                    return UnwrapLambda(argument);
            }
            return null;
        }

        /// <summary>
        /// 读取连接类型的可选参数；未指定或显式传 null 时返回 null，交由默认规则决定。
        /// </summary>
        private static TableJoinType? GetJoinTypeArgument(MethodCallExpression node)
        {
            if (node.Arguments.Count == 0) return null;
            Expression last = node.Arguments[node.Arguments.Count - 1];
            // 显式传入非 nullable 枚举时，编译器会插入到 Nullable<T> 的转换节点
            while (last is UnaryExpression unary && (unary.NodeType == ExpressionType.Convert || unary.NodeType == ExpressionType.ConvertChecked))
                last = unary.Operand;
            return last is ConstantExpression { Value: TableJoinType joinType } ? joinType : null;
        }

        /// <summary>
        /// 解析连接类型：显式指定的连接类型优先，JoinRelated 其次沿用元数据中声明的连接方式，其余情况使用左连接。
        /// </summary>
#if NET8_0_OR_GREATER
        [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Type comes from the lambda's generic arguments; entity metadata is preserved via [Table] under AOT.")]
#endif
        private static TableJoinType ResolveJoinType(string methodName, TableJoinType? explicitJoinType, TableExpr? leftTable, Type rightType)
        {
            if (explicitJoinType.HasValue) return explicitJoinType.Value;
            if (methodName == nameof(QuerySource<object>.JoinRelated) && leftTable?.Type != null)
            {
                var view = TableInfoProvider.Instance.GetTableView(leftTable.Type);
                if (view != null)
                {
                    foreach (JoinedTable joinedTable in view.JoinedTables)
                    {
                        if (joinedTable.TableDefinition is null) continue;
                        if (joinedTable.TableDefinition.DefinitionType.IsAssignableFrom(rightType))
                            return joinedTable.JoinType;
                    }
                }
            }
            return TableJoinType.Left;
        }

        /// <summary>
        /// 去掉 Lambda 参数上的 Quote 包装。
        /// </summary>
        private static LambdaExpression UnwrapLambda(Expression expression)
        {
            if (expression is UnaryExpression quote && quote.NodeType == ExpressionType.Quote) expression = quote.Operand;
            return expression as LambdaExpression
                ?? throw new ArgumentException($"Expected a lambda expression, but got {expression.GetType().Name}.");
        }

        /// <summary>
        /// 判断方法调用是否为根级 LINQ 聚合函数（Count/Sum/Average/Max/Min 等）。
        /// </summary>
        private static bool IsAggregateMethod(MethodCallExpression node)
            => node.Method.IsStatic
                && node.Arguments.Count > 0
                && GetAggregateName(node.Method.Name) != null;

        /// <summary>
        /// 聚合函数处理器：将 <c>q.Count()</c>、<c>q.Sum(x => x.Age)</c> 等转换为只含单个聚合列的 <see cref="QueryExpr"/>。
        /// 生成的表达式既可作为根查询，也可作为标量子查询嵌入其他表达式中。
        /// </summary>
        /// <param name="node">方法调用表达式节点</param>
        /// <returns>聚合查询表达式</returns>
        private Expr HandleAggregate(MethodCallExpression node)
        {
            string aggregateName = GetAggregateName(node.Method.Name)!;
            Expr source = ConvertInternal(node.Arguments[0]);
            if (source is not SqlSegment sourceSegment)
                throw new ArgumentException($"Aggregate source must be a query expression, but got {source?.GetType().Name}.", nameof(node));

            string lastAlias = _currentAlias;
            if (source is QueryExpr queryExpr && queryExpr.Alias != null) _currentAlias = queryExpr.Alias;

            ValueTypeExpr aggregateArg = Expr.Const(1);
            try
            {
                if (node.Arguments.Count > 1)
                {
                    Expression selector = node.Arguments[1];
                    if (selector is UnaryExpression quote && quote.NodeType == ExpressionType.Quote) selector = quote.Operand;
                    if (selector is LambdaExpression selectorLambda)
                    {
                        ParameterExpression parameter = selectorLambda.Parameters[0];
                        _parameterAliases[parameter] = _currentAlias;
                        aggregateArg = ConvertInternal(selectorLambda.Body).AsValue();
                        _parameterAliases.Remove(parameter);
                    }
                    else
                    {
                        aggregateArg = ConvertInternal(selector).AsValue();
                    }
                }
            }
            finally
            {
                _currentAlias = lastAlias;
            }

            var aggregate = new FunctionExpr(aggregateName.ToUpperInvariant(), aggregateArg) { IsAggregate = true };
            if (sourceSegment is QueryExpr aggregateSource && aggregateSource.Selects.Count == 0 && aggregateSource.SetBranches.Count == 0)
            {
                aggregateSource.Selects = new List<SelectItemExpr> { new SelectItemExpr(aggregate) };
                return aggregateSource;
            }
            if (sourceSegment is SourceExpr aggregateSourceExpr)
                return new QueryExpr { Source = aggregateSourceExpr, Selects = new List<SelectItemExpr> { new SelectItemExpr(aggregate) } };
            return new QueryExpr { Selects = new List<SelectItemExpr> { new SelectItemExpr(aggregate) } };
        }

        /// <summary>
        /// 根据方法名获取对应的聚合函数名称（用于将 LINQ 聚合函数映射到 SQL 聚合函数）。
        /// </summary>
        /// <param name="name">方法名</param>
        /// <returns>聚合函数名称或 null</returns>
        private static string? GetAggregateName(string name) => name switch
        {
            "Count" or "LongCount" => "Count",
            "Sum" => "Sum",
            "Average" or "Avg" => "Avg",
            "Max" => "Max",
            "Min" => "Min",
            _ => null
        };

        /// <summary>
        /// 判断给定表达式节点是否引用了指定的 Lambda 参数（即是否为参数访问）。
        /// </summary>
        /// <param name="node">要检查的表达式节点</param>
        /// <param name="lambdaParam">Lambda 的参数表达式</param>
        /// <returns>如果是对参数的访问则返回 true，否则返回 false</returns>
        private bool IsParameterAccess(Expression? node, ParameterExpression lambdaParam)
        {
            if (node is null) return false;
            if (node is ParameterExpression pe) return ReferenceEquals(pe, lambdaParam);
            return false;
        }
        #endregion
    }
}
