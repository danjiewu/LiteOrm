using LiteOrm.Common;
using LiteOrm.Mcp;
using LiteOrm.Service;
using Microsoft.Extensions.DependencyInjection;
using System.Collections;
using System.ComponentModel;
using System.Reflection;
using System.Text.Json;

namespace LiteOrm.Remote.Server
{
    /// <summary>
    /// <see cref="ILiteOrmMcpGateway"/> 的进程内实现：复用 LiteOrm 的元数据提供器、Expr 校验
    /// 与 Common 业务服务接口（<see cref="IEntityViewService{T}"/> / <see cref="IEntityService{T}"/>）。
    /// </summary>
    public sealed class LiteOrmMcpService : ILiteOrmMcpGateway
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly LiteOrmMcpOptions _options;
        private readonly LiteOrmMcpCatalog _catalog;
        private readonly JsonSerializerOptions _jsonOptions;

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
        }

        #region 元数据

        /// <inheritdoc />
        public Task<EntityListResponse> ListEntitiesAsync(EntityListRequest request, CancellationToken cancellationToken = default)
        {
            request ??= new EntityListRequest();
            var keyword = string.IsNullOrWhiteSpace(request.Keyword) ? null : request.Keyword.Trim();
            var dataSource = string.IsNullOrWhiteSpace(request.DataSource) ? null : request.DataSource.Trim();

            var entities = new List<EntitySummaryDto>();
            foreach (var type in _catalog.GetEntityTypes())
            {
                TableDefinition? def;
                try
                {
                    def = TableInfoProvider.Instance.GetTableDefinition(type);
                }
                catch
                {
                    // 单个实体的表结构元数据配置有误时不影响整个目录列举
                    def = null;
                }

                var tableName = def?.Name ?? type.Name;
                var ds = def?.DataSource;

                if (keyword is not null && !MatchesKeyword(type, tableName, keyword)) continue;
                if (dataSource is not null && !string.Equals(ds, dataSource, StringComparison.OrdinalIgnoreCase)) continue;

                entities.Add(new EntitySummaryDto
                {
                    Name = type.Name,
                    TypeName = TypeResolverHelper.GetName(type),
                    FullName = type.FullName ?? type.Name,
                    Description = GetDescription(type),
                    TableName = tableName,
                    DataSource = ds,
                    ColumnCount = def?.Columns.Count ?? 0,
                    PrimaryKeyColumns = def?.Keys.Select(k => k.PropertyName).ToList() ?? new List<string>(),
                });
            }

            return Task.FromResult(new EntityListResponse { Entities = entities });
        }

        /// <inheritdoc />
        public Task<EntitySchemaResponse> DescribeEntityAsync(EntitySchemaRequest request, CancellationToken cancellationToken = default)
        {
            if (request is null) throw new ArgumentNullException(nameof(request));
            var type = _catalog.ResolveEntity(request.Entity);
            var def = GetDefinition(type);

            var response = new EntitySchemaResponse
            {
                Name = type.Name,
                FullName = type.FullName ?? type.Name,
                Description = GetDescription(type),
                TableName = def.Name,
                DataSource = def.DataSource,
                SyncTable = def.SyncTable.ToString(),
                HasConstFilter = def.ConstFilter is not null,
                PrimaryKeyColumns = def.Keys.Select(k => k.PropertyName).ToList(),
                IdentityColumn = def.IdentityColumn?.PropertyName,
                TimestampColumn = def.TimestampColumn?.PropertyName,
                InsertableColumns = def.InsertableColumns.Select(c => c.PropertyName).ToList(),
                UpdatableColumns = def.UpdatableColumns.Select(c => c.PropertyName).ToList(),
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

            var view = TableInfoProvider.Instance.GetTableView(type);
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
        public Task<ServiceListResponse> ListServicesAsync(ServiceListRequest request, CancellationToken cancellationToken = default)
        {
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

        #endregion

        #region Expr

        /// <inheritdoc />
        public Task<ExprValidateResponse> ValidateExprAsync(ExprValidateRequest request, CancellationToken cancellationToken = default)
        {
            if (request is null) throw new ArgumentNullException(nameof(request));
            var response = new ExprValidateResponse();
            try
            {
                if (!string.IsNullOrWhiteSpace(request.Entity))
                    _catalog.ResolveEntity(request.Entity);

                var expr = DeserializeExpr(request.ExprJson);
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
        public Task<QueryResponse> QueryEntitiesAsync(QueryRequest request, CancellationToken cancellationToken = default)
        {
            if (request is null) throw new ArgumentNullException(nameof(request));
            var type = _catalog.ResolveEntity(request.Entity);
            var filter = ParseLogicExpr(request.FilterJson);

            var maxRows = Math.Max(1, _options.MaxRows);
            var take = request.Take is > 0 ? Math.Min(request.Take.Value, maxRows) : maxRows;
            var skip = Math.Max(0, request.Skip ?? 0);

            ISourceAnchor source = Expr.From(type);
            WhereExpr whereExpr = source.Where(filter);
            IOrderByAnchor ordered = whereExpr;
            if (request.OrderBy is { Count: > 0 })
            {
                var items = request.OrderBy
                    .Where(o => !string.IsNullOrWhiteSpace(o.Field))
                    .Select(o => new OrderByItemExpr(Expr.Prop(o.Field.Trim()), !o.Descending))
                    .ToArray();
                if (items.Length > 0) ordered = whereExpr.OrderBy(items);
            }
            ISectionAnchor sectionAnchor = ordered;
            Expr expr = sectionAnchor.Section(skip, take);

            return Task.FromResult(ExecuteInScope(sp =>
            {
                var service = ResolveViewService(sp, type);
                IList items = service.Search(expr, request.TableArgs!);
                int? total = null;
                if (request.IncludeTotal)
                    total = service.Count(filter, request.TableArgs);

                return new QueryResponse
                {
                    Items = JsonSerializer.SerializeToElement(items, items.GetType(), _jsonOptions),
                    Count = items.Count,
                    Total = total,
                    Skip = skip,
                    Take = take,
                };
            }));
        }

        /// <inheritdoc />
        public Task<CountResponse> CountEntitiesAsync(CountRequest request, CancellationToken cancellationToken = default)
        {
            if (request is null) throw new ArgumentNullException(nameof(request));
            var type = _catalog.ResolveEntity(request.Entity);
            var filter = ParseLogicExpr(request.FilterJson);

            return Task.FromResult(ExecuteInScope(sp =>
            {
                var service = ResolveViewService(sp, type);
                var count = service.Count(filter, request.TableArgs);
                return new CountResponse { Count = count };
            }));
        }

        /// <inheritdoc />
        public Task<GetResponse> GetEntityAsync(GetRequest request, CancellationToken cancellationToken = default)
        {
            if (request is null) throw new ArgumentNullException(nameof(request));
            var type = _catalog.ResolveEntity(request.Entity);
            var keys = ParseKeys(type, request.KeyJson);

            return Task.FromResult(ExecuteInScope(sp =>
            {
                var service = ResolveViewService(sp, type);
                object? entity = keys.Length == 1
                    ? service.GetObject(keys[0], request.TableArgs!)
                    : service.SearchOne(BuildKeyFilter(type, keys), request.TableArgs);
                if (entity is null) return new GetResponse { Found = false };
                return new GetResponse
                {
                    Found = true,
                    Entity = JsonSerializer.SerializeToElement(entity, type, _jsonOptions),
                };
            }));
        }

        /// <inheritdoc />
        public Task<InsertResponse> InsertEntityAsync(InsertRequest request, CancellationToken cancellationToken = default)
        {
            EnsureWriteEnabled();
            if (request is null) throw new ArgumentNullException(nameof(request));
            var type = _catalog.ResolveEntity(request.Entity);
            var entity = DeserializeEntity(type, request.DataJson);

            return Task.FromResult(ExecuteInScope(sp =>
            {
                var service = ResolveWriteService(sp, type);
                var success = service.Insert(entity);
                return new InsertResponse
                {
                    Success = success,
                    Entity = JsonSerializer.SerializeToElement(entity, type, _jsonOptions),
                };
            }));
        }

        /// <inheritdoc />
        public Task<UpdateResponse> UpdateEntityAsync(UpdateRequest request, CancellationToken cancellationToken = default)
        {
            EnsureWriteEnabled();
            if (request is null) throw new ArgumentNullException(nameof(request));
            var type = _catalog.ResolveEntity(request.Entity);
            var entity = DeserializeEntity(type, request.DataJson);

            return Task.FromResult(ExecuteInScope(sp =>
            {
                var service = ResolveWriteService(sp, type);
                var success = service.Update(entity);
                return new UpdateResponse { Success = success };
            }));
        }

        /// <inheritdoc />
        public Task<DeleteResponse> DeleteEntityAsync(DeleteRequest request, CancellationToken cancellationToken = default)
        {
            EnsureWriteEnabled();
            if (request is null) throw new ArgumentNullException(nameof(request));
            var type = _catalog.ResolveEntity(request.Entity);

            if (!string.IsNullOrWhiteSpace(request.KeyJson))
            {
                var keys = ParseKeys(type, request.KeyJson);
                return Task.FromResult(ExecuteInScope(sp =>
                {
                    var service = ResolveWriteService(sp, type);
                    var success = keys.Length == 1
                        ? service.DeleteID(keys[0], request.TableArgs!)
                        : service.DeleteAll(BuildKeyFilter(type, keys), request.TableArgs) > 0;
                    return new DeleteResponse { Success = success, Affected = success ? 1 : 0 };
                }));
            }

            if (!string.IsNullOrWhiteSpace(request.FilterJson))
            {
                var filter = ParseLogicExpr(request.FilterJson);
                return Task.FromResult(ExecuteInScope(sp =>
                {
                    var service = ResolveWriteService(sp, type);
                    var affected = service.DeleteAll(filter, request.TableArgs);
                    return new DeleteResponse { Success = true, Affected = affected };
                }));
            }

            throw new ArgumentException("Either 'id' (key) or 'filter' is required for delete; deleting the whole table is not allowed.");
        }

        /// <inheritdoc />
        public Task<UpdateWhereResponse> UpdateWhereAsync(UpdateWhereRequest request, CancellationToken cancellationToken = default)
        {
            EnsureWriteEnabled();
            if (request is null) throw new ArgumentNullException(nameof(request));
            var type = _catalog.ResolveEntity(request.Entity);
            if (string.IsNullOrWhiteSpace(request.UpdateExprJson))
                throw new ArgumentException("UpdateExpr JSON is required.");

            UpdateExpr updateExpr;
            try
            {
                updateExpr = JsonSerializer.Deserialize<UpdateExpr>(request.UpdateExprJson)
                    ?? throw new ArgumentException("UpdateExpr JSON evaluated to null.");
            }
            catch (JsonException ex)
            {
                throw new ArgumentException($"Invalid UpdateExpr JSON: {ex.Message}", ex);
            }

            return Task.FromResult(ExecuteInScope(sp =>
            {
                var service = ResolveWriteService(sp, type);
                var affected = service.UpdateAll(updateExpr, request.TableArgs!);
                return new UpdateWhereResponse { Affected = affected };
            }));
        }

        #endregion

        #region 内部辅助

        private void EnsureWriteEnabled()
        {
            if (!_options.EnableWriteOperations)
                throw new InvalidOperationException(
                    "Write operations are disabled. Set LiteOrmMcpOptions.EnableWriteOperations = true (or start the CLI with --allow-write) to enable them.");
        }

        private static bool MatchesKeyword(Type type, string? tableName, string keyword)
        {
            return Contains(type.Name, keyword)
                || Contains(type.FullName, keyword)
                || Contains(tableName, keyword);

            static bool Contains(string? value, string keyword)
                => value is not null && value.Contains(keyword, StringComparison.OrdinalIgnoreCase);
        }

        private static bool MatchesServiceKeyword(Type type, string keyword)
        {
            return type.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || (type.FullName?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false);
        }

        private static TableDefinition GetDefinition(Type entityType)
        {
            return TableInfoProvider.Instance.GetTableDefinition(entityType)
                ?? throw new InvalidOperationException($"Entity '{entityType.Name}' has no TableDefinition metadata.");
        }

        private static string? GetDescription(MemberInfo? member)
        {
            return member?.GetCustomAttribute<DescriptionAttribute>(true)?.Description;
        }

        private static Expr DeserializeExpr(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("Expr JSON is required.");
            try
            {
                return JsonSerializer.Deserialize<Expr>(json)
                    ?? throw new ArgumentException("Expr JSON evaluated to null.");
            }
            catch (JsonException ex)
            {
                throw new ArgumentException($"Invalid Expr JSON: {ex.Message}", ex);
            }
        }

        private static LogicExpr? ParseLogicExpr(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var expr = JsonSerializer.Deserialize<LogicExpr>(json);
                if (expr is null) throw new ArgumentException("Filter JSON evaluated to null.");
                return expr;
            }
            catch (JsonException ex)
            {
                throw new ArgumentException($"Invalid filter Expr JSON: {ex.Message}", ex);
            }
        }

        private object DeserializeEntity(Type entityType, string? dataJson)
        {
            if (string.IsNullOrWhiteSpace(dataJson))
                throw new ArgumentException("Entity data JSON is required.");
            try
            {
                return JsonSerializer.Deserialize(dataJson, entityType, _jsonOptions)
                    ?? throw new ArgumentException("Entity data JSON evaluated to null.");
            }
            catch (JsonException ex)
            {
                throw new ArgumentException($"Invalid entity JSON for '{entityType.Name}': {ex.Message}", ex);
            }
        }

        private object[] ParseKeys(Type entityType, string? keyJson)
        {
            if (string.IsNullOrWhiteSpace(keyJson))
                throw new ArgumentException("Key value is required.");

            JsonElement root;
            try
            {
                using var doc = JsonDocument.Parse(keyJson);
                root = doc.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                throw new ArgumentException($"Invalid key JSON: {ex.Message}", ex);
            }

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

        private static IEntityViewService ResolveViewService(IServiceProvider serviceProvider, Type entityType)
        {
            return (IEntityViewService)serviceProvider.GetRequiredService(typeof(IEntityViewService<>).MakeGenericType(entityType));
        }

        private static IEntityService ResolveWriteService(IServiceProvider serviceProvider, Type entityType)
        {
            return (IEntityService)serviceProvider.GetRequiredService(typeof(IEntityService<>).MakeGenericType(entityType));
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

        private T ExecuteInScope<T>(Func<IServiceProvider, T> action)
        {
            using var scope = _scopeFactory.CreateScope();
            return action(scope.ServiceProvider);
        }

        #endregion
    }
}
