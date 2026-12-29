using LiteOrm.Common;
using LiteOrm.Service;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// LiteOrm MCP 工具处理器：内置工具与自定义工具通过同一注册表合并、按工具筛选规则暴露与调用。
    /// </summary>
    internal sealed class LiteOrmMcpTools
    {
        private readonly JsonSerializerOptions _jsonOptions;
        private readonly JsonSerializerOptions _indentedJsonOptions;
        private readonly IServiceProvider? _services;
        private readonly IServiceScopeFactory? _scopeFactory;
        private readonly IReadOnlyList<LiteOrmMcpToolDefinition> _tools;
        private readonly Dictionary<string, LiteOrmMcpToolDefinition> _toolsByName;
        private readonly ILiteOrmMcpInterceptor[] _interceptors;
        private readonly LiteOrmMcpSkills _skills;

        public LiteOrmMcpTools(
            ILiteOrmMcpGateway gateway,
            LiteOrmMcpOptions options,
            IServiceProvider? services = null)
        {
            _ = gateway ?? throw new ArgumentNullException(nameof(gateway));
            if (options is null) throw new ArgumentNullException(nameof(options));
            _services = services;
            _scopeFactory = services?.GetService(typeof(IServiceScopeFactory)) as IServiceScopeFactory;
            _jsonOptions = options.JsonSerializerOptions;
            _indentedJsonOptions = new JsonSerializerOptions(options.JsonSerializerOptions)
            {
                WriteIndented = true,
                TypeInfoResolver = options.JsonSerializerOptions.TypeInfoResolver,
            };
            _skills = new LiteOrmMcpSkills(options);
            _interceptors = LiteOrmMcpInterceptorPipeline.Capture(options);
            _tools = BuildDefinitions(gateway, options, _skills);
            _toolsByName = _tools.ToDictionary(t => t.Name, StringComparer.Ordinal);
        }

        private List<Tool> CreateSdkTools()
        {
            return _tools.Select(t => new Tool
            {
                Name = t.Name,
                Description = t.Description,
                InputSchema = JsonDocument.Parse(t.InputSchema.ToJsonString()).RootElement.Clone(),
            }).ToList();
        }

        public async ValueTask<ListToolsResult> ListToolsAsync(RequestContext<ListToolsRequestParams> context, CancellationToken cancellationToken)
        {
            AsyncServiceScope? scope = null;
            try
            {
                IServiceProvider? callServices = _services;
                if (_scopeFactory is not null)
                {
                    scope = _scopeFactory.CreateAsyncScope();
                    callServices = scope.Value.ServiceProvider;
                }

                var interceptorContext = new LiteOrmMcpListInterceptorContext(LiteOrmMcpListKind.Tools, callServices, cancellationToken);
                var interceptors = LiteOrmMcpInterceptorPipeline.Resolve(_interceptors, callServices);
                var next = LiteOrmMcpInterceptorPipeline.Build(
                    interceptors,
                    interceptorContext,
                    static (interceptor, ctx, inner) => interceptor.OnListToolsAsync(ctx, inner),
                    () => ValueTask.FromResult(new ListToolsResult { Tools = CreateSdkTools() }));
                return await next().ConfigureAwait(false);
            }
            finally
            {
                if (scope.HasValue)
                    await scope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }

        public async ValueTask<CallToolResult> CallToolAsync(RequestContext<CallToolRequestParams> context, CancellationToken cancellationToken)
        {
            var parameters = context.Params;
            var toolName = parameters?.Name;
            if (string.IsNullOrWhiteSpace(toolName))
                throw new McpProtocolException("Invalid params: 'name' is required.", McpErrorCode.InvalidParams);

            if (!_toolsByName.TryGetValue(toolName, out var tool))
                throw new McpProtocolException($"Unknown tool: {toolName}", McpErrorCode.InvalidParams);

            AsyncServiceScope? scope = null;
            try
            {
                IServiceProvider? callServices = _services;
                if (_scopeFactory is not null)
                {
                    scope = _scopeFactory.CreateAsyncScope();
                    callServices = scope.Value.ServiceProvider;
                }

                var interceptorContext = new LiteOrmMcpToolInterceptorContext(toolName, parameters?.Arguments, callServices, cancellationToken);
                var interceptors = LiteOrmMcpInterceptorPipeline.Resolve(_interceptors, callServices);
                var next = LiteOrmMcpInterceptorPipeline.Build(
                    interceptors,
                    interceptorContext,
                    static (interceptor, ctx, inner) => interceptor.OnCallToolAsync(ctx, inner),
                    () => InvokeToolAsync(tool, interceptorContext, callServices, cancellationToken));
                return await next().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return BuildErrorResult(ex);
            }
            finally
            {
                if (scope.HasValue)
                    await scope.Value.DisposeAsync().ConfigureAwait(false);
            }
        }

        private async ValueTask<CallToolResult> InvokeToolAsync(
            LiteOrmMcpToolDefinition tool,
            LiteOrmMcpToolInterceptorContext interceptorContext,
            IServiceProvider? callServices,
            CancellationToken cancellationToken)
        {
            var toolContext = new LiteOrmMcpToolContext(interceptorContext.CreateArguments(), callServices, cancellationToken);
            var payload = await tool.Handler(toolContext, cancellationToken).ConfigureAwait(false);
            return BuildResult(payload);
        }

        private CallToolResult BuildResult(object? payload)
        {
            string json;
            if (payload is null)
            {
                json = "null";
            }
            else if (payload is string text)
            {
                json = JsonSerializer.Serialize(text, _jsonOptions.GetTypeInfo(typeof(string)));
            }
            else if (payload is JsonNode node)
            {
                json = node.ToJsonString(_jsonOptions);
            }
            else if (payload is JsonElement element)
            {
                json = element.GetRawText();
            }
            else
            {
                json = JsonSerializer.Serialize(payload, _jsonOptions.GetTypeInfo(payload.GetType()));
            }

            JsonNode? parsed = null;
            try
            {
                parsed = JsonNode.Parse(json);
            }
            catch (JsonException)
            {
                // 非 JSON 文本时仅返回 text 内容
            }

            var content = new List<ContentBlock>
            {
                new TextContentBlock { Text = parsed is not null ? parsed.ToJsonString(_indentedJsonOptions) : json },
            };

            var result = new CallToolResult
            {
                Content = content,
                IsError = false,
            };

            if (parsed is JsonObject structured)
                result.StructuredContent = JsonDocument.Parse(structured.ToJsonString(_jsonOptions)).RootElement.Clone();

            return result;
        }

        private CallToolResult BuildErrorResult(Exception ex)
        {
            var (errorCode, hint, field) = ex switch
            {
                McpToolException toolError => (toolError.ErrorCode, toolError.Hint, toolError.Field),
                LiteOrmMcpValidationException validationError => ("invalid_argument", "Check the tool arguments and their JSON shape.", validationError.Field),
                ArgumentException or JsonException => ("invalid_argument", "Check the tool arguments and their JSON shape.", (ex as ArgumentException)?.ParamName),
                KeyNotFoundException => ("not_found", "Use the metadata tools to discover valid entity, service, and method names.", null),
                AmbiguousMatchException => ("ambiguous", "Use a more specific method name or [ServiceMethod(MethodName=...)] alias.", "method"),
                ServicePermissionException or UnauthorizedAccessException => ("forbidden", "Provide credentials with the required role.", null),
                InvalidOperationException => ("operation_not_allowed", "Check the server ToolFilter and LiteOrm configuration.", null),
                _ => ("internal_error", null, null),
            };

            var error = new McpToolError
            {
                ErrorCode = errorCode,
                Message = ex.Message,
                Hint = hint,
                Field = field,
            };
            var structured = JsonSerializer.SerializeToElement(error, _jsonOptions.GetTypeInfo(typeof(McpToolError)));
            return new CallToolResult
            {
                Content = new List<ContentBlock> { new TextContentBlock { Text = error.Message } },
                StructuredContent = structured,
                IsError = true,
            };
        }

        private static IReadOnlyList<LiteOrmMcpToolDefinition> BuildDefinitions(
            ILiteOrmMcpGateway gateway,
            LiteOrmMcpOptions options,
            LiteOrmMcpSkills skills)
        {
            var merged = new Dictionary<string, LiteOrmMcpToolDefinition>(StringComparer.Ordinal);
            foreach (var tool in CreateBuiltInTools(gateway, skills))
                merged[tool.Name] = tool;
            foreach (var tool in options.Tools)
            {
                if (string.IsNullOrWhiteSpace(tool.Name))
                    throw new ArgumentException("Custom MCP tool name is required.", nameof(options));
                merged[tool.Name] = tool;
            }

            return merged.Values
                .Where(t => options.IsToolEnabled(t.Name))
                .ToList();
        }

        private static IEnumerable<LiteOrmMcpToolDefinition> CreateBuiltInTools(ILiteOrmMcpGateway gateway, LiteOrmMcpSkills skills)
        {
            foreach (var tool in CreateMetadataTools(gateway)) yield return tool;
            foreach (var tool in CreateExprTools(gateway)) yield return tool;
            foreach (var tool in CreateSkillTools(skills)) yield return tool;
            foreach (var tool in CreateDataTools(gateway)) yield return tool;
            yield return CreateServiceInvokeTool(gateway);
        }

        private static IEnumerable<LiteOrmMcpToolDefinition> CreateSkillTools(LiteOrmMcpSkills skills)
        {
            yield return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_list_skills",
                Description = "List available LiteOrm MCP skills (online usage guides for this server). Each item includes name, title, description, and mimeType. Fetch a skill with liteorm_get_skill or read liteorm://skills/{name}.",
                InputSchema = Schema(),
                Handler = (_, _) => ValueTask.FromResult<object?>(skills.List()),
            };

            yield return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_get_skill",
                Description = "Get the full content of a LiteOrm MCP skill by name (built-in skill 'liteorm-basic' covers schema discovery, Expr validation, querying, and safe write/service usage). Use liteorm_list_skills to discover available skills, or read liteorm://skills/{name}.",
                InputSchema = Schema(("name", Str("Skill name from liteorm_list_skills"), true)),
                Handler = async (ctx, ct) =>
                {
                    var name = ctx.Arguments.RequireString("name");
                    var skill = skills.Get(name);
                    var content = await skills.GetContentAsync(skill, ctx.Services, ct).ConfigureAwait(false);
                    return new SkillContentResponse
                    {
                        Name = skill.Name,
                        Title = skill.Title,
                        Description = skill.Description,
                        MimeType = skill.MimeType,
                        Content = content,
                    };
                },
            };
        }

        private static IEnumerable<LiteOrmMcpToolDefinition> CreateMetadataTools(ILiteOrmMcpGateway gateway)
        {
            yield return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_list_entities",
                Description = "List the LiteOrm entity catalog (one row per base entity marked with [Table], aggregating entities with `View`-suffixed view types). Each item includes entityType (canonical name used as the 'entity' argument; writes use it), viewType (corresponding view type preferred by queries, or null if none), fullName, description, displayName, table name, data source, column count, and primary key. The 'entity' argument in other tools accepts both entityType and viewType.",
                InputSchema = Schema(
                    ("keyword", Str("Case-insensitive filter by entity name, view name, full name, or table name"), false),
                    ("dataSource", Str("Exact data source name filter"), false)),
                Handler = async (ctx, ct) => await gateway.ListEntitiesAsync(new EntityListRequest
                {
                    Keyword = ctx.Arguments.GetString("keyword"),
                    DataSource = ctx.Arguments.GetString("dataSource"),
                }, ct).ConfigureAwait(false),
            };

            yield return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_describe_entity",
                Description = "Describe an entity's table schema: entityType, viewType (schema and queries prefer the corresponding view type when present), fullName (of the resolved schema type), description, displayName, columns (property/column name, description, displayName, type, primary key, identity, computed, timestamp, nullable, length, index), insertable/updatable columns, primary key, joined tables with descriptions/displayNames, and table-level indexes (name, database column names, uniqueness). Use liteorm_describe_entity_relations to inspect the full forward/reverse relationship graph.",
                InputSchema = Schema(("entity", Str("Entity or view name (short name or full name); use liteorm_list_entities to discover entities"), true)),
                Handler = async (ctx, ct) => await gateway.DescribeEntityAsync(new EntitySchemaRequest
                {
                    Entity = ctx.Arguments.RequireString("entity"),
                }, ct).ConfigureAwait(false),
            };

            yield return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_describe_entity_relations",
                Description = "Describe an entity's forward and reverse table relationships: returns entityType and viewType, and each relation edge has sourceEntity, targetEntity, and keyPairs (source/target property names) for understanding the relationship graph.",
                InputSchema = Schema(("entity", Str("Entity or view name (short name or full name); use liteorm_list_entities to discover entities"), true)),
                Handler = async (ctx, ct) => await gateway.DescribeEntityRelationsAsync(new EntityRelationsRequest
                {
                    Entity = ctx.Arguments.RequireString("entity"),
                }, ct).ConfigureAwait(false),
            };

            yield return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_list_services",
                Description = "List service interfaces marked with [Service] (matching LiteOrm.Remote remote service names). Returns service name, description, displayName, method count, and permission summary.",
                InputSchema = Schema(("keyword", Str("Case-insensitive filter by service name or full name"), false)),
                Handler = async (ctx, ct) => await gateway.ListServicesAsync(new ServiceListRequest
                {
                    Keyword = ctx.Arguments.GetString("keyword"),
                }, ct).ConfigureAwait(false),
            };

            yield return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_describe_service",
                Description = "Describe a service interface's description, displayName, methods, and parameter metadata (including method/parameter descriptions and displayNames). Service names support generic forms (e.g. IEntityViewService<User>); method names follow [ServiceMethod] alias rules.",
                InputSchema = Schema(("service", Str("Service name (non-generic short name or generic name like IEntityViewService<User>)"), true)),
                Handler = async (ctx, ct) => await gateway.DescribeServiceAsync(new ServiceSchemaRequest
                {
                    Service = ctx.Arguments.RequireString("service"),
                }, ct).ConfigureAwait(false),
            };
        }

        private static IEnumerable<LiteOrmMcpToolDefinition> CreateExprTools(ILiteOrmMcpGateway gateway)
        {
            yield return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_validate_expr",
                Description = "Deserialize and validate LiteOrm Expr JSON (compact or normal mode). mode=query validates a full query fragment, minimum validates basic logic expressions, and any only parses. See liteorm://expr-format for the format. Column names are not validated; use liteorm_describe_entity for schema.",
                InputSchema = Schema(
                    ("expr", JsonOrString("Expr JSON (object or JSON string); see liteorm://expr-format"), true),
                    ("entity", Str("Optional entity name to verify that the entity exists"), false),
                    ("mode", EnumStr(new[] { "query", "minimum", "any" }, "Validation mode, defaults to query"), false)),
                Handler = async (ctx, ct) => await gateway.ValidateExprAsync(new ExprValidateRequest
                {
                    Expr = GetExprArgument(ctx.Arguments),
                    Entity = ctx.Arguments.GetString("entity"),
                    Mode = ctx.Arguments.GetString("mode"),
                }, ct).ConfigureAwait(false),
            };
        }

        private static LiteOrmMcpToolDefinition CreateServiceInvokeTool(ILiteOrmMcpGateway gateway)
        {
            return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_service_invoke",
                Description = "Invoke a public method on a [Service] interface (requires the host ToolFilter to allow liteorm_service_invoke). Use liteorm_list_services and liteorm_describe_service to discover service names, method call names, and parameter metadata. 'method' is the call name from describe_service methods[].name; generic methods use Name<Type,...>. 'arguments' is a JSON object keyed by parameter name (case-insensitive) or a JSON array in parameter declaration order; CancellationToken parameters are injected by the server and must be omitted. [ServicePermission] authorization and [ArgumentOut] parameter outputs are honored. Returns the method result (null for void/Task methods) and outArguments when present.",
                InputSchema = Schema(
                    ("service", Str("Service name (non-generic short/full name, [Service].Name alias, or generic service name such as IEntityViewService<User>)"), true),
                    ("method", Str("Method call name from describe_service methods[].name ([ServiceMethod].MethodName or declared method name); generic methods use Name<Type,...>"), true),
                    ("arguments", new JsonObject
                    {
                        ["description"] = "Argument values as a JSON object keyed by parameter name (case-insensitive), a JSON array in parameter declaration order, or a JSON string containing either; omit for parameterless methods",
                        ["oneOf"] = new JsonArray(new JsonNode?[]
                        {
                            new JsonObject { ["type"] = "object" },
                            new JsonObject { ["type"] = "array" },
                            new JsonObject { ["type"] = "string" },
                        }),
                    }, false)),
                Handler = async (ctx, ct) => await gateway.InvokeServiceAsync(new ServiceInvokeRequest
                {
                    Service = ctx.Arguments.RequireString("service"),
                    Method = ctx.Arguments.RequireString("method"),
                    Arguments = GetServiceArguments(ctx.Arguments),
                }, ct).ConfigureAwait(false),
            };
        }

        private static IEnumerable<LiteOrmMcpToolDefinition> CreateDataTools(ILiteOrmMcpGateway gateway)
        {
            yield return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_query",
                Description = "Query rows for an entity: filter is LogicExpr JSON; orderBy supports [{field, descending}] or \"Name:asc,Age:desc\"; supports skip/take paging, tableArgs sharding, and includeTotal. Returns camelCase JSON records. For dynamic projection queries, use liteorm_query_dynamic.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("filter", JsonOrString("Filter condition (LogicExpr JSON object or JSON string)"), false),
                    ("orderBy", new JsonObject
                    {
                        ["description"] = "Array of sort items ({field, descending?}) or a string",
                        ["oneOf"] = new JsonArray(new JsonNode?[]
                        {
                            new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "object" } },
                            new JsonObject { ["type"] = "string" },
                        }),
                    }, false),
                    ("skip", Int("Number of rows to skip, defaults to 0"), false),
                    ("take", Int("Maximum rows to return; defaults to and capped by server MaxRows"), false),
                    ("tableArgs", StrArray("Sharding table name arguments"), false),
                    ("includeTotal", Bool("Whether to also return the total count matching the filter"), false)),
                Handler = async (ctx, ct) => await gateway.QueryEntitiesAsync(new QueryRequest
                {
                    Entity = ctx.Arguments.RequireString("entity"),
                    Filter = ctx.Arguments.GetLogicExpr("filter"),
                    OrderBy = ctx.Arguments.GetOrderBy("orderBy"),
                    Skip = ctx.Arguments.GetInt("skip"),
                    Take = ctx.Arguments.GetInt("take"),
                    TableArgs = ctx.Arguments.GetStringArray("tableArgs"),
                    IncludeTotal = ctx.Arguments.GetBool("includeTotal"),
                }, ct).ConfigureAwait(false),
            };

            yield return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_query_dynamic",
                Description = "Execute a dynamic projection query from a QueryExpr JSON. $table/source may be omitted to default to the query type resolved from 'entity' (view type preferred). Returns dictionary rows keyed by column name/alias via SearchAsDict when resultType is omitted, blank, or not an internal basic scalar type. Only basic scalar result types are supported (C# aliases like string/int, System.* names like Int32/DateTime, or CLR full names); scalar projection requires exactly one selected column. Results are bounded by server MaxRows, MaxSelectItems, and MaxOutputCharacters.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("selectExpr", JsonOrString("Complete QueryExpr JSON (object or JSON string) including source, filter, ordering, paging, and selected columns"), true),
                    ("resultType", Str("Optional scalar result type for SearchAs projection: basic type alias (e.g. string, int), System.* name, or CLR full name; omit, leave blank, or pass any other value to read rows as dictionaries (SearchAsDict)"), false),
                    ("tableArgs", StrArray("Sharding table name arguments"), false),
                    ("includeTotal", Bool("Whether to also return the total count matching the QueryExpr Where condition"), false)),
                Handler = async (ctx, ct) => await gateway.QueryDynamicEntitiesAsync(new DynamicQueryRequest
                {
                    Entity = ctx.Arguments.RequireString("entity"),
                    QueryExpr = ctx.Arguments.GetQueryExpr("selectExpr") ?? throw new LiteOrmMcpValidationException("selectExpr", "Argument 'selectExpr' is required."),
                    ResultType = ctx.Arguments.GetString("resultType"),
                    TableArgs = ctx.Arguments.GetStringArray("tableArgs"),
                    IncludeTotal = ctx.Arguments.GetBool("includeTotal"),
                }, ct).ConfigureAwait(false),
            };

            yield return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_count",
                Description = "Count rows for an entity matching the filter.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("filter", JsonOrString("Filter condition (LogicExpr JSON)"), false),
                    ("tableArgs", StrArray("Sharding table name arguments"), false)),
                Handler = async (ctx, ct) => await gateway.CountEntitiesAsync(new CountRequest
                {
                    Entity = ctx.Arguments.RequireString("entity"),
                    Filter = ctx.Arguments.GetLogicExpr("filter"),
                    TableArgs = ctx.Arguments.GetStringArray("tableArgs"),
                }, ct).ConfigureAwait(false),
            };

            yield return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_get",
                Description = "Read a single entity by primary key. Pass a scalar for a single primary key (e.g. 1 or \"abc\"); pass an array in primary key property order for composite keys.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("id", JsonValue("Primary key value: scalar for single key, array for composite key"), true),
                    ("tableArgs", StrArray("Sharding table name arguments"), false)),
                Handler = async (ctx, ct) => await gateway.GetEntityAsync(new GetRequest
                {
                    Entity = ctx.Arguments.RequireString("entity"),
                    Key = ctx.Arguments.RequireJsonElement("id"),
                    TableArgs = ctx.Arguments.GetStringArray("tableArgs"),
                }, ct).ConfigureAwait(false),
            };

            yield return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_insert",
                Description = "Insert an entity (requires the host ToolFilter to allow liteorm_insert). data is a JSON entity object (camelCase or PascalCase property names); returns success and the entity JSON with the generated key written back.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("data", Object("Entity JSON object"), true),
                    ("tableArgs", StrArray("Sharding table name arguments (insert/update only apply to entities implementing IArged)"), false)),
                Handler = async (ctx, ct) => await gateway.InsertEntityAsync(new InsertRequest
                {
                    Entity = ctx.Arguments.RequireString("entity"),
                    Data = ctx.Arguments.RequireJsonElement("data", parseJsonString: true),
                    TableArgs = ctx.Arguments.GetStringArray("tableArgs"),
                }, ct).ConfigureAwait(false),
            };

            yield return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_update",
                Description = "Update an entity by primary key (requires the host ToolFilter to allow liteorm_update). data is a JSON entity object including the primary key.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("data", Object("Entity JSON object (must include the primary key)"), true),
                    ("tableArgs", StrArray("Sharding table name arguments (insert/update only apply to entities implementing IArged)"), false)),
                Handler = async (ctx, ct) => await gateway.UpdateEntityAsync(new UpdateRequest
                {
                    Entity = ctx.Arguments.RequireString("entity"),
                    Data = ctx.Arguments.RequireJsonElement("data", parseJsonString: true),
                    TableArgs = ctx.Arguments.GetStringArray("tableArgs"),
                }, ct).ConfigureAwait(false),
            };

            yield return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_delete",
                Description = "Delete entities (requires the host ToolFilter to allow liteorm_delete). Delete by primary key via id, or batch delete via filter; at least one is required and empty requests are rejected to prevent deleting the whole table.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("id", JsonValue("Primary key value (scalar for single key or array for composite key)"), false),
                    ("filter", JsonOrString("Filter condition (LogicExpr JSON)"), false),
                    ("tableArgs", StrArray("Sharding table name arguments"), false)),
                Handler = async (ctx, ct) => await gateway.DeleteEntityAsync(new DeleteRequest
                {
                    Entity = ctx.Arguments.RequireString("entity"),
                    Key = ctx.Arguments.Has("id") ? ctx.Arguments.RequireJsonElement("id") : null,
                    Filter = ctx.Arguments.GetLogicExpr("filter"),
                    TableArgs = ctx.Arguments.GetStringArray("tableArgs"),
                }, ct).ConfigureAwait(false),
            };

            yield return new LiteOrmMcpToolDefinition
            {
                Name = "liteorm_update_where",
                Description = "Batch update rows matching an UpdateExpr JSON (requires the host ToolFilter to allow liteorm_update_where). Returns the affected row count. $table may be omitted (e.g. {\"$update\": {}}) to default to the base entity resolved from 'entity'.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("updateExpr", JsonOrString("UpdateExpr JSON (including $update, Sets and Where; $table may be omitted to default to the entity type)"), true),
                    ("tableArgs", StrArray("Sharding table name arguments"), false)),
                Handler = async (ctx, ct) => await gateway.UpdateWhereAsync(new UpdateWhereRequest
                {
                    Entity = ctx.Arguments.RequireString("entity"),
                    UpdateExpr = ctx.Arguments.RequireJsonElement("updateExpr", parseJsonString: true),
                    TableArgs = ctx.Arguments.GetStringArray("tableArgs"),
                }, ct).ConfigureAwait(false),
            };
        }

        private static JsonElement GetExprArgument(LiteOrmMcpArguments args)
        {
            if (!args.TryGet("expr", out var value))
                throw new LiteOrmMcpValidationException("expr", "Argument 'expr' is required.");
            if (value.ValueKind != JsonValueKind.String) return value.Clone();

            var text = value.GetString();
            if (string.IsNullOrWhiteSpace(text))
                throw new LiteOrmMcpValidationException("expr", "Argument 'expr' is required.");
            try
            {
                using var document = JsonDocument.Parse(text);
                return document.RootElement.Clone();
            }
            catch (JsonException)
            {
                // 交给网关返回 valid=false 与解析错误
                return value.Clone();
            }
        }

        private static JsonElement? GetServiceArguments(LiteOrmMcpArguments args)
        {
            foreach (var name in new[] { "arguments", "parameters", "args" })
            {
                if (args.Has(name)) return args.RequireJsonElement(name, parseJsonString: true);
            }
            return null;
        }

        #region Schema 辅助

        private static JsonObject Schema(params (string Name, JsonObject Schema, bool Required)[] properties)
        {
            var props = new JsonObject();
            var required = new JsonArray();
            foreach (var (name, schema, isRequired) in properties)
            {
                props[name] = schema;
                if (isRequired) required.Add((JsonNode?)System.Text.Json.Nodes.JsonValue.Create(name));
            }

            var result = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = props,
            };
            if (required.Count > 0)
                result["required"] = required;
            return result;
        }

        private static JsonObject Str(string description) => new() { ["type"] = "string", ["description"] = description };

        private static JsonObject Int(string description) => new() { ["type"] = "integer", ["description"] = description };

        private static JsonObject Bool(string description) => new() { ["type"] = "boolean", ["description"] = description };

        private static JsonObject Object(string description) => new() { ["type"] = "object", ["description"] = description };

        private static JsonObject EnumStr(string[] values, string description)
        {
            var enumArray = new JsonArray(values.Select(value => (JsonNode?)System.Text.Json.Nodes.JsonValue.Create(value)).ToArray());
            return new JsonObject { ["type"] = "string", ["enum"] = enumArray, ["description"] = description };
        }

        private static JsonObject StrArray(string description) => new()
        {
            ["type"] = "array",
            ["items"] = new JsonObject { ["type"] = "string" },
            ["description"] = description,
        };

        private static JsonObject JsonOrString(string description) => new()
        {
            ["description"] = description,
            ["oneOf"] = new JsonArray(new JsonNode?[]
            {
                new JsonObject { ["type"] = "object" },
                new JsonObject { ["type"] = "string" },
            }),
        };

        private static JsonObject JsonValue(string description) => new()
        {
            ["description"] = description,
            ["oneOf"] = new JsonArray(new JsonNode?[]
            {
                new JsonObject { ["type"] = "string" },
                new JsonObject { ["type"] = "number" },
                new JsonObject { ["type"] = "integer" },
                new JsonObject { ["type"] = "boolean" },
                new JsonObject { ["type"] = "array" },
            }),
        };

        #endregion
    }
}
