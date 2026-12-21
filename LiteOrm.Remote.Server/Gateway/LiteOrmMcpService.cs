using LiteOrm.Common;
using LiteOrm.Mcp;
using LiteOrm.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace LiteOrm.Remote.Server
{
    /// <summary>
    /// <see cref="ILiteOrmMcpGateway"/> 的进程内实现：复用 LiteOrm 的元数据提供器、Expr 校验
    /// 与 Common 异步业务服务接口（<see cref="IEntityViewServiceAsync{T}"/> / <see cref="IEntityServiceAsync{T}"/>）。
    /// </summary>
    public sealed class LiteOrmMcpService : ILiteOrmMcpGateway
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly LiteOrmMcpOptions _options;
        private readonly LiteOrmMcpCatalog _catalog;
        private readonly JsonSerializerOptions _jsonOptions;
        private readonly ILogger? _logger;
        private readonly Lazy<IReadOnlyList<RelationEdge>> _relationEdges;
        private readonly ConcurrentDictionary<Type, TableDefinition> _definitionCache = new();

        /// <summary>
        /// 使用服务提供者与选项创建实例。
        /// </summary>
        public LiteOrmMcpService(IServiceProvider serviceProvider, LiteOrmMcpOptions options)
            : this(serviceProvider, options, new LiteOrmMcpCatalog(options))
        {
        }

        internal LiteOrmMcpService(IServiceProvider serviceProvider, LiteOrmMcpOptions options, LiteOrmMcpCatalog catalog)
        {
            _ = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _scopeFactory = serviceProvider.GetService(typeof(IServiceScopeFactory)) as IServiceScopeFactory
                ?? throw new InvalidOperationException("IServiceScopeFactory is not available from the service provider.");
            _jsonOptions = options.JsonSerializerOptions;
            _logger = (serviceProvider.GetService(typeof(ILoggerFactory)) as ILoggerFactory)?.CreateLogger("LiteOrm.Mcp");
            _relationEdges = new Lazy<IReadOnlyList<RelationEdge>>(BuildRelationEdges, LazyThreadSafetyMode.ExecutionAndPublication);
        }

        #region 元数据

        /// <inheritdoc />
        public Task<EntityListResponse> ListEntitiesAsync(EntityListRequest request, CancellationToken cancellationToken = default)
        {
            EnsureToolEnabled("liteorm_list_entities");
            request ??= new EntityListRequest();
            var keyword = string.IsNullOrWhiteSpace(request.Keyword) ? null : request.Keyword.Trim();
            var dataSource = string.IsNullOrWhiteSpace(request.DataSource) ? null : request.DataSource.Trim();

            var entities = new List<EntitySummaryDto>();
            var skipped = new List<EntitySkipDto>();
            foreach (var type in _catalog.GetEntityTypes())
            {
                // 基础实体与名称以 View 结尾的视图只保留基础实体一行，视图通过 viewType 表达
                if (_catalog.GetBaseEntityType(type) != type) continue;

                TableDefinition? def;
                try
                {
                    def = TableInfoProvider.Instance.GetTableDefinition(type);
                }
                catch (Exception ex)
                {
                    skipped.Add(new EntitySkipDto { EntityType = type.Name, Reason = ex.Message });
                    _logger?.LogWarning(ex, "Skipping MCP entity {EntityType} because metadata could not be read.", type.Name);
                    continue;
                }

                var tableName = def?.Name ?? type.Name;
                var ds = def?.DataSource;
                var viewType = _catalog.GetViewType(type);

                if (keyword is not null && !MatchesKeyword(type, viewType, tableName, keyword)) continue;
                if (dataSource is not null && !string.Equals(ds, dataSource, StringComparison.OrdinalIgnoreCase)) continue;

                entities.Add(new EntitySummaryDto
                {
                    FullName = type.FullName ?? type.Name,
                    EntityType = type.Name,
                    ViewType = viewType?.Name,
                    Description = GetDescription(type),
                    TableName = tableName,
                    DataSource = ds,
                    ColumnCount = def?.Columns.Count ?? 0,
                    PrimaryKeyColumns = def?.Keys.Select(k => k.PropertyName).ToList() ?? new List<string>(),
                });
            }

            return Task.FromResult(new EntityListResponse { Entities = entities, Skipped = skipped });
        }

        /// <inheritdoc />
        public Task<EntitySchemaResponse> DescribeEntityAsync(EntitySchemaRequest request, CancellationToken cancellationToken = default)
        {
            EnsureToolEnabled("liteorm_describe_entity");
            if (request is null) throw new ArgumentNullException(nameof(request));
            var resolvedType = _catalog.ResolveEntity(request.Entity);
            var entityType = _catalog.GetBaseEntityType(resolvedType);
            var viewType = _catalog.GetViewType(resolvedType);
            var schemaType = viewType ?? resolvedType;
            var def = GetDefinition(schemaType);

            var response = new EntitySchemaResponse
            {
                FullName = schemaType.FullName ?? schemaType.Name,
                EntityType = entityType.Name,
                ViewType = viewType?.Name,
                Description = GetDescription(schemaType) ?? GetDescription(entityType),
                TableName = def.Name,
                DataSource = def.DataSource,
                SyncTable = def.SyncTable.ToString(),
                HasConstFilter = def.ConstFilter is not null,
                PrimaryKeyColumns = def.Keys.Select(k => k.PropertyName).ToList(),
                IdentityColumn = def.IdentityColumn?.PropertyName,
                TimestampColumn = def.TimestampColumn?.PropertyName,
                InsertableColumns = def.InsertableColumns.Select(c => c.PropertyName).ToList(),
                UpdatableColumns = def.UpdatableColumns.Select(c => c.PropertyName).ToList(),
                Indexes = def.Indexes.Select(index => new IndexSchemaDto
                {
                    Name = index.Name,
                    Columns = index.Columns.ToList(),
                    IsUnique = index.IsUnique,
                }).ToList(),
            };

            foreach (var column in def.Columns)
            {
                response.Columns.Add(new ColumnSchemaDto
                {
                    PropertyName = column.PropertyName,
                    ColumnName = column.Name ?? column.PropertyName,
                    PropertyType = TypeResolverHelper.GetName(column.PropertyType),
                    Description = GetDescription(column.Property),
                    DbType = column.DbType.ToString(),
                    Mode = column.Mode.ToString(),
                    IsPrimaryKey = column.IsPrimaryKey,
                    IsIdentity = column.IsIdentity,
                    IsComputed = column.IsComputed,
                    IsTimestamp = column.IsTimestamp,
                    IsIndex = column.IsIndex,
                    IsUnique = column.IsUnique,
                    AllowNull = column.AllowNull,
                    Length = column.Length,
                    DefaultValue = column.DefaultValue,
                    HasExpression = column.HasExpression,
                    HasConstantFilter = column.Constant is not null,
                });
            }

            var view = TableInfoProvider.Instance.GetTableView(schemaType);
            if (view is not null)
            {
                foreach (var joined in view.JoinedTables.Where(jt => jt.Used))
                {
                    response.Joins.Add(new JoinSchemaDto
                    {
                        Alias = joined.Name ?? string.Empty,
                        TableName = joined.TableDefinition?.Name,
                        Entity = joined.TableDefinition?.ObjectType?.Name ?? string.Empty,
                        Description = GetDescription(joined.TableDefinition?.ObjectType),
                        JoinType = joined.JoinType.ToString(),
                    });
                }
            }

            return Task.FromResult(response);
        }

        /// <inheritdoc />
        public Task<EntityRelationsResponse> DescribeEntityRelationsAsync(EntityRelationsRequest request, CancellationToken cancellationToken = default)
        {
            EnsureToolEnabled("liteorm_describe_entity_relations");
            if (request is null) throw new ArgumentNullException(nameof(request));
            var type = _catalog.ResolveEntity(request.Entity);
            var def = GetDefinition(type);

            var response = new EntityRelationsResponse
            {
                EntityType = _catalog.GetBaseEntityType(type).Name,
                ViewType = _catalog.GetViewType(type)?.Name,
            };

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var edge in _relationEdges.Value)
            {
                if (edge.OwnerType == type)
                    AddRelation(response.Forward, seen, edge.Relation);
            }

            var reverseSeen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var edge in _relationEdges.Value)
            {
                if (edge.TargetType != type &&
                    (string.IsNullOrEmpty(edge.TargetTableName) || string.IsNullOrEmpty(def.Name) ||
                     !string.Equals(edge.TargetTableName, def.Name, StringComparison.OrdinalIgnoreCase)))
                    continue;
                AddRelation(response.Reverse, reverseSeen, edge.Relation);
            }

            SortRelations(response.Forward);
            SortRelations(response.Reverse);
            return Task.FromResult(response);
        }

        private IReadOnlyList<RelationEdge> BuildRelationEdges()
        {
            var edges = new List<RelationEdge>();
            foreach (var candidate in _catalog.GetEntityTypes())
            {
                try
                {
                    _ = GetDefinition(candidate);
                    var view = TableInfoProvider.Instance.GetTableView(candidate);
                    if (view is null) continue;

                    foreach (var joined in view.JoinedTables)
                    {
                        var targetType = joined.TableDefinition?.ObjectType;
                        if (targetType is null) continue;
                        edges.Add(new RelationEdge(candidate, targetType, joined.TableDefinition?.Name, BuildRelation(candidate, joined)));
                    }
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Skipping MCP relations for {EntityType} because metadata could not be read.", candidate.Name);
                }
            }
            return edges;
        }

        private sealed record RelationEdge(Type OwnerType, Type TargetType, string? TargetTableName, EntityRelationDto Relation);

        /// <inheritdoc />
        public Task<ServiceListResponse> ListServicesAsync(ServiceListRequest request, CancellationToken cancellationToken = default)
        {
            EnsureToolEnabled("liteorm_list_services");
            request ??= new ServiceListRequest();
            var keyword = string.IsNullOrWhiteSpace(request.Keyword) ? null : request.Keyword.Trim();

            var services = new List<ServiceSummaryDto>();
            foreach (var type in _catalog.GetServiceTypes())
            {
                if (keyword is not null && !MatchesServiceKeyword(type, keyword)) continue;

                var attr = type.GetCustomAttribute<ServiceAttribute>(true);
                var perm = type.GetCustomAttribute<ServicePermissionAttribute>(true);
                services.Add(new ServiceSummaryDto
                {
                    Name = !string.IsNullOrEmpty(attr?.Name) ? attr!.Name! : TypeResolverHelper.GetName(type),
                    FullName = type.FullName ?? type.Name,
                    Description = GetDescription(type),
                    MethodCount = _catalog.GetServiceMethods(type).Count,
                    AllowAnonymous = perm?.AllowAnonymous ?? false,
                    AllowRoles = perm?.AllowRoles,
                });
            }

            return Task.FromResult(new ServiceListResponse { Services = services });
        }

        /// <inheritdoc />
        public Task<ServiceSchemaResponse> DescribeServiceAsync(ServiceSchemaRequest request, CancellationToken cancellationToken = default)
        {
            EnsureToolEnabled("liteorm_describe_service");
            if (request is null) throw new ArgumentNullException(nameof(request));
            var type = _catalog.ResolveService(request.Service);
            var attr = type.GetCustomAttribute<ServiceAttribute>(true);
            var perm = type.GetCustomAttribute<ServicePermissionAttribute>(true);

            var response = new ServiceSchemaResponse
            {
                Name = !string.IsNullOrEmpty(attr?.Name) ? attr!.Name! : TypeResolverHelper.GetName(type),
                FullName = type.FullName ?? type.Name,
                Description = GetDescription(type),
                IsGeneric = type.IsGenericType,
                AllowAnonymous = perm?.AllowAnonymous ?? false,
                AllowRoles = perm?.AllowRoles,
            };

            foreach (var method in _catalog.GetServiceMethods(type))
            {
                var methodSchema = new ServiceMethodSchemaDto
                {
                    Name = method.WireName,
                    DeclaredName = method.Method.Name,
                    ReturnType = TypeResolverHelper.GetName(method.Method.ReturnType),
                    Description = GetDescription(method.Method),
                    IsAsync = typeof(Task).IsAssignableFrom(method.Method.ReturnType),
                };

                foreach (var param in method.Method.GetParameters())
                {
                    methodSchema.Parameters.Add(new ServiceParameterSchemaDto
                    {
                        Name = param.Name ?? string.Empty,
                        Type = TypeResolverHelper.GetName(param.ParameterType),
                        Description = param.GetCustomAttribute<DescriptionAttribute>(true)?.Description,
                        HasOutArgument = param.GetCustomAttribute<LiteOrm.Common.ArgumentOutAttribute>(true) is not null,
                        IsCancellationToken = param.ParameterType == typeof(CancellationToken),
                    });
                }

                response.Methods.Add(methodSchema);
            }

            return Task.FromResult(response);
        }

        /// <inheritdoc />
        public async Task<ServiceInvokeResponse> InvokeServiceAsync(ServiceInvokeRequest request, CancellationToken cancellationToken = default)
        {
            EnsureToolEnabled("liteorm_service_invoke");
            if (request is null) throw new ArgumentNullException(nameof(request));
            if (string.IsNullOrWhiteSpace(request.Service))
                throw new ArgumentException("Service name is required.");
            if (string.IsNullOrWhiteSpace(request.Method))
                throw new ArgumentException("Method name is required.");

            var target = $"{request.Service.Trim()}.{request.Method.Trim()}";
            var started = Stopwatch.GetTimestamp();
            try
            {
                return await InvokeServiceCoreAsync(request, target, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "MCP service invocation failed for {Target}.", target);
                throw;
            }
            finally
            {
                _logger?.LogInformation("MCP service invocation finished for {Target} in {ElapsedMs} ms.", target, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
        }

        private async Task<ServiceInvokeResponse> InvokeServiceCoreAsync(ServiceInvokeRequest request, string target, CancellationToken cancellationToken)
        {
            var serviceType = _catalog.ResolveService(request.Service.Trim());
            if (serviceType.ContainsGenericParameters)
                throw new ArgumentException($"Service '{request.Service}' is an open generic type. Specify type arguments, for example '{serviceType.Name}<Entity>'.");

            var method = ResolveServiceMethod(serviceType, request.Method.Trim());

            await using var scope = _scopeFactory.CreateAsyncScope();
            EnsureServicePermission(serviceType, method, scope.ServiceProvider, request.Service);

            var invocationArguments = ArgumentBinder.BindFromJson(method, request.Arguments, _jsonOptions, cancellationToken);

            var service = scope.ServiceProvider.GetService(serviceType)
                ?? throw new InvalidOperationException($"No service implementation is registered for '{serviceType.FullName}'. Register the implementation in DI before invoking it.");

            object? rawResult;
            try
            {
                rawResult = method.Invoke(service, invocationArguments);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }

            var result = await ResultUnwrapper.UnwrapAsync(method, rawResult).ConfigureAwait(false);
            var response = new ServiceInvokeResponse();
            if (result is not null)
                response.Result = JsonSerializer.SerializeToElement(result, result.GetType(), _jsonOptions);

            var outArguments = BuildServiceOutArguments(scope.ServiceProvider, method, invocationArguments);
            if (outArguments.Count > 0)
                response.OutArguments = outArguments;

            return response;
        }

        #endregion

        #region Expr

        /// <inheritdoc />
        public Task<ExprValidateResponse> ValidateExprAsync(ExprValidateRequest request, CancellationToken cancellationToken = default)
        {
            EnsureToolEnabled("liteorm_validate_expr");
            if (request is null) throw new ArgumentNullException(nameof(request));
            var response = new ExprValidateResponse();
            try
            {
                if (!string.IsNullOrWhiteSpace(request.Entity))
                    _catalog.ResolveEntity(request.Entity);

                var expr = DeserializeExpr(request.Expr, "Expr");
                response.ExprType = expr.ExprType.ToString();

                var mode = string.IsNullOrWhiteSpace(request.Mode) ? "query" : request.Mode.Trim().ToLowerInvariant();
                ExprValidator? validator = mode switch
                {
                    "any" => null,
                    "minimum" => ExprValidator.CreateMinimum(),
                    "query" => ExprValidator.CreateQueryOnly(),
                    _ => throw new ArgumentException($"Unknown validation mode '{request.Mode}'. Expected 'query', 'minimum' or 'any'."),
                };

                if (validator is not null && !validator.Validate(expr))
                {
                    var failed = validator.FailedExpr;
                    response.Valid = false;
                    response.Error = failed is not null
                        ? $"Expression node of type '{failed.ExprType}' is not allowed in '{mode}' mode."
                        : "Expression validation failed.";
                }
                else
                {
                    response.Valid = true;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                response.Valid = false;
                response.Error = ex.Message;
            }

            return Task.FromResult(response);
        }

        #endregion

        #region 数据访问

        /// <inheritdoc />
        public async Task<QueryResponse> QueryEntitiesAsync(QueryRequest request, CancellationToken cancellationToken = default)
        {
            EnsureToolEnabled("liteorm_query");
            if (request is null) throw new ArgumentNullException(nameof(request));
            var type = _catalog.ResolveQueryType(_catalog.ResolveEntity(request.Entity));
            var filter = request.Filter;

            var maxRows = _options.MaxRows;
            var take = request.Take is > 0 ? Math.Min(request.Take.Value, maxRows) : maxRows;
            var skip = Math.Max(0, request.Skip ?? 0);
            ValidateOrderByFields(type, request.OrderBy);

            ISourceAnchor source = Expr.From(type);
            WhereExpr whereExpr = source.Where(filter);
            IOrderByAnchor ordered = whereExpr;
            if (request.OrderBy is { Count: > 0 })
            {
                var orderByItems = request.OrderBy
                    .Where(o => !string.IsNullOrWhiteSpace(o.Field))
                    .Select(o => new OrderByItemExpr(Expr.Prop(o.Field.Trim()), !o.Descending))
                    .ToArray();
                if (orderByItems.Length > 0) ordered = whereExpr.OrderBy(orderByItems);
            }
            ISectionAnchor sectionAnchor = ordered;
            Expr expr = sectionAnchor.Section(skip, take);

            await using var scope = _scopeFactory.CreateAsyncScope();
            var service = ResolveViewService(scope.ServiceProvider, type);
            IList items = await service.SearchAsync(expr, request.TableArgs, cancellationToken).ConfigureAwait(false);
            int? total = null;
            if (request.IncludeTotal)
                total = await service.CountAsync(filter, request.TableArgs, cancellationToken).ConfigureAwait(false);

            var itemsElement = SerializeItemsWithOutputLimit(items);
            return new QueryResponse
            {
                Items = itemsElement,
                Count = items.Count,
                Total = total,
                Skip = skip,
                Take = take,
            };
        }

        /// <inheritdoc />
        public async Task<QueryResponse> QueryDynamicEntitiesAsync(DynamicQueryRequest request, CancellationToken cancellationToken = default)
        {
            EnsureToolEnabled("liteorm_query_dynamic");
            if (request is null) throw new ArgumentNullException(nameof(request));
            var entityType = _catalog.ResolveEntity(request.Entity);
            var queryType = _catalog.ResolveQueryType(entityType);
            var selectExpr = request.SelectExpr
                ?? throw new ArgumentException("SelectExpr is required for dynamic queries.");
            if (selectExpr.Selects is null || selectExpr.Selects.Count == 0)
                throw new ArgumentException("SelectExpr must contain at least one select item.");

            var maxSelectItems = _options.MaxSelectItems;
            var selectItemCount = CountSelectItems(selectExpr);
            if (selectItemCount > maxSelectItems)
                throw new ArgumentException($"SelectExpr contains {selectItemCount} select items, exceeding MaxSelectItems ({maxSelectItems}).");

            // resultType 仅支持内部基础标量类型；未指定、非基础类型或自定义类型均回退字典模式（SearchAsDict）
            var resultType = LiteOrmMcpCatalog.ResolveScalarResultType(request.ResultType);
            if (resultType is not null && selectExpr.Selects.Count != 1)
                throw new ArgumentException("A scalar result type requires exactly one select item in SelectExpr.");

            var maxRows = _options.MaxRows;
            var effectiveSelectExpr = (SelectExpr)selectExpr.Clone();
            var hasNextSelects = effectiveSelectExpr.NextSelects is { Count: > 0 };
            var originalSection = FindSection(effectiveSelectExpr.Source);
            var requestedTake = originalSection?.Take ?? 0;
            var skip = Math.Max(0, originalSection?.Skip ?? 0);
            var take = requestedTake > 0 ? Math.Min(requestedTake, maxRows) : maxRows;
            if (hasNextSelects)
            {
                // 集合查询分支前无法直接追加根查询的 LIMIT/Section，先移除根 Section，查询后按 skip/take 截断。
                effectiveSelectExpr.Source = RemoveSection(effectiveSelectExpr.Source);
            }
            else if (originalSection is null)
            {
                effectiveSelectExpr.Source = new SectionExpr(effectiveSelectExpr.Source, skip, take);
            }
            else
            {
                originalSection.Skip = skip;
                originalSection.Take = take;
            }

            await using var scope = _scopeFactory.CreateAsyncScope();
            IList items;
            if (resultType is null)
            {
                items = await InvokeSearchAsDictAsync(scope.ServiceProvider, queryType, effectiveSelectExpr, request.TableArgs, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                items = await InvokeSearchAsAsync(scope.ServiceProvider, queryType, resultType, effectiveSelectExpr, request.TableArgs, cancellationToken).ConfigureAwait(false);
            }
            if (hasNextSelects)
            {
                items = SliceItems(items, skip, take);
            }

            int? total = null;
            if (request.IncludeTotal)
            {
                var service = ResolveViewService(scope.ServiceProvider, queryType);
                total = await service.CountAsync(FindFilter(effectiveSelectExpr.Source), request.TableArgs, cancellationToken).ConfigureAwait(false);
            }

            var itemsElement = SerializeItemsWithOutputLimit(items);
            return new QueryResponse
            {
                Items = itemsElement,
                Count = items.Count,
                Total = total,
                Skip = skip,
                Take = take,
            };
        }

        private static int CountSelectItems(SelectExpr selectExpr)
            => (selectExpr.Selects?.Count ?? 0) + (selectExpr.NextSelects?.Sum(CountSelectItems) ?? 0);

        private static SqlSegment? RemoveSection(SqlSegment? segment)
        {
            switch (segment)
            {
                case null:
                    return null;
                case SectionExpr section:
                    return RemoveSection(section.Source);
                case WhereExpr where:
                    var whereClone = (WhereExpr)where.Clone();
                    whereClone.Source = RemoveSection(where.Source);
                    return whereClone;
                case GroupByExpr group:
                    var groupClone = (GroupByExpr)group.Clone();
                    groupClone.Source = RemoveSection(group.Source);
                    return groupClone;
                case HavingExpr having:
                    var havingClone = (HavingExpr)having.Clone();
                    havingClone.Source = RemoveSection(having.Source);
                    return havingClone;
                case OrderByExpr order:
                    var orderClone = (OrderByExpr)order.Clone();
                    orderClone.Source = RemoveSection(order.Source);
                    return orderClone;
                default:
                    return segment;
            }
        }

        private static IList SliceItems(IList items, int skip, int take)
        {
            if (skip == 0 && items.Count <= take) return items;
            var itemType = items.GetType().IsGenericType ? items.GetType().GetGenericArguments()[0] : typeof(object);
            var sliced = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(itemType))!;
            for (int i = skip; i < items.Count && sliced.Count < take; i++)
            {
                sliced.Add(items[i]);
            }
            return sliced;
        }

        private static async Task<IList> InvokeSearchAsAsync(
            IServiceProvider serviceProvider,
            Type entityType,
            Type resultType,
            SelectExpr selectExpr,
            string[]? tableArgs,
            CancellationToken cancellationToken)
        {
            var serviceInterface = typeof(IEntityViewServiceAsync<>).MakeGenericType(entityType);
            var service = serviceProvider.GetRequiredService(serviceInterface);
            var method = serviceInterface.GetMethod(nameof(IEntityViewServiceAsync<object>.SearchAsAsync), BindingFlags.Public | BindingFlags.Instance)
                ?? throw new InvalidOperationException("SearchAsAsync method was not found.");
            var closedMethod = method.MakeGenericMethod(resultType);
            var task = (Task)closedMethod.Invoke(service, new object?[] { selectExpr, tableArgs, cancellationToken })!;
            await task.ConfigureAwait(false);
            return (IList)task.GetType().GetProperty("Result")!.GetValue(task)!;
        }

        private static async Task<IList> InvokeSearchAsDictAsync(
            IServiceProvider serviceProvider,
            Type entityType,
            SelectExpr selectExpr,
            string[]? tableArgs,
            CancellationToken cancellationToken)
        {
            var serviceInterface = typeof(IEntityViewServiceAsync<>).MakeGenericType(entityType);
            var service = serviceProvider.GetRequiredService(serviceInterface);
            var method = serviceInterface.GetMethod(nameof(IEntityViewServiceAsync<object>.SearchAsDictAsync), BindingFlags.Public | BindingFlags.Instance)
                ?? throw new InvalidOperationException("SearchAsDictAsync method was not found.");
            var task = (Task)method.Invoke(service, new object?[] { selectExpr, tableArgs, cancellationToken })!;
            await task.ConfigureAwait(false);
            return (IList)task.GetType().GetProperty("Result")!.GetValue(task)!;
        }

        private static LogicExpr? FindFilter(SqlSegment? segment)
        {
            while (segment is not null)
            {
                if (segment is WhereExpr where) return where.Where;
                segment = segment.Source;
            }
            return null;
        }

        private static SectionExpr? FindSection(SqlSegment? segment)
        {
            while (segment is not null)
            {
                if (segment is SectionExpr section) return section;
                segment = segment.Source;
            }
            return null;
        }

        /// <inheritdoc />
        public async Task<CountResponse> CountEntitiesAsync(CountRequest request, CancellationToken cancellationToken = default)
        {
            EnsureToolEnabled("liteorm_count");
            if (request is null) throw new ArgumentNullException(nameof(request));
            var type = _catalog.ResolveQueryType(_catalog.ResolveEntity(request.Entity));
            var filter = request.Filter;

            await using var scope = _scopeFactory.CreateAsyncScope();
            var service = ResolveViewService(scope.ServiceProvider, type);
            var count = await service.CountAsync(filter, request.TableArgs, cancellationToken).ConfigureAwait(false);
            var response = new CountResponse { Count = count };
            EnsureOutputWithinLimit(JsonSerializer.SerializeToElement(response, typeof(CountResponse), _jsonOptions).GetRawText());
            return response;
        }

        /// <inheritdoc />
        public async Task<GetResponse> GetEntityAsync(GetRequest request, CancellationToken cancellationToken = default)
        {
            EnsureToolEnabled("liteorm_get");
            if (request is null) throw new ArgumentNullException(nameof(request));
            var type = _catalog.ResolveQueryType(_catalog.ResolveEntity(request.Entity));
            var keys = ParseKeys(type, request.Key);

            await using var scope = _scopeFactory.CreateAsyncScope();
            var service = ResolveViewService(scope.ServiceProvider, type);
            object? entity = keys.Length == 1
                ? await service.GetObjectAsync(keys[0], request.TableArgs, cancellationToken).ConfigureAwait(false)
                : await service.SearchOneAsync(BuildKeyFilter(type, keys), request.TableArgs, cancellationToken).ConfigureAwait(false);
            if (entity is null) return new GetResponse { Found = false };
            var entityElement = JsonSerializer.SerializeToElement(entity, type, _jsonOptions);
            EnsureOutputWithinLimit(entityElement.GetRawText());
            return new GetResponse
            {
                Found = true,
                Entity = entityElement,
            };
        }

        /// <inheritdoc />
        public Task<InsertResponse> InsertEntityAsync(InsertRequest request, CancellationToken cancellationToken = default)
        {
            EnsureToolEnabled("liteorm_insert");
            if (request is null) throw new ArgumentNullException(nameof(request));
            return ExecuteAuditedWriteAsync("liteorm_insert", request.Entity, async () =>
            {
                var type = _catalog.ResolveEntity(request.Entity);
                var entity = DeserializeEntity(type, request.Data, "Entity data");

                await using var scope = _scopeFactory.CreateAsyncScope();
                var service = ResolveWriteService(scope.ServiceProvider, type);
                var success = await service.InsertAsync(entity, cancellationToken).ConfigureAwait(false);
                return new InsertResponse
                {
                    Success = success,
                    Entity = JsonSerializer.SerializeToElement(entity, type, _jsonOptions),
                };
            });
        }

        /// <inheritdoc />
        public Task<UpdateResponse> UpdateEntityAsync(UpdateRequest request, CancellationToken cancellationToken = default)
        {
            EnsureToolEnabled("liteorm_update");
            if (request is null) throw new ArgumentNullException(nameof(request));
            return ExecuteAuditedWriteAsync("liteorm_update", request.Entity, async () =>
            {
                var type = _catalog.ResolveEntity(request.Entity);
                var entity = DeserializeEntity(type, request.Data, "Entity data");

                await using var scope = _scopeFactory.CreateAsyncScope();
                var service = ResolveWriteService(scope.ServiceProvider, type);
                var success = await service.UpdateAsync(entity, cancellationToken).ConfigureAwait(false);
                return new UpdateResponse { Success = success };
            });
        }

        /// <inheritdoc />
        public Task<DeleteResponse> DeleteEntityAsync(DeleteRequest request, CancellationToken cancellationToken = default)
        {
            EnsureToolEnabled("liteorm_delete");
            if (request is null) throw new ArgumentNullException(nameof(request));
            return ExecuteAuditedWriteAsync("liteorm_delete", request.Entity, async () =>
            {
                var type = _catalog.ResolveEntity(request.Entity);

                if (request.Key is { } keyElement && keyElement.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
                {
                    var keys = ParseKeys(type, keyElement);
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var service = ResolveWriteService(scope.ServiceProvider, type);
                    var success = keys.Length == 1
                        ? await service.DeleteIDAsync(keys[0], request.TableArgs, cancellationToken).ConfigureAwait(false)
                        : await service.DeleteAllAsync(BuildKeyFilter(type, keys), request.TableArgs, cancellationToken).ConfigureAwait(false) > 0;
                    return new DeleteResponse { Success = success, Affected = success ? 1 : 0 };
                }

                if (request.Filter is not null)
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var service = ResolveWriteService(scope.ServiceProvider, type);
                    var affected = await service.DeleteAllAsync(request.Filter, request.TableArgs, cancellationToken).ConfigureAwait(false);
                    return new DeleteResponse { Success = true, Affected = affected };
                }

                throw new ArgumentException("Either 'id' (key) or 'filter' is required for delete; deleting the whole table is not allowed.");
            });
        }

        /// <inheritdoc />
        public Task<UpdateWhereResponse> UpdateWhereAsync(UpdateWhereRequest request, CancellationToken cancellationToken = default)
        {
            EnsureToolEnabled("liteorm_update_where");
            if (request is null) throw new ArgumentNullException(nameof(request));
            return ExecuteAuditedWriteAsync("liteorm_update_where", request.Entity, async () =>
            {
                var type = _catalog.ResolveEntity(request.Entity);
                var updateExpr = DeserializeExpr<UpdateExpr>(request.UpdateExpr, "UpdateExpr");

                await using var scope = _scopeFactory.CreateAsyncScope();
                var service = ResolveWriteService(scope.ServiceProvider, type);
                var affected = await service.UpdateAllAsync(updateExpr, request.TableArgs, cancellationToken).ConfigureAwait(false);
                return new UpdateWhereResponse { Affected = affected };
            });
        }

        #endregion

        #region 内部辅助

        private void EnsureToolEnabled(string toolName)
        {
            if (_options.IsToolEnabled(toolName)) return;
            throw new McpToolException(
                "tool_disabled",
                $"Tool '{toolName}' is disabled. Configure LiteOrmMcpOptions.ToolFilter to allow it.",
                "Enable this tool in LiteOrmMcpOptions.ToolFilter on the server.");
        }

        private JsonElement SerializeItemsWithOutputLimit(IList items)
        {
            var itemsElement = JsonSerializer.SerializeToElement(items, items.GetType(), _jsonOptions);
            EnsureOutputWithinLimit(itemsElement.GetRawText());
            return itemsElement;
        }

        private void EnsureOutputWithinLimit(string text)
        {
            var maxOutputCharacters = _options.MaxOutputCharacters;
            if (text.Length <= maxOutputCharacters) return;
            throw new McpToolException(
                "output_too_large",
                $"Result exceeds MaxOutputCharacters ({maxOutputCharacters}) with {text.Length} characters; this limit protects server output size. Reduce MaxRows or select fewer/narrower columns.",
                "Reduce the requested data or raise LiteOrmMcpOptions.MaxOutputCharacters.");
        }

        private async Task<T> ExecuteAuditedWriteAsync<T>(string toolName, string? target, Func<Task<T>> action)
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                var result = await action().ConfigureAwait(false);
                _logger?.LogInformation(
                    "MCP tool {Tool} succeeded for {Target} in {ElapsedMs} ms.",
                    toolName, target, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                return result;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "MCP tool {Tool} failed for {Target}.", toolName, target);
                throw;
            }
        }

        private static void EnsureServicePermission(Type serviceType, MethodInfo method, IServiceProvider serviceProvider, string requestedService)
        {
            var serviceName = !string.IsNullOrEmpty(GetServiceName(serviceType)) ? GetServiceName(serviceType) : requestedService;
            var userContext = serviceProvider.GetService<IUserContext>();
            ServiceAuthorization.Ensure(method, serviceType, userContext, serviceName, requireContext: true);
        }

        private static string GetServiceName(Type serviceType)
        {
            var attr = serviceType.GetCustomAttribute<ServiceAttribute>(true);
            return !string.IsNullOrEmpty(attr?.Name) ? attr!.Name! : TypeResolverHelper.GetName(serviceType);
        }

        private MethodInfo ResolveServiceMethod(Type serviceType, string methodName)
        {
            return ServiceMethodResolver.Resolve(
                serviceType,
                methodName,
                ResolveGenericTypeArgument,
                ignoreCase: true,
                methodFilter: _options.MethodFilter);
        }

        private Type? ResolveGenericTypeArgument(string name)
            => _catalog.ResolveGenericMethodArgument(name.Trim());

        private List<ServiceOutArgumentDto> BuildServiceOutArguments(IServiceProvider serviceProvider, MethodInfo method, object?[] arguments)
        {
            var outArguments = new List<ServiceOutArgumentDto>();
            OutArgumentWriter.Collect(method, arguments, serviceProvider, (_, parameter, value) =>
            {
                outArguments.Add(new ServiceOutArgumentDto
                {
                    Name = parameter.Name ?? $"arg{parameter.Position}",
                    Value = JsonSerializer.SerializeToElement(value, value.GetType(), _jsonOptions),
                });
            });
            return outArguments;
        }

        private void ValidateOrderByFields(Type entityType, List<OrderBySpecDto>? orderBy)
        {
            if (orderBy is null || orderBy.Count == 0) return;

            var definition = GetDefinition(entityType);
            var available = definition.Columns.Select(c => c.PropertyName).ToList();
            foreach (var item in orderBy)
            {
                var field = item.Field?.Trim();
                if (string.IsNullOrEmpty(field)) continue;
                var found = definition.Columns.Any(c =>
                    string.Equals(c.PropertyName, field, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(c.Name, field, StringComparison.OrdinalIgnoreCase));
                if (!found)
                {
                    throw new ArgumentException(
                        $"Unknown orderBy field '{field}' for entity '{entityType.Name}'. Available fields: {string.Join(", ", available)}.");
                }
            }
        }

        private static bool MatchesKeyword(Type type, Type? viewType, string? tableName, string keyword)
        {
            return Contains(type.Name, keyword)
                || Contains(type.FullName, keyword)
                || Contains(viewType?.Name, keyword)
                || Contains(viewType?.FullName, keyword)
                || Contains(tableName, keyword);

            static bool Contains(string? value, string keyword)
                => value is not null && value.Contains(keyword, StringComparison.OrdinalIgnoreCase);
        }

        private static bool MatchesServiceKeyword(Type type, string keyword)
        {
            return type.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || (type.FullName?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false);
        }

        private TableDefinition GetDefinition(Type entityType)
        {
            return _definitionCache.GetOrAdd(entityType, static type =>
                TableInfoProvider.Instance.GetTableDefinition(type)
                ?? throw new InvalidOperationException($"Entity '{type.Name}' has no TableDefinition metadata."));
        }

        private static string? GetDescription(MemberInfo? member)
        {
            return member?.GetCustomAttribute<DescriptionAttribute>(true)?.Description;
        }

        private static TExpr DeserializeExpr<TExpr>(JsonElement element, string argumentName) where TExpr : Expr
        {
            if (element.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
                throw new ArgumentException($"{argumentName} JSON is required.");
            if (element.ValueKind == JsonValueKind.String)
            {
                var text = element.GetString();
                if (string.IsNullOrWhiteSpace(text))
                    throw new ArgumentException($"{argumentName} JSON is required.");
                try
                {
                    using var document = JsonDocument.Parse(text);
                    element = document.RootElement.Clone();
                }
                catch (JsonException ex)
                {
                    throw new ArgumentException($"Invalid {argumentName} JSON: {ex.Message}", ex);
                }
            }

            try
            {
                var typeInfo = (JsonTypeInfo<TExpr>)LiteOrmMcpJsonContext.Default.GetTypeInfo(typeof(TExpr))!;
                return JsonSerializer.Deserialize(element, typeInfo)
                    ?? throw new ArgumentException($"{argumentName} JSON evaluated to null.");
            }
            catch (JsonException ex)
            {
                throw new ArgumentException($"Invalid {argumentName} JSON: {ex.Message}", ex);
            }
        }

        private static Expr DeserializeExpr(JsonElement element, string argumentName)
            => DeserializeExpr<Expr>(element, argumentName);

        private object DeserializeEntity(Type entityType, JsonElement data, string argumentName)
        {
            if (data.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
                throw new ArgumentException($"{argumentName} is required.");
            try
            {
                return JsonSerializer.Deserialize(data, entityType, _jsonOptions)
                    ?? throw new ArgumentException($"{argumentName} evaluated to null.");
            }
            catch (JsonException ex)
            {
                throw new ArgumentException($"Invalid entity JSON for '{entityType.Name}': {ex.Message}", ex);
            }
        }

        private object[] ParseKeys(Type entityType, JsonElement root)
        {
            if (root.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
                throw new ArgumentException("Key value is required.");

            var keyColumns = GetDefinition(entityType).Keys;
            if (keyColumns.Count == 0)
                throw new InvalidOperationException($"Entity '{entityType.Name}' has no primary key columns.");

            var elements = root.ValueKind == JsonValueKind.Array
                ? root.EnumerateArray().ToArray()
                : new[] { root };

            if (elements.Length != keyColumns.Count)
                throw new ArgumentException(
                    $"Entity '{entityType.Name}' requires {keyColumns.Count} key value(s) ({string.Join(", ", keyColumns.Select(k => k.PropertyName))}), but {elements.Length} were provided.");

            var keys = new object[elements.Length];
            for (int i = 0; i < elements.Length; i++)
            {
                var keyType = Nullable.GetUnderlyingType(keyColumns[i].PropertyType) ?? keyColumns[i].PropertyType;
                keys[i] = JsonSerializer.Deserialize(elements[i].GetRawText(), keyType, _jsonOptions)
                    ?? throw new ArgumentException($"Key value at index {i} evaluated to null.");
            }
            return keys;
        }

        private static IEntityViewServiceAsync ResolveViewService(IServiceProvider serviceProvider, Type entityType)
        {
            return (IEntityViewServiceAsync)serviceProvider.GetRequiredService(typeof(IEntityViewServiceAsync<>).MakeGenericType(entityType));
        }

        private static IEntityServiceAsync ResolveWriteService(IServiceProvider serviceProvider, Type entityType)
        {
            return (IEntityServiceAsync)serviceProvider.GetRequiredService(typeof(IEntityServiceAsync<>).MakeGenericType(entityType));
        }

        private static EntityRelationDto BuildRelation(Type ownerType, JoinedTable joined)
        {
            var foreignKeys = joined.ForeignKeys;
            var targetKeys = joined.ForeignPrimeKeys;
            var firstSource = foreignKeys.Count > 0 ? foreignKeys[0] : null;

            var relation = new EntityRelationDto
            {
                SourceEntity = firstSource?.Table?.TableDefinition?.ObjectType?.Name ?? ownerType.Name,
                TargetEntity = joined.TableDefinition.ObjectType?.Name ?? string.Empty,
            };

            int count = Math.Min(foreignKeys.Count, targetKeys.Count);
            for (int i = 0; i < count; i++)
            {
                relation.KeyPairs.Add(new RelationKeyPairDto
                {
                    SourcePropertyName = foreignKeys[i].Column.PropertyName,
                    TargetPropertyName = targetKeys[i].Column.PropertyName,
                });
            }
            return relation;
        }

        private static void AddRelation(List<EntityRelationDto> relations, HashSet<string> seen, EntityRelationDto relation)
        {
            if (seen.Add(BuildRelationKey(relation)))
                relations.Add(relation);
        }

        private static string BuildRelationKey(EntityRelationDto relation)
        {
            var pairs = string.Join(",", relation.KeyPairs.Select(k => $"{k.SourcePropertyName}>{k.TargetPropertyName}"));
            return $"{relation.SourceEntity}|{relation.TargetEntity}|{pairs}";
        }

        private static void SortRelations(List<EntityRelationDto> relations)
        {
            relations.Sort((a, b) =>
            {
                var result = string.Compare(a.SourceEntity, b.SourceEntity, StringComparison.OrdinalIgnoreCase);
                if (result != 0) return result;
                result = string.Compare(a.TargetEntity, b.TargetEntity, StringComparison.OrdinalIgnoreCase);
                return result != 0 ? result : string.Compare(BuildRelationKey(a), BuildRelationKey(b), StringComparison.Ordinal);
            });
        }

        private LogicExpr BuildKeyFilter(Type entityType, object[] keys)
        {
            var keyColumns = GetDefinition(entityType).Keys;
            LogicExpr? filter = null;
            for (int i = 0; i < keyColumns.Count; i++)
            {
                LogicExpr condition = Expr.Prop(keyColumns[i].PropertyName) == Expr.Value(keys[i]);
                filter = filter is null ? condition : filter & condition;
            }
            return filter ?? throw new InvalidOperationException($"Entity '{entityType.Name}' has no primary key columns.");
        }

        #endregion
    }
}
