using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// LiteOrm MCP 工具集合定义：所有工具均通过 <see cref="ILiteOrmMcpGateway"/> 调用，
    /// 因此既可在进程内宿主中运行，也可通过远程网关（如 <c>LiteOrm.Cli</c> 中的 <c>RemoteLiteOrmMcpGateway</c>）运行。
    /// </summary>
    internal sealed class LiteOrmMcpTools
    {
        private readonly ILiteOrmMcpGateway _gateway;
        private readonly JsonSerializerOptions _jsonOptions;
        private readonly JsonSerializerOptions _indentedJsonOptions;
        private readonly IReadOnlyList<ToolDefinition> _tools;
        private readonly IReadOnlyList<Tool> _sdkTools;

        public LiteOrmMcpTools(ILiteOrmMcpGateway gateway, LiteOrmMcpOptions options)
        {
            _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
            if (options is null) throw new ArgumentNullException(nameof(options));
            _jsonOptions = options.JsonSerializerOptions;
            _indentedJsonOptions = new JsonSerializerOptions(options.JsonSerializerOptions)
            {
                WriteIndented = true,
                TypeInfoResolver = options.JsonSerializerOptions.TypeInfoResolver,
            };
            _tools = CreateAll(gateway, options).ToList();
            _sdkTools = _tools.Select(t => new Tool
            {
                Name = t.Name,
                Description = t.Description,
                InputSchema = JsonDocument.Parse(t.InputSchema.ToJsonString()).RootElement.Clone(),
            }).ToList();
        }

        public ValueTask<ListToolsResult> ListToolsAsync(RequestContext<ListToolsRequestParams> context, CancellationToken cancellationToken)
        {
            return ValueTask.FromResult(new ListToolsResult { Tools = _sdkTools.ToList() });
        }

        public async ValueTask<CallToolResult> CallToolAsync(RequestContext<CallToolRequestParams> context, CancellationToken cancellationToken)
        {
            var parameters = context.Params;
            var toolName = parameters?.Name;
            if (string.IsNullOrWhiteSpace(toolName))
                throw new McpProtocolException("Invalid params: 'name' is required.", McpErrorCode.InvalidParams);

            var tool = _tools.FirstOrDefault(t => string.Equals(t.Name, toolName, StringComparison.Ordinal));
            if (tool is null)
                throw new McpProtocolException($"Unknown tool: {toolName}", McpErrorCode.InvalidParams);

            var args = new LiteOrmMcpArguments(parameters?.Arguments);
            try
            {
                var payload = await tool.Handler(args, cancellationToken).ConfigureAwait(false);
                return BuildResult(payload);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new CallToolResult
                {
                    Content = new List<ContentBlock> { new TextContentBlock { Text = ex.Message } },
                    IsError = true,
                };
            }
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

        private static IEnumerable<ToolDefinition> CreateAll(ILiteOrmMcpGateway gateway, LiteOrmMcpOptions options)
        {
            var tools = new List<ToolDefinition>();
            tools.AddRange(CreateMetadataTools(gateway));
            tools.AddRange(CreateExprTools(gateway));
            tools.AddRange(CreateDataTools(gateway, options.EnableWriteOperations));
            if (options.EnableWriteOperations)
                tools.Add(CreateServiceInvokeTool(gateway));
            return tools;
        }

        private static IEnumerable<ToolDefinition> CreateMetadataTools(ILiteOrmMcpGateway gateway)
        {
            yield return new ToolDefinition
            {
                Name = "liteorm_list_entities",
                Description = "List the LiteOrm entity catalog (one row per base entity marked with [Table], aggregating entities with `View`-suffixed view types). Each item includes entityType (canonical name used as the 'entity' argument; writes use it), viewType (corresponding view type preferred by queries, or null if none), fullName, description, table name, data source, column count, and primary key. The 'entity' argument in other tools accepts both entityType and viewType.",
                InputSchema = Schema(
                    ("keyword", Str("Case-insensitive filter by entity name, view name, full name, or table name"), false),
                    ("dataSource", Str("Exact data source name filter"), false)),
                Handler = async (args, ct) => await gateway.ListEntitiesAsync(new EntityListRequest
                {
                    Keyword = args.GetString("keyword"),
                    DataSource = args.GetString("dataSource"),
                }, ct).ConfigureAwait(false),
            };

            yield return new ToolDefinition
            {
                Name = "liteorm_describe_entity",
                Description = "Describe an entity's table schema: entityType, viewType (schema and queries prefer the corresponding view type when present), fullName (of the resolved schema type), description, columns (property/column name, description, type, primary key, identity, computed, timestamp, nullable, length), insertable columns, updatable columns, primary key, and joined tables with descriptions. Use liteorm_describe_entity_relations to inspect the full forward/reverse relationship graph.",
                InputSchema = Schema(("entity", Str("Entity or view name (short name or full name); use liteorm_list_entities to discover entities"), true)),
                Handler = async (args, ct) => await gateway.DescribeEntityAsync(new EntitySchemaRequest
                {
                    Entity = args.RequireString("entity"),
                }, ct).ConfigureAwait(false),
            };

            yield return new ToolDefinition
            {
                Name = "liteorm_describe_entity_relations",
                Description = "Describe an entity's forward and reverse table relationships: returns entityType and viewType, and each relation edge has sourceEntity, targetEntity, and keyPairs (source/target property names) for understanding the relationship graph.",
                InputSchema = Schema(("entity", Str("Entity or view name (short name or full name); use liteorm_list_entities to discover entities"), true)),
                Handler = async (args, ct) => await gateway.DescribeEntityRelationsAsync(new EntityRelationsRequest
                {
                    Entity = args.RequireString("entity"),
                }, ct).ConfigureAwait(false),
            };

            yield return new ToolDefinition
            {
                Name = "liteorm_list_services",
                Description = "List service interfaces marked with [Service] (matching LiteOrm.Remote remote service names). Returns service name, description, method count, and permission summary.",
                InputSchema = Schema(("keyword", Str("Case-insensitive filter by service name or full name"), false)),
                Handler = async (args, ct) => await gateway.ListServicesAsync(new ServiceListRequest
                {
                    Keyword = args.GetString("keyword"),
                }, ct).ConfigureAwait(false),
            };

            yield return new ToolDefinition
            {
                Name = "liteorm_describe_service",
                Description = "Describe a service interface's description, methods, and parameter metadata (including method/parameter descriptions). Service names support generic forms (e.g. IEntityViewService<User>); method names follow [ServiceMethod] alias rules.",
                InputSchema = Schema(("service", Str("Service name (non-generic short name or generic name like IEntityViewService<User>)"), true)),
                Handler = async (args, ct) => await gateway.DescribeServiceAsync(new ServiceSchemaRequest
                {
                    Service = args.RequireString("service"),
                }, ct).ConfigureAwait(false),
            };
        }

        private static IEnumerable<ToolDefinition> CreateExprTools(ILiteOrmMcpGateway gateway)
        {
            yield return new ToolDefinition
            {
                Name = "liteorm_validate_expr",
                Description = "Deserialize and validate LiteOrm Expr JSON (compact or normal mode). mode=query validates a full query fragment, minimum validates basic logic expressions, and any only parses.",
                InputSchema = Schema(
                    ("expr", JsonOrString("Expr JSON (object or JSON string); see the LiteOrm Expr serialization format"), true),
                    ("entity", Str("Optional entity name for validating that the entity exists"), false),
                    ("mode", EnumStr(new[] { "query", "minimum", "any" }, "Validation mode, defaults to query"), false)),
                Handler = async (args, ct) => await gateway.ValidateExprAsync(new ExprValidateRequest
                {
                    ExprJson = args.RequireJsonString("expr"),
                    Entity = args.GetString("entity"),
                    Mode = args.GetString("mode"),
                }, ct).ConfigureAwait(false),
            };
        }

        private static ToolDefinition CreateServiceInvokeTool(ILiteOrmMcpGateway gateway)
        {
            return new ToolDefinition
            {
                Name = "liteorm_service_invoke",
                Description = "Invoke a public method on a [Service] interface (requires write operations enabled on the server). Use liteorm_list_services and liteorm_describe_service to discover service names, method call names, and parameter metadata. 'method' is the call name from describe_service methods[].name; generic methods use Name<Type,...>. 'arguments' is a JSON object keyed by parameter name (case-insensitive) or a JSON array in parameter declaration order; CancellationToken parameters are injected by the server and must be omitted. [ServicePermission] authorization and [ArgumentOut] parameter outputs are honored. Returns the method result (null for void/Task methods) and outArguments when present.",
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
                Handler = async (args, ct) => await gateway.InvokeServiceAsync(new ServiceInvokeRequest
                {
                    Service = args.RequireString("service"),
                    Method = args.RequireString("method"),
                    ArgumentsJson = args.GetJsonString("arguments") ?? args.GetJsonString("parameters") ?? args.GetJsonString("args"),
                }, ct).ConfigureAwait(false),
            };
        }

        private static IEnumerable<ToolDefinition> CreateDataTools(ILiteOrmMcpGateway gateway, bool enableWrite)
        {
            yield return new ToolDefinition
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
                Handler = async (args, ct) => await gateway.QueryEntitiesAsync(new QueryRequest
                {
                    Entity = args.RequireString("entity"),
                    Filter = args.GetLogicExpr("filter"),
                    OrderBy = args.GetOrderBy("orderBy"),
                    Skip = args.GetInt("skip"),
                    Take = args.GetInt("take"),
                    TableArgs = args.GetStringArray("tableArgs"),
                    IncludeTotal = args.GetBool("includeTotal"),
                }, ct).ConfigureAwait(false),
            };

            yield return new ToolDefinition
            {
                Name = "liteorm_query_dynamic",
                Description = "Execute a dynamic projection query from a SelectExpr JSON. $table/source may be omitted to default to the query type resolved from 'entity' (view type preferred). Returns dictionary rows keyed by column name/alias via SearchAsDict when resultType is omitted, blank, or not an internal basic scalar type. Only basic scalar result types are supported (C# aliases like string/int, System.* names like Int32/DateTime, or CLR full names); scalar projection requires exactly one selected column and reads only column 0. Results are bounded by server MaxRows, MaxSelectItems, and MaxOutputCharacters.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("selectExpr", JsonOrString("Complete SelectExpr JSON (object or JSON string) including source, filter, ordering, paging, and selected columns"), true),
                    ("resultType", Str("Optional scalar result type for SearchAs projection: basic type alias (e.g. string, int), System.* name, or CLR full name; omit, leave blank, or pass any other value to read rows as dictionaries (SearchAsDict)"), false),
                    ("tableArgs", StrArray("Sharding table name arguments"), false),
                    ("includeTotal", Bool("Whether to also return the total count matching the SelectExpr Where condition"), false)),
                Handler = async (args, ct) => await gateway.QueryDynamicEntitiesAsync(new DynamicQueryRequest
                {
                    Entity = args.RequireString("entity"),
                    SelectExpr = args.GetSelectExpr("selectExpr") ?? throw new ArgumentException("Argument 'selectExpr' is required."),
                    ResultType = args.GetString("resultType"),
                    TableArgs = args.GetStringArray("tableArgs"),
                    IncludeTotal = args.GetBool("includeTotal"),
                }, ct).ConfigureAwait(false),
            };

            yield return new ToolDefinition
            {
                Name = "liteorm_count",
                Description = "Count rows for an entity matching the filter.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("filter", JsonOrString("Filter condition (LogicExpr JSON)"), false),
                    ("tableArgs", StrArray("Sharding table name arguments"), false)),
                Handler = async (args, ct) => await gateway.CountEntitiesAsync(new CountRequest
                {
                    Entity = args.RequireString("entity"),
                    Filter = args.GetLogicExpr("filter"),
                    TableArgs = args.GetStringArray("tableArgs"),
                }, ct).ConfigureAwait(false),
            };

            yield return new ToolDefinition
            {
                Name = "liteorm_get",
                Description = "Read a single entity by primary key. Pass a scalar for a single primary key (e.g. 1 or \"abc\"); pass an array in primary key property order for composite keys.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("id", JsonValue("Primary key value: scalar for single key, array for composite key"), true),
                    ("tableArgs", StrArray("Sharding table name arguments"), false)),
                Handler = async (args, ct) => await gateway.GetEntityAsync(new GetRequest
                {
                    Entity = args.RequireString("entity"),
                    KeyJson = args.RequireRawJson("id"),
                    TableArgs = args.GetStringArray("tableArgs"),
                }, ct).ConfigureAwait(false),
            };

            if (!enableWrite) yield break;

            yield return new ToolDefinition
            {
                Name = "liteorm_insert",
                Description = "Insert an entity (requires write operations enabled on the server). data is a JSON entity object (camelCase or PascalCase property names); returns success and the entity JSON with the generated key written back.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("data", Object("Entity JSON object"), true),
                    ("tableArgs", StrArray("Sharding table name arguments (insert/update only apply to entities implementing IArged)"), false)),
                Handler = async (args, ct) => await gateway.InsertEntityAsync(new InsertRequest
                {
                    Entity = args.RequireString("entity"),
                    DataJson = args.RequireRawJson("data"),
                    TableArgs = args.GetStringArray("tableArgs"),
                }, ct).ConfigureAwait(false),
            };

            yield return new ToolDefinition
            {
                Name = "liteorm_update",
                Description = "Update an entity by primary key (requires write operations enabled on the server). data is a JSON entity object including the primary key.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("data", Object("Entity JSON object (must include the primary key)"), true),
                    ("tableArgs", StrArray("Sharding table name arguments (insert/update only apply to entities implementing IArged)"), false)),
                Handler = async (args, ct) => await gateway.UpdateEntityAsync(new UpdateRequest
                {
                    Entity = args.RequireString("entity"),
                    DataJson = args.RequireRawJson("data"),
                    TableArgs = args.GetStringArray("tableArgs"),
                }, ct).ConfigureAwait(false),
            };

            yield return new ToolDefinition
            {
                Name = "liteorm_delete",
                Description = "Delete entities (requires write operations enabled on the server). Delete by primary key via id, or batch delete via filter; at least one is required and empty requests are rejected to prevent deleting the whole table.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("id", JsonValue("Primary key value (scalar for single key or array for composite key)"), false),
                    ("filter", JsonOrString("Filter condition (LogicExpr JSON)"), false),
                    ("tableArgs", StrArray("Sharding table name arguments"), false)),
                Handler = async (args, ct) => await gateway.DeleteEntityAsync(new DeleteRequest
                {
                    Entity = args.RequireString("entity"),
                    KeyJson = args.Has("id") ? args.RequireRawJson("id") : null,
                    Filter = args.GetLogicExpr("filter"),
                    TableArgs = args.GetStringArray("tableArgs"),
                }, ct).ConfigureAwait(false),
            };

            yield return new ToolDefinition
            {
                Name = "liteorm_update_where",
                Description = "Batch update rows matching an UpdateExpr JSON (requires write operations enabled on the server). Returns the affected row count. $table may be omitted (e.g. {\"$update\": {}}) to default to the base entity resolved from 'entity'.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("updateExpr", JsonOrString("UpdateExpr JSON (including $update, Sets and Where; $table may be omitted to default to the entity type)"), true),
                    ("tableArgs", StrArray("Sharding table name arguments"), false)),
                Handler = async (args, ct) => await gateway.UpdateWhereAsync(new UpdateWhereRequest
                {
                    Entity = args.RequireString("entity"),
                    UpdateExprJson = args.RequireJsonString("updateExpr"),
                    TableArgs = args.GetStringArray("tableArgs"),
                }, ct).ConfigureAwait(false),
            };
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

        private sealed class ToolDefinition
        {
            public required string Name { get; init; }
            public required string Description { get; init; }
            public required JsonObject InputSchema { get; init; }
            public required Func<LiteOrmMcpArguments, CancellationToken, Task<object?>> Handler { get; init; }
        }
    }
}
