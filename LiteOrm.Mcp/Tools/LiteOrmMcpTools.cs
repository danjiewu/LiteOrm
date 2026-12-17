using System.Text.Json.Nodes;

namespace LiteOrm.Mcp
{
    /// <summary>
    /// LiteOrm MCP 工具集合定义：所有工具均通过 <see cref="ILiteOrmMcpGateway"/> 调用，
    /// 因此既可在进程内宿主中运行，也可通过远程网关（如 <c>LiteOrm.Cli</c> 中的 <c>RemoteLiteOrmMcpGateway</c>）运行。
    /// </summary>
    internal static class LiteOrmMcpTools
    {
        public static IReadOnlyList<McpTool> CreateAll(ILiteOrmMcpGateway gateway, LiteOrmMcpOptions options)
        {
            var tools = new List<McpTool>();
            tools.AddRange(CreateMetadataTools(gateway));
            tools.AddRange(CreateExprTools(gateway));
            tools.AddRange(CreateDataTools(gateway, options.EnableWriteOperations));
            return tools;
        }

        private static IEnumerable<McpTool> CreateMetadataTools(ILiteOrmMcpGateway gateway)
        {
            yield return new McpTool
            {
                Name = "liteorm_list_entities",
                Description = "List the LiteOrm entity catalog (entities/views marked with [Table]). Returns the entity short name (used as the 'entity' argument in other tools), table name, data source, column count, and primary key.",
                InputSchema = Schema(
                    ("keyword", Str("Case-insensitive filter by entity name, full name, or table name"), false),
                    ("dataSource", Str("Exact data source name filter"), false)),
                Handler = async (args, ct) => await gateway.ListEntitiesAsync(new EntityListRequest
                {
                    Keyword = args.GetString("keyword"),
                    DataSource = args.GetString("dataSource"),
                }, ct).ConfigureAwait(false),
            };

            yield return new McpTool
            {
                Name = "liteorm_describe_entity",
                Description = "Describe an entity's table schema: columns (property/column name, type, primary key, identity, computed, timestamp, nullable, length), insertable columns, updatable columns, primary key, and joined tables.",
                InputSchema = Schema(("entity", Str("Entity name (short name or full name); use liteorm_list_entities to discover entities"), true)),
                Handler = async (args, ct) => await gateway.DescribeEntityAsync(new EntitySchemaRequest
                {
                    Entity = args.RequireString("entity"),
                }, ct).ConfigureAwait(false),
            };

            yield return new McpTool
            {
                Name = "liteorm_list_services",
                Description = "List service interfaces marked with [Service] (matching LiteOrm.Remote remote service names). Returns service name, method count, and permission summary.",
                InputSchema = Schema(("keyword", Str("Case-insensitive filter by service name or full name"), false)),
                Handler = async (args, ct) => await gateway.ListServicesAsync(new ServiceListRequest
                {
                    Keyword = args.GetString("keyword"),
                }, ct).ConfigureAwait(false),
            };

            yield return new McpTool
            {
                Name = "liteorm_describe_service",
                Description = "Describe a service interface's methods and parameter metadata. Service names support generic forms (e.g. IEntityViewService<User>); method names follow [ServiceMethod] alias rules.",
                InputSchema = Schema(("service", Str("Service name (non-generic short name or generic name like IEntityViewService<User>)"), true)),
                Handler = async (args, ct) => await gateway.DescribeServiceAsync(new ServiceSchemaRequest
                {
                    Service = args.RequireString("service"),
                }, ct).ConfigureAwait(false),
            };

        }

        private static IEnumerable<McpTool> CreateExprTools(ILiteOrmMcpGateway gateway)
        {
            yield return new McpTool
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

        private static IEnumerable<McpTool> CreateDataTools(ILiteOrmMcpGateway gateway, bool enableWrite)
        {
            yield return new McpTool
            {
                Name = "liteorm_query",
                Description = "Query rows for an entity: filter is LogicExpr JSON; orderBy supports [{field, descending}] or \"Name:asc,Age:desc\"; supports skip/take paging, tableArgs sharding, and includeTotal. Returns camelCase JSON records.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("filter", JsonOrString("Filter condition (LogicExpr JSON object or JSON string)"), false),
                    ("orderBy", new JsonObject
                    {
                        ["description"] = "Array of sort items ({field, descending?}) or a string",
                        ["oneOf"] = new JsonArray
                        {
                            new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "object" } },
                            new JsonObject { ["type"] = "string" },
                        },
                    }, false),
                    ("skip", Int("Number of rows to skip, defaults to 0"), false),
                    ("take", Int("Maximum rows to return; defaults to and capped by server MaxRows"), false),
                    ("tableArgs", StrArray("Sharding table name arguments"), false),
                    ("includeTotal", Bool("Whether to also return the total count matching the filter"), false)),
                Handler = async (args, ct) => await gateway.QueryEntitiesAsync(new QueryRequest
                {
                    Entity = args.RequireString("entity"),
                    FilterJson = args.GetJsonString("filter"),
                    OrderBy = args.GetOrderBy("orderBy"),
                    Skip = args.GetInt("skip"),
                    Take = args.GetInt("take"),
                    TableArgs = args.GetStringArray("tableArgs"),
                    IncludeTotal = args.GetBool("includeTotal"),
                }, ct).ConfigureAwait(false),
            };

            yield return new McpTool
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
                    FilterJson = args.GetJsonString("filter"),
                    TableArgs = args.GetStringArray("tableArgs"),
                }, ct).ConfigureAwait(false),
            };

            yield return new McpTool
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

            yield return new McpTool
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

            yield return new McpTool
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

            yield return new McpTool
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
                    FilterJson = args.GetJsonString("filter"),
                    TableArgs = args.GetStringArray("tableArgs"),
                }, ct).ConfigureAwait(false),
            };

            yield return new McpTool
            {
                Name = "liteorm_update_where",
                Description = "Batch update rows matching an UpdateExpr JSON (requires write operations enabled on the server). Returns the affected row count.",
                InputSchema = Schema(
                    ("entity", Str("Entity name"), true),
                    ("updateExpr", JsonOrString("UpdateExpr JSON (including Sets and Where)"), true),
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
                if (isRequired) required.Add(name);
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
            var enumArray = new JsonArray();
            foreach (var value in values) enumArray.Add(value);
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
            ["oneOf"] = new JsonArray
            {
                new JsonObject { ["type"] = "object" },
                new JsonObject { ["type"] = "string" },
            },
        };

        private static JsonObject JsonValue(string description) => new()
        {
            ["description"] = description,
            ["oneOf"] = new JsonArray
            {
                new JsonObject { ["type"] = "string" },
                new JsonObject { ["type"] = "number" },
                new JsonObject { ["type"] = "integer" },
                new JsonObject { ["type"] = "boolean" },
                new JsonObject { ["type"] = "array" },
            },
        };

        #endregion
    }
}
