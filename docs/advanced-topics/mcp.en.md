# MCP Service

LiteOrm provides MCP services based on the official Model Context Protocol SDK (`ModelContextProtocol.Core` / `ModelContextProtocol.AspNetCore` `2.4.1`), exposing LiteOrm entity/service metadata, Expr validation, and Common data access to AI clients.

- **`LiteOrm.Mcp`**: contracts, tool/resource adapters, and options. It directly depends on `ModelContextProtocol.Core` and `LiteOrm.Common`, with no direct ASP.NET Core / Hosting dependencies (it only uses the DI abstractions transitively supplied by `ModelContextProtocol.Core` to create per-call scopes).
- **`LiteOrm.Remote.Server`**: full MCP host and in-process gateway implementation, referencing `LiteOrm.Mcp` and `ModelContextProtocol.AspNetCore`.
- **`LiteOrm.Cli`**: can run as a stdio MCP server (`liteorm-cli mcp serve --remote <uri>`) connecting to a remote server.
- For application scenarios, end-to-end examples, and unified authentication, see [Data Access for AI Assistants (MCP and CLI)](../typical-applications/mcp-ai-data-access.en.md).
- Architecture, host extension APIs, testing, and roadmap are covered in later sections of this document.

## 1. Quick Start

### 1.1 In-process ASP.NET Core (Streamable HTTP)

Suitable when the business service and MCP service are deployed in the same process:

```csharp
using LiteOrm;
using LiteOrm.Mcp;
using LiteOrm.Remote.Server;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddLiteOrm();
builder.Services.AddLiteOrmMcp(options =>
{
    options.Assemblies = new[] { typeof(MyEntity).Assembly };
    options.EntityTypes = new[] { typeof(MyEntity) };
    // Read-only by default (ToolFilter = null allows built-in read-only tools and custom tools);
    // configure explicitly when writes are needed, e.g. options.ToolFilter = name => name != "liteorm_delete";
    options.MaxRows = 200;
});

var app = builder.Build();
app.MapLiteOrmMcp("/mcp"); // SDK Streamable HTTP (stateless mode)
app.Run();
```

`AddLiteOrmMcp` registers the gateway, catalog, `LiteOrmMcpService`, and the standard SDK server (`AddMcpServer().WithHttpTransport(Stateless = true)`); `MapLiteOrmMcp` delegates to the SDK's `MapMcp`.

### 1.2 Remote Gateway Server + CLI stdio MCP

Suitable when the database is exposed only by a standalone server and the CLI/MCP process accesses it via HTTP:

```csharp
using LiteOrm;
using LiteOrm.Remote.Server;

builder.Services.AddLiteOrm();
builder.Services.AddRemoteServer();
builder.Services.AddLiteOrmMcpGateway(options =>
{
    options.Assemblies = new[] { typeof(MyEntity).Assembly };
    options.EntityTypes = new[] { typeof(MyEntity) };
    // Read-only by default; configure explicitly when writes are needed, e.g. options.ToolFilter = _ => true;
});

var app = builder.Build();
app.MapRemoteInvokeEndpoint(); // default: api/remote/invoke
app.Run();
```

On the client:

```bash
liteorm-cli mcp serve --remote http://localhost:5000
# To expose write tools:
liteorm-cli mcp serve --remote http://localhost:5000 --allow-write
```

### 1.3 Console In-process stdio

A host registered via `AddLiteOrmMcp` can also run directly over stdio (stdout carries only MCP JSON-RPC; logs go to stderr):

```csharp
var services = new ServiceCollection();
services.AddLogging(b => b.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace));
services.AddLiteOrm();
services.AddLiteOrmMcp(options =>
{
    options.Assemblies = new[] { typeof(MyEntity).Assembly };
    options.EntityTypes = new[] { typeof(MyEntity) };
});

using var provider = services.BuildServiceProvider();
await provider.RunStdioAsync();
```

## 2. MCP Client Configuration

### 2.1 stdio (CLI connecting to a remote server)

```json
{
  "mcpServers": {
    "liteorm": {
      "command": "liteorm-cli",
      "args": ["mcp", "serve", "--remote", "http://localhost:5000"]
    }
  }
}
```

To expose write tools, append `--allow-write` to `args`; the server must also allow the corresponding tools through `ToolFilter` (for example `ToolFilter = _ => true` or by tool name). The CLI has no separate `--allow-service-invoke` switch: `liteorm_service_invoke`, like write tools, is controlled by `--allow-write` and the server `ToolFilter`.

### 2.2 Streamable HTTP

After the in-process host maps `MapLiteOrmMcp` to `/mcp`, the client endpoint is `http://localhost:5000/mcp` (configuration field names vary across MCP clients; commonly `url` or `type: "streamable-http"`).

### 2.3 Protocol and Transport

- The protocol is implemented by the standard SDK, supporting the current `2026-07-28` specification and remaining compatible with legacy `initialize` handshakes (such as `2025-06-18`).
- Transports support stdio and Streamable HTTP (stateless by default); protocol version negotiation, header validation, parse errors, and HTTP status behavior follow the SDK implementation.
- In stdio mode, stdout carries only MCP JSON-RPC; startup logs and errors must go to stderr.

### 2.4 Authentication (HTTP MCP and Remote Gateway)

Authentication is an optional unified mechanism enabled through `RemoteAuthenticationOptions` and `app.UseRemoteAuthentication()`; when no validator delegates are configured, access stays anonymous.

```csharp
using LiteOrm.Common;
using LiteOrm.Remote.Server;
using System.Security.Claims;

builder.Services.AddRemoteServer(options =>
{
    options.Assemblies = new[] { typeof(ILiteOrmMcpGateway).Assembly };

    // API key validation: usable directly in a request header or via GrantType.ApiKey sign-in
    options.Authentication.ValidateApiKey = (apiKey, _) =>
        ValueTask.FromResult(apiKey == "alice-key"
            ? new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, "alice"),
                new Claim(ClaimTypes.Role, "LiteOrmUser"),
            }, "LiteOrm"))
            : null);

    // Username/password validation (query a user store/hash in production; API key sign-in reuses ValidateApiKey)
    options.Authentication.ValidateCredentials = (credentials, _) =>
        ValueTask.FromResult(credentials.GrantType == AuthGrantType.Password
            && credentials.Username == "alice"
            && credentials.Password == "demo-password"
                ? new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.Name, "alice"),
                    new Claim(ClaimTypes.Role, "LiteOrmUser"),
                }, "LiteOrm"))
                : null);

    // Optional: AllowAnonymous = true allows anonymous access while still populating HttpContext.User when credentials are present
    // options.Authentication.AllowAnonymous = true;
});

var app = builder.Build();
app.UseRemoteAuthentication(); // skips SignIn; validates API key / Authorization: Bearer and populates HttpContext.User
app.MapLiteOrmMcp("/mcp");
```

- Once enabled, requests other than `SignInPath` require valid credentials; failures return 401, and the `ClaimsPrincipal` is written to `HttpContext.User` for `IUserContext` and `[ServicePermission]`. Role authorization can use custom middleware or business-level `[ServicePermission(AllowRoles = "...")]`.
- Sign-in tickets are protected by ASP.NET Core Data Protection (self-contained claims and expiry; `TicketLifetime` defaults to 2 hours). For external JWT/OIDC, validate it in the host and populate `HttpContext.User` without configuring the built-in validators.
- HTTP MCP clients send an API key (`X-Api-Key`, configurable via `ApiKeyHeader`):

  ```json
  {
    "mcpServers": {
      "liteorm": {
        "type": "streamable-http",
        "url": "https://localhost:5001/mcp",
        "headers": { "X-Api-Key": "${LITEORM_API_KEY}" }
      }
    }
  }
  ```

  For sign-in tickets use `Authorization: Bearer <ticket>`. C# SDK clients pass these headers via `HttpClientTransportOptions.AdditionalHeaders`.
- Raw sign-in protocol: `POST api/remote/signin` with `RemoteCredentials` (`grantType` number: 0=Password with `username`/`password`, 1=ApiKey with `apiKey`); returns `{"Success":true,"Ticket":"..."}` or 401; subsequent requests send `Authorization: Bearer <Ticket>`. `LiteOrm.Remote`'s `StaticCredentialsResolver` and `LiteOrm.Cli`'s `--username/--password` and `--api-key-login` use this protocol.
- See [Remote Service](./remote-service.en.md) for complete server/client authentication configuration.

## 3. Tool Set

All tools are invoked through `ILiteOrmMcpGateway`; tool results return `content[0].text` (formatted JSON), `structuredContent` (object), and `isError`. On tool failure, `isError = true`, `content[0].text` is the error `message`, and `structuredContent` is a `McpToolError` object `{ errorCode, message, hint?, field? }`; `errorCode` values are `invalid_argument` (missing/wrong-type/unparseable arguments; `field` identifies the argument), `not_found`, `forbidden`, `tool_disabled` (`ToolFilter` rejection), `output_too_large` (output limit exceeded), `ambiguous` (ambiguous method), `operation_not_allowed`, and `internal_error`. Tool entry JSON arguments (`filter`, `expr`, `selectExpr`, `updateExpr`, `data`, `arguments`, etc.) accept JSON objects, arrays, or JSON strings, and are normalized to `JsonElement`.

### 3.1 Metadata (Read-only)

| Tool | Required Parameters | Optional Parameters | Returns |
|-|-|-|-|
| `liteorm_list_entities` | none | `keyword`, `dataSource` | `[Table]` entity summaries aggregated per base entity: `entityType`, corresponding `viewType`, `fullName`, table name, data source, column count, primary key property names; entities whose metadata could not be read are skipped and recorded in `skipped[]` (`entityType`/`reason`) |
| `liteorm_describe_entity` | `entity` | none | Entity table schema (preferring the corresponding `viewType`): `entityType`/`viewType`, description, column definitions (with descriptions), primary key, identity column, timestamp column, insertable/updatable columns, joined tables (with descriptions), table-level indexes |
| `liteorm_describe_entity_relations` | `entity` | none | Forward and reverse table relationships: `entityType`/`viewType`, source/target entities and key property mappings |
| `liteorm_list_services` | none | `keyword` | `[Service]` service interface summaries: name, description, method count, permission summary |
| `liteorm_describe_service` | `service` | none | Service interface description and method/parameter metadata (with descriptions); supports generic service names (e.g. `IEntityViewService<User>`) and `[ServiceMethod]` alias rules |

Key response fields:

- `liteorm_list_entities`: `entities[]` containing `entityType`, `viewType`, `fullName`, `description`, `displayName`, `tableName`, `dataSource`, `columnCount`, `primaryKeyColumns` (the redundant `name` and `typeName` fields are removed). A base entity and a view whose name ends with `View` (case-insensitive; prefix matches the base entity name) are aggregated into one row: `entityType` is the base entity short name (canonical name for writes and the `entity` argument); `viewType` is the corresponding view type short name (`null` when none exists, preferred by queries). `keyword` matches entity name, view name, full name, and table name; entities whose metadata could not be read are skipped, recorded in `skipped[]` (`entityType`/`reason`), and logged as a warning.
- `liteorm_describe_entity`: `entityType`, `viewType`, `fullName`, `description`, `displayName`, `tableName`, `dataSource`, `syncTable`, `columns[]` (`propertyName`/`columnName`/`propertyType`/`description`/`displayName`/`dbType`/`mode`, primary key/identity/computed/timestamp/index/unique/nullable/length/default, `hasExpression`, `hasConstantFilter`), `primaryKeyColumns`, `identityColumn`, `timestampColumn`, `insertableColumns`, `updatableColumns`, `joins[]` (with `description` and `displayName`), `indexes[]` (table-level indexes: `name`, `columns[]`, `isUnique`; `name` is `null` when default naming applies). When a corresponding `viewType` exists, column and join metadata are resolved from the `viewType` and `fullName` is the full name of the resolved schema type; the `entity` argument accepts both `entityType` and `viewType`.
- `liteorm_describe_entity_relations`: `entityType`, `viewType`, `forward[]`, `reverse[]`; each relation edge contains `sourceEntity`, `targetEntity`, and `keyPairs[]` (`sourcePropertyName`/`targetPropertyName`). `forward` returns relations declared on the entity; `reverse` returns relations referencing it.
- Query tools (`liteorm_query`, `liteorm_query_dynamic`, `liteorm_count`, `liteorm_get`) resolve an entity or view name and prefer the corresponding `viewType` (e.g. `TestUser` → `TestUserView`), falling back to `entityType` when no view exists.
- `liteorm_list_services`: `services[]` containing `name` (`[Service].Name` or type name), `fullName`, `description`, `displayName`, `methodCount`, `allowAnonymous`, `allowRoles`.
- `liteorm_describe_service`: `name`, `fullName`, `description`, `displayName`, `isGeneric`, `allowAnonymous`, `allowRoles`, `methods[]` (`name` is the `[ServiceMethod].MethodName` alias or method name, `declaredName`, `returnType`, `description`, `displayName`, `isAsync`, `parameters[]` with `description`/`displayName`/`hasOutArgument`/`isCancellationToken`).
- All `description` fields come from `System.ComponentModel.DescriptionAttribute` (on the entity class, property, service interface, method, or parameter); all `displayName` fields come from `System.ComponentModel.DisplayNameAttribute` (on supported targets such as entity classes, column properties, joined target entities, and methods); both are `null` when not declared.

Service method enumeration follows the same rules as `RemoteServiceDispatcher`: walk public methods of the interface and parent interfaces, exclude `[ServiceMethod(IsService = false)]`, and override the invocation name with `[ServiceMethod(MethodName = "...")]`.

### 3.2 Expr Validation

| Tool | Parameters | Returns |
|-|-|-|
| `liteorm_validate_expr` | `expr` (required; JSON object or JSON string), `entity?`, `mode?` (`query` default / `minimum` / `any`) | `valid`, `exprType`, `error?` |

`expr` uses the LiteOrm Expr serialization format directly:

```json
{"==": [{"#": "Name"}, {"@": "alice"}]}
```

The tool only deserializes and validates expression syntax/structure (plus optional entity existence) according to the mode; it does not generate or execute SQL and does not validate column names/property names—verify column names against `columns[].propertyName` from `liteorm_describe_entity`. Minimal Expr format examples are also available from the `liteorm://expr-format` resource.

### 3.3 Skills (Read-only)

Skills are online usage guides served by the MCP server. Clients can fetch them on demand through tools or resources so AI assistants can learn recommended workflows, Expr usage, and safety rules.

| Tool | Required Parameters | Optional Parameters | Returns |
|-|-|-|-|
| `liteorm_list_skills` | none | none | `skills[]`: `name`, `title`, `description`, `mimeType` |
| `liteorm_get_skill` | `name` | none | `name`, `title`, `description`, `mimeType`, `content` (skill text) |

The built-in basic skill `liteorm-basic` covers schema discovery, Expr validation, querying, and safe usage of write tools and service invocation. Its Markdown content can also be read directly from the `liteorm://skills/{name}` resource. Skills support custom extension (see [5.1 Custom Tools, Resources, and Skills](#51-custom-tools-resources-and-skills)).

### 3.4 Data Access

| Tool | Writes | Parameters | Returns |
|-|-|-|-|
| `liteorm_query` | No | `entity` (required), `filter?` (LogicExpr JSON), `orderBy?` (`[{field, descending?}]` or `"Age:desc,Name"`), `skip?`, `take?`, `tableArgs?`, `includeTotal?` | `items`, `count`, `total?`, `skip`, `take` |
| `liteorm_query_dynamic` | No | `entity` (required), `selectExpr` (complete QueryExpr JSON, required), `resultType?` (optional scalar result type: only whitelisted basic scalar types such as `string`/`int`/`DateTime`; omit, blank, or other values read rows as dictionaries), `tableArgs?`, `includeTotal?` | `items`, `count`, `total?`, `skip`, `take` |
| `liteorm_count` | No | `entity` (required), `filter?`, `tableArgs?` | `count` |
| `liteorm_get` | No | `entity` (required), `id` (scalar for single key or array for composite key, required), `tableArgs?` | `found`, `entity?` |
| `liteorm_insert` | **Yes** | `entity` (required), `data` (entity JSON object, required), `tableArgs?` | `success`, `entity` (including write-back identity key) |
| `liteorm_update` | **Yes** | `entity` (required), `data` (entity JSON including primary key, required), `tableArgs?` | `success` |
| `liteorm_delete` | **Yes** | `entity` (required), `id` or `filter` (at least one), `tableArgs?` | `success`, `affected` |
| `liteorm_update_where` | **Yes** | `entity` (required), `updateExpr` (UpdateExpr JSON, required), `tableArgs?` | `affected` |
| `liteorm_service_invoke` | **Yes** | `service` (required), `method` (required), `arguments?` (object keyed by parameter name, array in parameter order, or JSON string) | `result`, `outArguments?` |

Semantics:

- **Paging**: `skip` defaults to 0; `take` defaults to `MaxRows` (200) when omitted, and values above the cap are truncated; `liteorm_query_dynamic` is also bounded by `MaxRows` (when `selectExpr` has no `Section`, `Section(0, MaxRows)` is appended; when it has one, `skip` is not negative and `take` is capped).
- **Sharding**: `tableArgs` is passed through to the Common async interfaces `IEntityViewServiceAsync<T>.SearchAsync/CountAsync/SearchOneAsync/GetObjectAsync` and `IEntityServiceAsync.DeleteIDAsync/DeleteAllAsync/UpdateAllAsync`; `insert`/`update` only apply to entities implementing `IArged` (using their `TableArgs`).
- **Filter/sort**: the tool argument `filter` is parsed and validated into a strongly typed `LogicExpr` at the MCP boundary (only logic expressions are accepted; invalid JSON or non-logic expressions such as properties/constants return a clear error); `orderBy` field names are validated against entity/view properties—unknown fields return an error listing available fields—and valid `orderBy` items are converted into `OrderByItemExpr`; query expressions are composed as `Expr.From(type) → Where(filter) → OrderBy(...) → Section(skip, take)` and executed through `IEntityViewServiceAsync<T>.SearchAsync`.
- **Dynamic projection queries**: regular queries and dynamic queries are separated. `liteorm_query_dynamic` accepts a complete strongly typed `QueryExpr` (source, filter, ordering, paging, and selected columns) that must contain at least one `SelectItemExpr`; `$table`/source may be omitted, in which case the query type resolved from `entity` is used by default (preferring `viewType` when present). When `resultType` is omitted, blank, or not an internal basic scalar type, `SearchAsDictAsync` is called and rows are returned as dictionaries keyed by column name/alias; only when `resultType` matches the basic scalar whitelist (C# aliases such as `string`/`int`/`decimal`/`bool`/`long`, `System.*` simple names such as `Int32`/`DateTime`/`Guid`/`Decimal`, or CLR full names; case-insensitive, excluding `Stream`/`object`/`void`, etc.) is `SearchAsAsync<TResult>` called for scalar projection, which requires exactly one item in `QueryExpr.Selects` (otherwise a clear error is returned) and reads only column 0; custom DTOs, entity type names, and unknown types are not resolved as CLR types and fall back to dictionary mode instead. The total select item count (including `SetBranches` set operations) must not exceed `MaxSelectItems` (default 64); the serialized output of all data tools (`liteorm_query`, `liteorm_query_dynamic`, `liteorm_count`, `liteorm_get`) and all MCP resource reads (including custom resources) must not exceed `MaxOutputCharacters` (default 1,000,000), returning an `output_too_large` error instead of truncating. `MaxRows`, `MaxSelectItems`, and `MaxOutputCharacters` are validated to be positive at registration. `includeTotal` counts rows matching the `Where` expression inside `selectExpr`; the returned `skip` defaults to 0, and `take` is always the actual effective value (when `Section` is absent or no valid `Take` is provided it takes the `MaxRows` cap; when `Section` is present it is capped to `MaxRows`).
- **Tool filter (ToolFilter)**: `LiteOrmMcpOptions.ToolFilter` (`Func<string, bool>?`) defaults to `null`, which is read-only: it allows built-in read-only tools and user-registered custom tools, and denies the built-in write tools (`liteorm_insert`/`liteorm_update`/`liteorm_delete`/`liteorm_update_where`) and `liteorm_service_invoke`; those tools do not appear in `tools/list` and the corresponding gateway methods throw `McpToolException` (`errorCode = tool_disabled`). When `ToolFilter` is configured, each tool name is checked by the delegate; tool exposure and **all** gateway methods (metadata/data reads, writes, and service invocation, such as `liteorm_list_entities`, `liteorm_query`, `liteorm_count`, `liteorm_get`) share the same guard. `ToolFilter` performs static tool-name filtering only and does not provide per-request user/role authorization. The CLI retains `--allow-write` as local explicit confirmation (equivalent to setting `ToolFilter = _ => true` in the local stdio host); there is no separate `--allow-service-invoke` switch.
- **Custom service method invocation**: `liteorm_service_invoke` locates a `[Service]` interface via `service` (supporting non-generic short/full names, `[Service].Name`, and generic service names such as `IEntityViewService<User>`), resolves the method via `method` (`methods[].name` from `liteorm_describe_service`; generic methods use `Name<Type,...>`) using the same rules as `RemoteServiceDispatcher`, and resolves the service implementation in an isolated DI scope (the implementation must be registered). `arguments` accepts an object keyed by parameter name (case-insensitive) or an array in declaration order; `CancellationToken` parameters are injected by the server and must be omitted; omitted optional parameters use their defaults. Unknown arguments, missing required arguments, overload ambiguity, and deserialization failures return clear errors. Synchronous methods and `Task`/`Task<T>`/`ValueTask`/`ValueTask<T>` returns are supported; the return value is serialized as `result` (`null` for `void`/`Task`), and `[ArgumentOut]` parameter outputs are returned as `outArguments[]` (`name`, `value`). `[ServicePermission]` is enforced before invocation (fail-closed): `AllowAnonymous=true` allows access; when `[ServicePermission]` is declared and not `AllowAnonymous`, a missing or scope-unavailable `IUserContext` rejects the call; otherwise `UserPrincipal.Identity.IsAuthenticated` must be true and, when `AllowRoles` is declared, one of the roles must match. `IUserContext` is defined in `LiteOrm.Common` (namespace `LiteOrm.Service`), and the gateway resolves it directly in the same DI scope used for service invocation, sharing the scoped lifetime with the target service. The MCP gateway performs this check directly without requiring AOP proxies.
- **Delete protection**: `delete` is rejected when neither `id` nor `filter` is provided, preventing full-table deletion; `update_where` requires a complete `UpdateExpr`, whose `$table` may be omitted; updates always force the base entity resolved from `entity` as the target table.
- **Entity JSON**: uses `JsonSerializerDefaults.Web` by default (camelCase output, case-insensitive input) matching entity property names; `liteorm_get` deserializes key values using the primary key properties' CLR types, and composite keys are passed as an array in primary key column order.
- **Error results**: argument/business errors are returned as tool results with `isError = true`, where `content[0].text` is `message` and `structuredContent` is a `McpToolError` object (`{ errorCode, message, hint?, field? }`; `errorCode` values are `invalid_argument` (with `field` identifying the argument), `not_found`, `forbidden`, `tool_disabled`, `output_too_large`, `ambiguous`, `operation_not_allowed`, `internal_error`); protocol-level errors such as unknown tools follow SDK JSON-RPC error semantics.

### 3.5 Tool Call Example (Read-only Query Flow)

Using the MCP C# SDK to discover entities, inspect schema, validate Expr, and query:

```csharp
var transport = new HttpClientTransport(new HttpClientTransportOptions
{
    Endpoint = new Uri("http://localhost:5000/mcp"),
    TransportMode = HttpTransportMode.StreamableHttp,
    // Attach headers when authentication is enabled:
    // AdditionalHeaders = new Dictionary<string, string> { ["X-Api-Key"] = apiKey },
}, NullLoggerFactory.Instance);
await using var client = await McpClient.CreateAsync(transport);

var entities = await client.CallToolAsync(new CallToolRequestParams
{
    Name = "liteorm_list_entities",
    Arguments = new Dictionary<string, JsonElement>
    {
        ["keyword"] = JsonSerializer.SerializeToElement("Order"),
    },
});

var schema = await client.CallToolAsync(new CallToolRequestParams
{
    Name = "liteorm_describe_entity",
    Arguments = new Dictionary<string, JsonElement>
    {
        ["entity"] = JsonSerializer.SerializeToElement("Order"),
    },
});

var filterJson = """{">=":[{"#":"Age"},{"@":18}]}""";
var validation = await client.CallToolAsync(new CallToolRequestParams
{
    Name = "liteorm_validate_expr",
    Arguments = new Dictionary<string, JsonElement>
    {
        ["entity"] = JsonSerializer.SerializeToElement("User"),
        ["expr"] = JsonSerializer.SerializeToElement(filterJson),
    },
});

var query = await client.CallToolAsync(new CallToolRequestParams
{
    Name = "liteorm_query",
    Arguments = new Dictionary<string, JsonElement>
    {
        ["entity"] = JsonSerializer.SerializeToElement("User"),
        ["filter"] = JsonSerializer.SerializeToElement(filterJson),
        ["orderBy"] = JsonSerializer.SerializeToElement("Age:desc"),
        ["take"] = JsonSerializer.SerializeToElement(10),
        ["includeTotal"] = JsonSerializer.SerializeToElement(true),
    },
});
```

Business errors return tool results with `isError = true`, the text `message`, and `structuredContent.errorCode`/`hint`; adjust arguments based on the error code and hint and retry.

Custom service invocation example (requires the server `ToolFilter` to allow `liteorm_service_invoke` and discovery through `liteorm_describe_service`):

```csharp
// Named arguments (an array in declaration order is also accepted)
var invocation = await client.CallToolAsync(new CallToolRequestParams
{
    Name = "liteorm_service_invoke",
    Arguments = new Dictionary<string, JsonElement>
    {
        ["service"] = JsonSerializer.SerializeToElement("OrderService"),
        ["method"] = JsonSerializer.SerializeToElement("cancelOrder"),
        ["arguments"] = JsonSerializer.SerializeToElement(new { orderId = 123, reason = "Out of stock" }),
    },
});
```

The response shape is `{"result": <method return value>, "outArguments": [{"name": "...", "value": ...}]}`; `result` is `null` for `void`/`Task` methods, and `outArguments` is present only when `[ArgumentOut]` parameters produce non-null outputs. `arguments` may be passed directly as an object/array or a JSON string; the tool entry normalizes it to `JsonElement`.

## 4. Resources

| URI | Content |
|-|-|
| `liteorm://entities` | Entity catalog summary (same as `liteorm_list_entities`) |
| `liteorm://entities/{entity}` | Entity schema (same as `liteorm_describe_entity`) |
| `liteorm://relations/{entity}` | Entity forward/reverse relationships (same as `liteorm_describe_entity_relations`) |
| `liteorm://services` | Service catalog summary (same as `liteorm_list_services`) |
| `liteorm://services/{service}` | Service schema (same as `liteorm_describe_service`) |
| `liteorm://skills` | Skill catalog summary (same as `liteorm_list_skills`, `application/json`) |
| `liteorm://skills/{name}` | Text content of the specified skill (same as `content` from `liteorm_get_skill`, `text/markdown`) |
| `liteorm://expr-format` | Minimal Expr JSON format description and examples (`text/plain`, with minimal examples for properties/variables/logic/functions/`$query`/`$update`, etc.) |

Built-in resources total 8: `resources/list` returns 4 exact resources (`entities`, `services`, `skills`, `expr-format`) and `resources/templates/list` returns 4 templates (`entities/{entity}`, `relations/{entity}`, `services/{service}`, `skills/{name}`). `resources/read` returns text (`contents[0].text`); `expr-format` is `text/plain`, `skills/{name}` is `text/markdown`, and the others are `application/json`. Resource read failures (such as a missing entity or skill) return a `-32602` parameter error; reads exceeding `MaxOutputCharacters` return an `output_too_large` protocol error (with `MaxOutputCharacters` in the message) without truncating. Custom resources can be registered via `LiteOrmMcpOptions.Resources` / `AddResource`; a same-named URI/template overrides the built-in resource. Resource list/template exposure is not filtered by `ToolFilter`, but built-in resources call gateway read methods, so reads remain subject to the corresponding tool-name filter (for example, disabling `liteorm_list_entities` makes reading `liteorm://entities` return a `tool_disabled` error).

## 5. Options

Main `LiteOrmMcpOptions` settings:

| Option | Default | Description |
|-|-|-|
| `ServerName` | `liteorm-mcp` | MCP `serverInfo.name` |
| `ServerVersion` | Assembly version (e.g. `8.3.0`) | MCP `serverInfo.version` |
| `Instructions` | Built-in concise guidance | `initialize.instructions` returned to clients; can be overridden or set to `null` to disable |
| `Assemblies` | Caller assemblies | Assemblies scanned for `[Table]` / `[Service]` |
| `EntityTypes` | none | Explicit entity types to avoid full assembly scanning |
| `EntityFilter` | none | `Func<Type, bool>` entity filter; only types returning `true` are exposed; applies to assembly scanning, `EntityTypes`, and name resolution (including `UseGlobalType` global fallback results) |
| `ServiceFilter` | none | `Func<Type, bool>` service interface filter (generic interfaces are passed as their generic type definition); only types returning `true` are exposed and resolvable (including `UseGlobalType` global fallback results) |
| `MethodFilter` | none | `Func<MethodInfo, bool>` service method filter, applied after the `[ServiceMethod(IsService = false)]` exclusion rule |
| `UseGlobalType` | `false` | Whether directory name resolution (entities, services, generic method type arguments) falls back to global `TypeResolverHelper.FindType` / `Type.GetType` when not found in the catalog; off by default (catalog-only whitelist); fallback results remain subject to `EntityFilter` / `ServiceFilter` |
| `ToolFilter` | `null` | `Func<string, bool>?` tool filter: decides by tool name whether a tool is exposed and callable; `null` is read-only (allows built-in read-only tools and custom tools, denies built-in write tools and `liteorm_service_invoke`); tool exposure and all gateway method guards (reads, writes, and service invocation) share this filter; static filtering only, no per-request authorization |
| `Tools` | empty | Custom MCP tool definitions (`LiteOrmMcpToolDefinition`); add via `AddTool`; same-named tools override built-in tools |
| `Resources` | empty | Custom MCP resource definitions (`LiteOrmMcpResourceDefinition`); add via `AddResource`; same-named resources override built-in resources |
| `Skills` | empty | Custom MCP skill definitions (`LiteOrmMcpSkillDefinition`); add via `AddSkill`; same-named skills override built-in skills |
| `Interceptors` | empty | Custom MCP interceptor collection (`ILiteOrmMcpInterceptor`); add via `AddInterceptor`; intercepts list, tool call, and resource read requests in registration order; interceptors can also be registered in DI and resolved per call scope |
| `MaxRows` | `200` | Maximum rows returned per query; also caps `liteorm_query_dynamic`; must be a positive integer, validated at registration |
| `MaxSelectItems` | `64` | Maximum number of select items allowed in a dynamic query `QueryExpr` (including `SetBranches`); must be a positive integer, validated at registration |
| `MaxOutputCharacters` | `1000000` | Maximum serialized character count for all data tools (`liteorm_query` / `liteorm_query_dynamic` / `liteorm_count` / `liteorm_get`) and resource reads; exceeding returns `output_too_large` without truncating; must be a positive integer, validated at registration |
| `JsonSerializerOptions` | Web/camelCase + `LiteOrmMcpJsonContext` | Entity/result JSON options; the default also keeps the JIT reflection resolver to support arbitrary entity types |

For NativeAOT scenarios with custom `JsonSerializerOptions`, provide a custom `TypeInfoResolver` / source-generated context; the default options are bound to `LiteOrmMcpJsonContext` and do not rely on reflection serialization under AOT.

Filtering is useful when you do not want to add extra markers to entities/services, or need to control exposure per deployment environment:

```csharp
builder.Services.AddLiteOrmMcp(options =>
{
    options.Assemblies = new[] { typeof(Order).Assembly };
    options.EntityFilter = type => type == typeof(Order) || type == typeof(OrderNote);
    options.ServiceFilter = type => type.Namespace == "Support.Services";
    options.MethodFilter = method => method.Name is "GetOrder" or "ListOrders";
});
```

Entities, services, or methods rejected by the filters are absent from `liteorm_list_*` / `liteorm_describe_*` and cannot be accessed through data tools. When a filter is `null`, no filtering is applied, preserving the default behavior.

Directory name resolution is restricted to the catalog whitelist by default: when an entity, service, or generic method type argument is not found in the catalog (`Assemblies`, `EntityTypes`, and the default scan scope), resolution fails with `not_found` and does not resolve other loaded types through global type lookup. To remain compatible with loaded types that were historically not listed in the catalog, a controlled deployment may enable `UseGlobalType = true` (fallback results are still subject to `EntityFilter` / `ServiceFilter`); adding the required types to `Assemblies` / `EntityTypes` is preferred.

`ToolFilter` controls tool exposure and invocation scope:

```csharp
builder.Services.AddLiteOrmMcp(options =>
{
    options.Assemblies = new[] { typeof(Order).Assembly };
    // Keep read-only tools plus insert; deny other built-in write tools and liteorm_service_invoke
    options.ToolFilter = name => name is not ("liteorm_update" or "liteorm_delete" or "liteorm_update_where" or "liteorm_service_invoke");
});
```

- `ToolFilter = null` (default) is read-only: built-in read-only tools and custom tools are allowed, while built-in write tools and `liteorm_service_invoke` are denied; `ToolFilter` performs static tool-name filtering only and does not provide per-request authorization.
- Tool exposure and all gateway method guards (metadata/query/count/get reads, writes, and service invocation) share the same filter; rejected tools do not appear in `tools/list`, and calling the corresponding gateway method directly throws `McpToolException` (`errorCode = tool_disabled`). In default read-only mode all read tools remain callable.
- The CLI's `--allow-write` is equivalent to setting `ToolFilter = _ => true` in the local stdio host; there is no separate `--allow-service-invoke`.

### 5.1 Custom Tools, Resources, and Skills

Custom tools, resources, and skills can be registered via `LiteOrmMcpOptions.Tools` / `Resources` / `Skills` (or `AddTool` / `AddResource` / `AddSkill`); same-named definitions override built-in definitions. Custom tools are allowed by default when `ToolFilter = null` (and are still subject to `ToolFilter` once configured). Handlers can resolve host DI services through `LiteOrmMcpToolContext.Services` / `LiteOrmMcpResourceContext.Services` / `LiteOrmMcpSkillContext.Services` (host services are passed by `AddLiteOrmMcp` or `RunStdioAsync`); each tool call/resource read/skill read creates an independent async DI scope, and `Services` is the service provider for that scope (valid only during handler execution), so scoped services can be resolved safely and are disposed automatically afterwards:

```csharp
using System.Text.Json.Nodes;

builder.Services.AddLiteOrmMcp(options =>
{
    options.Assemblies = new[] { typeof(Order).Assembly };
    options.AddTool(new LiteOrmMcpToolDefinition
    {
        Name = "order_summary",
        Description = "Return an order summary from a business service",
        InputSchema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["orderNo"] = new JsonObject { ["type"] = "string" },
            },
            ["required"] = new JsonArray("orderNo"),
        },
        Handler = async (ctx, ct) =>
        {
            var orders = ctx.Services!.GetRequiredService<IOrderService>();
            return await orders.GetSummaryAsync(ctx.Arguments.RequireString("orderNo"), ct);
        },
    });
    options.AddResource(new LiteOrmMcpResourceDefinition
    {
        Uri = "order://summary/{orderNo}",
        Name = "order-summary",
        MimeType = "application/json",
        Handler = async (ctx, ct) =>
        {
            var orders = ctx.Services!.GetRequiredService<IOrderService>();
            return await orders.GetSummaryAsync(ctx.Variables["orderNo"], ct);
        },
    });
    options.AddSkill(new LiteOrmMcpSkillDefinition
    {
        Name = "order-guide",
        Title = "Order Guide",
        Description = "Order data conventions for AI assistants",
        Content = "# Order Guide\nUse liteorm_list_entities to find the Order entity before querying.",
    });
});
```

- `LiteOrmMcpToolDefinition`: `Name`, `Description`, `InputSchema` (`JsonObject`), `Handler`.
- `LiteOrmMcpResourceDefinition`: `Uri` (supports `{var}` template variables), `Name`, `Title`, `Description`, `MimeType`, `Handler`.
- `LiteOrmMcpSkillDefinition`: `Name`, `Title`, `Description`, `Content`, `MimeType` (default `text/markdown`), `Handler` (optional dynamic content delegate returning skill text); `LiteOrmMcpSkillContext`: `Name`, `Services` (scoped provider for the current read).
- `LiteOrmMcpToolContext`: `Arguments`, `Services` (`IServiceProvider?`, scoped provider for the current call), `CancellationToken`; `LiteOrmMcpResourceContext`: `Uri`, `Variables`, `Services` (scoped provider for the current read). The scope is disposed after the handler returns; do not leak `Services` or scoped instances outside the handler invocation.
- Handlers may return a JSON-serializable object, `JsonNode`, `JsonElement`, or text; `ILiteOrmMcpGateway` can still be replaced or wrapped in DI (e.g. for telemetry/policy).

### 5.2 Interceptors

`ILiteOrmMcpInterceptor` instances can be registered via `LiteOrmMcpOptions.Interceptors` (or `AddInterceptor`) to intercept `tools/list`, `tools/call`, `resources/list`, `resources/templates/list`, and `resources/read` in middleware style for authorization, auditing, argument rewriting, result caching/trimming, or short-circuiting. Interceptors can also be registered in DI (e.g. `services.AddScoped<ILiteOrmMcpInterceptor, MyInterceptor>()`); they are resolved from the per-call scope and run after `Options.Interceptors`:

```csharp
using System.Text.Json;

options.AddInterceptor(new LiteOrmMcpInterceptor
{
    OnCallTool = async (context, next) =>
    {
        if (context.ToolName == "liteorm_delete")
            throw new McpToolException("forbidden", "Delete is disabled by policy.");
        if (context.ToolName == "liteorm_list_entities")
            context.Arguments.Set("keyword", JsonSerializer.SerializeToElement("Order"));
        return await next();
    },
    OnListTools = async (context, next) =>
    {
        var result = await next();
        result.Tools = result.Tools?.Where(t => t.Name != "some_tool").ToList();
        return result;
    },
});
```

- Interceptors run from outermost to innermost in registration order: `Options.Interceptors` first, then DI interceptors; call `next()` to continue to subsequent interceptors and the built-in handler, or omit `next()` to short-circuit the request.
- The tool interceptor context `LiteOrmMcpToolInterceptorContext` provides `ToolName`, `Arguments` (use `Set` / `Remove` to rewrite arguments for subsequent interceptors and the handler), `Services` (service provider of the current per-call DI scope), and `CancellationToken`; exceptions thrown by interceptors such as `McpToolException` are mapped to structured `McpToolError` results by the existing rules.
- The resource interceptor context `LiteOrmMcpResourceInterceptorContext` provides `Uri`, `Variables`, `MimeType`, `Services`, and `CancellationToken`; interceptors can replace result content or short-circuit the read. Results returned by interceptors, including short-circuited `ReadResourceResult`, remain subject to `MaxOutputCharacters`.
- The list interceptor context `LiteOrmMcpListInterceptorContext` provides `Kind` (`Tools` / `Resources` / `ResourceTemplates`), `Services`, and `CancellationToken` to filter or rewrite returned lists.
- Interceptors only apply to the MCP protocol handlers; direct calls to `ILiteOrmMcpGateway` or the remote gateway `RemoteInvokeEndpoint` bypass them (wrap the gateway in DI for equivalent policies).
- `LiteOrmMcpInterceptor` is a delegate-based wrapper; configure only the callbacks you need among `OnListTools` / `OnCallTool` / `OnListResources` / `OnListResourceTemplates` / `OnReadResource`.

## 6. Security Recommendations and Troubleshooting

### 6.1 Troubleshooting

| Symptom | Possible Cause | Resolution |
|-|-|-|
| HTTP 401 | Missing/invalid API key or Bearer ticket; wrong username/password; authentication enabled but client is anonymous | Check `X-Api-Key`, `Authorization: Bearer <ticket>`, or sign-in credentials; verify server `ApiKeyHeader` / `SignInPath` / `Validate*` delegates |
| HTTP 403 | Authenticated but missing role or denied by policy | Configure roles in the `ClaimsPrincipal` returned by `ValidateApiKey` / `ValidateCredentials`, or authorize in host middleware |
| Tool call returns `isError = true` with `errorCode = forbidden` or insufficient permission | `[ServicePermission]` is declared and not `AllowAnonymous`; `IUserContext` is not registered or unavailable in scope (fail-closed rejection); principal is unauthenticated; or roles do not match | Confirm the host registers `IUserContext` (e.g. `HttpUserContext`) and it is available in the current scope, `ClaimsPrincipal.Identity.IsAuthenticated` is true, and roles match; `liteorm_service_invoke` and the Remote dispatcher both enforce the shared `ServiceAuthorization` rules directly (no AOP proxy required) |
| Tool missing from `tools/list` or direct gateway call reports `tool_disabled` | `ToolFilter` does not allow the tool (default `null` is read-only: read tools allowed, write tools and `liteorm_service_invoke` denied) | Configure server `ToolFilter` (e.g. `ToolFilter = name => true` or allow by tool name); `ToolFilter` guards all read/write/service-invocation gateway methods; append `--allow-write` to CLI (controls local stdio tool exposure only, not authentication); rejected tools do not appear in `tools/list` |
| `liteorm_service_invoke` reports unregistered service / missing method / argument errors | Service implementation is not registered in DI, method or argument names do not match `liteorm_describe_service`, `CancellationToken` was passed, or generic type arguments are missing | Register the `[Service]` implementation (`AddLiteOrm()` auto-registration or manual `AddScoped`/`AddSingleton`); verify `methods[].name` and parameter names from metadata; use `Name<Type,...>` for generic methods |
| Entity / service / method missing from catalog or reports `not_found` | Excluded by a filter delegate or declaration rule, entity metadata could not be read and was skipped, or the type is not listed in the catalog (name resolution is catalog-only by default) | Check `LiteOrmMcpOptions.EntityFilter` / `ServiceFilter` / `MethodFilter`; confirm the service method is not excluded by `[ServiceMethod(IsService = false)]`; verify `Assemblies` / `EntityTypes` include the type (a controlled deployment may set `UseGlobalType = true`); for entities check `skipped[]` in `liteorm_list_entities` and server warning logs |
| Registration/startup reports `MaxRows` / `MaxSelectItems` / `MaxOutputCharacters` must be positive | The option is set to 0 or a negative value | Set all three limits to positive integers; the server validates options at registration |
| `liteorm_query` reports an unknown `orderBy` field | The `orderBy` field does not match an entity/view property name | Correct it using the available fields listed in the error (or `columns[].propertyName` from `liteorm_describe_entity`) |
| `liteorm_validate_expr` returns `valid = true` but the query still reports a field error | The tool validates expression syntax/structure only, not column names | Verify `columns[].propertyName` via `liteorm_describe_entity`, or read `liteorm://expr-format` to confirm the format |
| `liteorm_query_dynamic` still returns dictionary rows after specifying `resultType` | `resultType` is not in the basic scalar whitelist (e.g. custom DTO, entity type name, unknown type); only internal basic scalar types are supported and all other values fall back to dictionary mode | Use basic type aliases or `System.*` names such as `string`/`int`/`decimal`/`DateTime` for scalar projection (with exactly one `Selects` item); omit `resultType` to read multi-column or custom structures as dictionaries |
| `liteorm_query_dynamic` reports select item limit exceeded | Too many projected columns, exceeding `MaxSelectItems` | Reduce projected columns; adjust `MaxSelectItems` if appropriate (must be positive) |
| Data tool or resource read reports `output_too_large` | Serialized result exceeds `MaxOutputCharacters` (covers all data tools and resource reads) | Lower `MaxRows`, reduce query columns/rows, or shrink custom resource output; adjust `MaxOutputCharacters` if appropriate (must be positive) |
| Sign-in endpoint returns 400 | Authentication is not enabled (both `ValidateApiKey` and `ValidateCredentials` are unset) | Configure `options.Authentication.ValidateApiKey` / `ValidateCredentials` in `AddRemoteServer` |
| Authentication enabled but requests pass anonymously | `app.UseRemoteAuthentication()` was not called, or clients send no credentials and `AllowAnonymous = true` | Call `app.UseRemoteAuthentication()` before mapping endpoints; verify `AllowAnonymous` |
| `LiteOrm.Remote` still gets 401 after sign-in | Server ticket expired, or client overrode `TicketHeaderName/TicketFormat` | Sign in again; defaults should be `Authorization` + `Bearer {0}` |

### 6.2 Security Recommendations and Risk Controls

| Risk | Control |
|-|-|
| Accidental data modification | `ToolFilter` defaults to `null` (read-only): built-in write tools and `liteorm_service_invoke` are hidden and gateway methods reject calls; CLI additionally requires `--allow-write`; custom service invocation is subject to both `ToolFilter` and fail-closed `[ServicePermission]`; writes and service invocations emit audit logs through the optional `ILoggerFactory` |
| Full-table deletion | `delete` requires `id` or `filter`; `update_where` requires a complete `UpdateExpr` |
| SQL injection | No raw SQL execution or SQL preview; data access uses parameterized Expr through Common service interfaces |
| Oversized results | `MaxRows` caps rows returned per query; `MaxSelectItems` caps dynamic projection items; `MaxOutputCharacters` covers all data tools and resource reads, returning `output_too_large` without truncating |
| Catalog-outside type resolution and exposure | Name resolution is catalog-only by default (`Assemblies` / `EntityTypes` plus filters); `UseGlobalType` is off by default, and when enabled global `TypeResolverHelper` fallback remains subject to `EntityFilter` / `ServiceFilter` constraints |
| Arbitrary type resolution and instantiation | `resultType` only supports the internal basic scalar whitelist and never resolves custom types/entities/DTOs; all other values fall back to `SearchAsDict` dictionary mode without triggering arbitrary type construction or property mapping |
| Remote invocation authentication | Gateway interface is marked `[ServicePermission(false)]`; `[ServicePermission]` checks are fail-closed (calls are rejected when `IUserContext` is unregistered or unavailable in scope); servers can combine `IRemoteInvocationInterceptor`, `IUserContext`, HTTPS, and unified authentication |
| Local stdio | Relies on OS process boundaries/file permissions; do not pass long-lived credentials in plain text in child process arguments |
| HTTP endpoint | Uses SDK `MapMcp` stateless mode; expose `/mcp` only on trusted networks or behind gateway authentication, with SDK auth filters and HTTPS |

- Keep `ToolFilter = null` (read-only) by default in production; when writes are needed, explicitly allow only the required tools through `ToolFilter`, enable writes only in controlled environments with explicit approval, and restrict database account permissions accordingly.
- Custom service permissions are fail-closed: when `[ServicePermission]` is declared and not `AllowAnonymous`, `IUserContext` must be registered with an authenticated principal satisfying role requirements, otherwise the call is rejected.
- Write operations (`insert`/`update`/`delete`/`update_where`) and `liteorm_service_invoke` emit audit logs through the optional `ILoggerFactory` (tool name, target, result/elapsed time); enable logging and collect it into an audit system in production.
- Optional unified authentication: configure `options.Authentication.ValidateApiKey` / `ValidateCredentials` in `AddRemoteServer` and call `app.UseRemoteAuthentication()`; it supports API keys (`X-Api-Key` by default, either sent directly or exchanged for a ticket) and username/password (`api/remote/signin` returns a Bearer ticket). `LiteOrm.Remote`, `LiteOrm.Cli`, and MCP clients share the same protocol and headers. See [Data Access for AI Assistants (MCP and CLI)](../typical-applications/mcp-ai-data-access.en.md).

## 7. NativeAOT and Trimming

- `LiteOrm.Mcp` enables `IsAotCompatible=true`; contract DTOs and tool/resource results use `LiteOrmMcpJsonContext` source-generated serialization.
- For custom `LiteOrmMcpOptions.JsonSerializerOptions` under AOT, provide a custom `TypeInfoResolver`/source-generated context.
- `LiteOrm.Remote.Server` still relies on runtime reflection for entity/service scanning, service method enumeration, and gateway reflection calls, so the server is currently deployed with JIT; when trimming is required, explicitly provide `Assemblies` / `EntityTypes` and preserve the related metadata, or use the CLI as an AOT client against a JIT server.
- On the client side, `LiteOrm.Cli` is a multi-target `net10.0` / `net11.0` executable that does not depend on `LiteOrm.Remote`/Castle/DI and supports NativeAOT publishing:
  ```bash
  dotnet publish LiteOrm.Cli/LiteOrm.Cli.csproj -c Release -r win-x64 -f net10.0 --self-contained
  ```
  See [CLI Guide](./cli.en.md).

## 8. Architecture and Protocol Implementation

```text
                 ┌──────────────────────────────┐
                 │  AI Client / MCP Host / CLI  │
                 └──────────────┬───────────────┘
                                │
       ┌────────────────────────┼─────────────────────────────┐
       │ MCP stdio (JSON-RPC)   │ MCP Streamable HTTP         │  liteorm-cli commands
       ▼                        ▼                             ▼
 StdioServerTransport     MapMcp (ModelContextProtocol.AspNetCore)   RemoteLiteOrmMcpGateway
       │                        │                             │ built-in lightweight HttpClient + source-gen JSON
       └──────────┬─────────────┘                             ▼
                  ▼                                   POST api/remote/invoke
        ModelContextProtocol SDK                       RemoteInvocationRequest JSON
        (LiteOrmMcpServerBuilder: tools / resources)         │
                  │                                          ▼
                  ▼                                 RemoteServiceDispatcher
        ILiteOrmMcpGateway  ◄───────────────────────  (LiteOrm.Remote.Server)
                  │
        ┌─────────┴──────────────────────────┐
        │ In-process: LiteOrmMcpService       │ Remote server: same LiteOrmMcpService
        └─────────┬──────────────────────────┘  (LiteOrm.Remote.Server)
                  │ creates IServiceScope
        ┌─────────┼────────────────────────────┐
        ▼         ▼                            ▼
 TableInfoProvider       ExprValidator      IEntityViewServiceAsync<T> / IEntityServiceAsync<T>
 (entity/service catalog) (expression validation) (Common interfaces / session / sharding / database)
```

Two deployment chains:

- **In-process**: `AddLiteOrm()` + `AddLiteOrmMcp(options)` + `MapLiteOrmMcp("/mcp")` (HTTP), or `serviceProvider.RunStdioAsync()` in a console host.
- **Remote gateway**: server uses `AddLiteOrm()` + `AddRemoteServer()` + `AddLiteOrmMcpGateway(options)`; the client (`RemoteLiteOrmMcpGateway` in `LiteOrm.Cli`) uses a built-in `HttpClient` speaking the `RemoteInvocationRequest` JSON protocol to `ILiteOrmMcpGateway`, without going through the `LiteOrm.Remote` transport. `liteorm-cli mcp serve --remote <uri>` is the stdio MCP server in this mode.

The protocol layer is provided by the official Model Context Protocol SDK (`ModelContextProtocol.Core` / `ModelContextProtocol.AspNetCore` `2.4.1`); `LiteOrm.Mcp` contains no custom JSON-RPC implementation. `LiteOrmMcpServerBuilder` registers LiteOrm tool/resource handlers into `McpServerOptions.Handlers`:

| Capability | Implementation | Notes |
|-|-|-|
| Protocol version negotiation | SDK `initialize` | Implements `2026-07-28` and remains compatible with legacy `initialize` handshakes (e.g. `2025-06-18`) |
| Server info | `serverInfo` / `instructions` | Mapped from `LiteOrmMcpOptions.ServerName` / `ServerVersion` / `Instructions` to SDK `McpServerOptions`; `Instructions` provides concise guidance by default and can be overridden or set to `null` to disable |
| Capabilities | SDK `capabilities.tools`, `capabilities.resources` | Generated by the SDK based on registered tool/resource handlers |
| Tools | `tools/list`, `tools/call` | 17 built-in tools merged with custom tools (same-name override), filtered by `ToolFilter`; hand-authored JSON Schemas preserved; results return `content[0].text` (formatted JSON), `structuredContent` (object), and `isError`; error payload is `McpToolError { errorCode, message, hint?, field? }` |
| Resources | `resources/list`, `resources/templates/list`, `resources/read` | 8 built-in resources (4 exact + 4 templates) merged with custom resources (same-name override): `liteorm://entities`, `liteorm://services`, `liteorm://skills`, `liteorm://expr-format` plus `liteorm://entities/{entity}`, `liteorm://relations/{entity}`, `liteorm://services/{service}`, `liteorm://skills/{name}` |
| Interceptors | `ILiteOrmMcpInterceptor` | Middleware pipeline wrapping list, tool call, and resource read handlers with ordered execution, argument/result rewriting, and short-circuiting; DI interceptors are resolved per call scope |
| Protocol errors | SDK `McpProtocolException` | Unknown tools and similar argument errors follow SDK JSON-RPC errors; tool business errors still return `result.isError=true` |

Dual transport semantics:

- **stdio** (SDK `StdioServerTransport`): local child-process mode; stdout carries only MCP JSON-RPC, while startup logs and errors go to stderr.
- **Streamable HTTP** (`MapLiteOrmMcp` delegates to SDK `MapMcp`): stateless by default (`WithHttpTransport(options => options.Stateless = true)`); protocol versions, header validation, parse errors, and GET/DELETE behavior follow the SDK Streamable HTTP implementation.

## 9. Project Structure, Dependencies, and Host Extension APIs

`LiteOrm.Mcp` (library, `net8.0;net10.0;net11.0`, `IsAotCompatible=true`, minimal dependencies: directly references `ModelContextProtocol.Core` `2.4.1` and `LiteOrm.Common`, with no ASP.NET Core / DI / Hosting references):

| File | Responsibility |
|-|-|
| `LiteOrmMcpOptions.cs` | Options: `ServerName`, `ServerVersion`, `Instructions`, `Assemblies`, `EntityTypes`, `EntityFilter`, `ServiceFilter`, `MethodFilter`, `UseGlobalType`, `ToolFilter`, `Tools`, `Resources`, `Skills`, `Interceptors`, `MaxRows`, `MaxSelectItems`, `MaxOutputCharacters`, `JsonSerializerOptions`; `Clone` copies `UseGlobalType`, `ToolFilter`, `Tools`, `Resources`, `Skills`, `Interceptors`, etc.; `MaxRows`/`MaxSelectItems`/`MaxOutputCharacters` are validated positive at registration |
| `LiteOrmMcpServerBuilder.cs` | DI-free assembly helper: `Apply(McpServerOptions, ILiteOrmMcpGateway, LiteOrmMcpOptions, IServiceProvider? services = null)` sets server info/instructions and registers tool/resource handlers (passing host services for custom tools/resources/skills to resolve DI), shared by Server host and CLI |
| `Extensibility/LiteOrmMcpDefinitions.cs` | Extensibility contracts (namespace `LiteOrm.Mcp`): `LiteOrmMcpToolDefinition`, `LiteOrmMcpResourceDefinition`, `LiteOrmMcpToolContext`, `LiteOrmMcpResourceContext` |
| `Extensibility/LiteOrmMcpSkillDefinitions.cs` | Skill extensibility contracts and DTOs (namespace `LiteOrm.Mcp`): `LiteOrmMcpSkillDefinition`, `LiteOrmMcpSkillContext`, `SkillSummaryDto`, `SkillListResponse`, `SkillContentResponse` |
| `Extensibility/LiteOrmMcpInterceptors.cs` | MCP interceptor contracts (namespace `LiteOrm.Mcp`): `ILiteOrmMcpInterceptor`, delegate wrapper `LiteOrmMcpInterceptor`, `LiteOrmMcpToolInterceptorContext`, `LiteOrmMcpResourceInterceptorContext`, `LiteOrmMcpListInterceptorContext`, `LiteOrmMcpListKind`, and internal pipeline helpers |
| `Gateway/McpContracts.cs` | `ILiteOrmMcpGateway` contract and all request/response DTOs (`[Service(Name = nameof(ILiteOrmMcpGateway))]`, `[ServicePermission(false)]`); JSON fields are all `JsonElement`/`JsonElement?` (no `Json` suffix); includes the `McpToolError` error DTO |
| `Serialization/LiteOrmMcpJsonContext.cs` | Source-generated `JsonSerializerContext` for contract DTOs (all request/response/nested DTOs and skill DTOs), used by tools, resources, CLI remote calls, and output serialization under NativeAOT |
| `Tools/LiteOrmMcpSkills.cs` | Merged catalog of the built-in skill (`liteorm-basic`) and custom skills (same-name override), name validation and lookup, and skill content reading (static `Content` or dynamic `Handler`) |
| `Tools/LiteOrmMcpTools.cs` | Merged registry of the 17 built-in MCP tools and custom tools (same-name override), hand-written JSON Schemas, exposure filtering via `ToolFilter`, tool-name dictionary lookup, per-call `AsyncServiceScope` creation, interceptor pipeline wrapping tool listing and calls, `ListToolsHandler` / `CallToolHandler` adapters, and structured `McpToolError` construction (serialized via `JsonTypeInfo`) |
| `Tools/LiteOrmMcpResources.cs` | Merged registry of the 8 built-in resources (`entities`, `services`, `skills`, `expr-format` plus entity/relation/service/skill templates) and custom resources (same-name override), precompiled template regex cache, per-read `AsyncServiceScope` creation, interceptor pipeline wrapping resource list/template/read handlers, output character limit, and `ListResourcesHandler` / `ListResourceTemplatesHandler` / `ReadResourceHandler` adapters (serialized via `JsonTypeInfo`) |
| `Tools/LiteOrmMcpArguments.cs` | Tool argument accessors (string/int/bool/array/OrderBy/JSON values, shared by built-in and custom tools; interceptors can rewrite arguments via `Set` / `Remove`); validation exceptions carry `field` |
| `Tools/McpToolException.cs` | Structured tool exception `McpToolException` (`errorCode`/`hint`/`field`) and argument validation exception `LiteOrmMcpValidationException` (`field`), mapped to `McpToolError` |

`LiteOrm.Remote.Server` (library, `net8.0;net10.0;net11.0`, keeps `LiteOrm.Common` and `Microsoft.AspNetCore.App`, adds `LiteOrm.Mcp` and `ModelContextProtocol.AspNetCore` `2.4.1`):

| File | Responsibility |
|-|-|
| `Gateway/LiteOrmMcpCatalog.cs` | Scans assemblies for entities (`[Table]`) and service interfaces (`[Service]`); name resolution (short/full/property/generic service names) with prebuilt entity/service name dictionaries and open-generic service cache; catalog-only resolution by default, with `UseGlobalType = true` falling back to global `TypeResolverHelper.FindType` / `Type.GetType` while retaining `EntityFilter` / `ServiceFilter` constraints; base entity / `View` suffix view matching; service method enumeration matching dispatcher rules; applies `EntityFilter` / `ServiceFilter` / `MethodFilter`; dynamic query basic scalar `resultType` whitelist resolution |
| `Gateway/LiteOrmMcpService.cs` | In-process gateway implementation: metadata (failed metadata reads are skipped and recorded in `skipped[]`/warning), Expr validation, async data access via Common `IEntityViewServiceAsync<T>` / `IEntityServiceAsync<T>`, `orderBy` field validation, dynamic query `take` returning the actual effective value, cached `TableDefinition` and relation graphs, unified `ToolFilter` guard on all read/write/service-invocation gateway methods (`McpToolException` `tool_disabled`), `MaxOutputCharacters` protection for all data tools (`output_too_large`), custom service method invocation (argument binding, fail-closed permission checks via `IUserContext` from `LiteOrm.Common`, generic arguments resolved through the catalog, `[ArgumentOut]` outputs), optional `ILoggerFactory` audit logging |
| `LiteOrmMcpExtensions.cs` | `AddLiteOrmMcp` (validates positive limits, `AddMcpServer().WithHttpTransport(Stateless=true)`, passes host services to `Apply`), `AddLiteOrmMcpGateway`, `MapLiteOrmMcp` (delegates to `MapMcp`), `RunStdioAsync` (SDK `StdioServerTransport`, passes host services) |
| `RemoteAuthentication.cs` | Optional unified authentication; `RemoteAuthenticationOptions` and `UseRemoteAuthentication` (see [Remote Service](./remote-service.en.md)) |

**Dependency boundaries**: `LiteOrm.Mcp` only handles contracts, source-generated JSON, extensibility definitions, and tool/resource adapters. It does not reference the core `LiteOrm` library, `LiteOrm.Remote*`, ASP.NET Core, DI, or Hosting, and does not provide SQL preview or dialect capabilities; extensibility definitions have no DI dependency, and host services are passed in as an optional `IServiceProvider`. `LiteOrm.Remote.Server` provides the full MCP host and in-process gateway implementation; in-process hosts must call `AddLiteOrm()` to register Common interface implementations (`IEntityViewServiceAsync<>` / `IEntityServiceAsync<>`). `RemoteLiteOrmMcpGateway` lives in `LiteOrm.Cli` and implements the remote invocation JSON protocol directly, avoiding the Castle DynamicProxy dependency of `LiteOrm.Remote` so the CLI can be published with NativeAOT. If third-party reuse of the remote MCP client is needed later, extract it from the CLI into an optional `LiteOrm.Mcp.Remote` package.

### 9.1 DI and Host Extension APIs

All extension methods below live in `LiteOrm.Remote.Server` (`LiteOrmMcpExtensions`); `LiteOrm.Mcp` only provides contracts, options, and `LiteOrmMcpServerBuilder`:

```csharp
// 1) In-process embedding (ASP.NET Core, Streamable HTTP)
builder.Services.AddLiteOrm();
builder.Services.AddLiteOrmMcp(options =>
{
    options.Assemblies = new[] { typeof(MyEntity).Assembly };
    options.EntityTypes = new[] { typeof(MyEntity) };
    // Read-only by default (ToolFilter = null); allow by tool name when writes are needed
    // options.ToolFilter = name => name != "liteorm_delete";
    options.MaxRows = 200;
});
var app = builder.Build();
app.MapLiteOrmMcp("/mcp");

// 2) Remote gateway server (with LiteOrm.Remote.Server)
builder.Services.AddLiteOrm();
builder.Services.AddRemoteServer();
builder.Services.AddLiteOrmMcpGateway(options =>
{
    options.Assemblies = new[] { typeof(MyEntity).Assembly };
    options.ToolFilter = _ => true; // allow write tools and liteorm_service_invoke as needed
});
app.MapRemoteInvokeEndpoint();

// 3) Console stdio host (in-process mode)
var provider = services.BuildServiceProvider();
await provider.RunStdioAsync();
```

`AddLiteOrmMcpGateway` additionally calls `TypeResolverHelper.Register(nameof(ILiteOrmMcpGateway), typeof(ILiteOrmMcpGateway))` so `RemoteServiceDispatcher`'s `ITypeNameResolver` can resolve the gateway interface by service name. It also registers `LiteOrmMcpService` as a singleton; each gateway call creates a scope via `IServiceScopeFactory.CreateAsyncScope()` to resolve `IEntityViewServiceAsync<T>` / `IEntityServiceAsync<T>`, avoiding shared sessions across calls.

- Extension API: `LiteOrmMcpServerBuilder.Apply(McpServerOptions, ILiteOrmMcpGateway, LiteOrmMcpOptions, IServiceProvider? services = null)` accepts a host service provider and validates `MaxRows` / `MaxSelectItems` / `MaxOutputCharacters` as positive; custom tools/resources resolve business services via `ctx.Services` in an independent async DI scope created per call and disposed afterwards; `AddLiteOrmMcp` and `RunStdioAsync` pass host services automatically (non-DI custom stdio hosts may pass them explicitly or leave `Services` as `null`).
- Custom tools/resources/skills: register via `LiteOrmMcpOptions.Tools` / `Resources` / `Skills` or `AddTool` / `AddResource` / `AddSkill`; same-name definitions override built-ins; see [5.1 Custom Tools, Resources, and Skills](#51-custom-tools-resources-and-skills).
- Interceptors: register via `LiteOrmMcpOptions.Interceptors` / `AddInterceptor` or in DI as `ILiteOrmMcpInterceptor` to intercept list, tool call, and resource read requests in order with access to the per-call scope services; see [5.2 Interceptors](#52-interceptors).
- Gateway replacement: `ILiteOrmMcpGateway` can still be replaced or wrapped in DI, e.g. `services.AddSingleton<ILiteOrmMcpGateway>(sp => new WrappingGateway(sp.GetRequiredService<LiteOrmMcpService>()));`.

### 9.2 Gateway Contract and Remote Transport

Each method on `ILiteOrmMcpGateway` maps to a tool capability with a unique name (no overloads), takes a single request DTO plus an optional `CancellationToken`, and returns `Task<T>` of a response DTO:

- The remote dispatcher locates the method uniquely by name; `RemoteInvocationRequestConverter` filters out `CancellationToken` parameters so the arguments array only contains DTOs, and `RemoteServiceDispatcher` injects the server `CancellationToken` when invoking.
- Request/response DTOs use primitive types, `List<T>`, `string[]`, `JsonElement`, and strongly typed `LogicExpr`/`QueryExpr`; all JSON payload fields are `JsonElement`/`JsonElement?` without the `Json` suffix: `ServiceInvokeRequest.Arguments`, `ExprValidateRequest.Expr`, `GetRequest.Key`, `InsertRequest.Data`, `UpdateRequest.Data`, `DeleteRequest.Key`, `UpdateWhereRequest.UpdateExpr`; `ServiceInvokeResponse.Result`/`OutArguments` are also returned as `JsonElement`; tool entries remain compatible with objects/arrays/JSON strings and normalize them to `JsonElement`. `LiteOrmMcpJsonContext` registers `Expr` and its commonly used subclasses (`LogicExpr`, `QueryExpr`, `SelectItemExpr`, `QueryExpr`, `QueryExpr`, `QueryExpr`, `UpdateExpr`, etc.), collection types, and `ExprJsonConverterFactory`'s precreated converters so nested expressions serialize under NativeAOT.
- Client adapter `RemoteLiteOrmMcpGateway` POSTs `RemoteInvocationRequest` JSON directly with `HttpClient`; request arguments and response DTOs are serialized/deserialized via source-generated `LiteOrmMcpJsonContext` `JsonTypeInfo` (compatible with PascalCase/camelCase); failures read `RemoteInvocationResponse.Error.Message` and throw `ServiceException`.
- Entity and query result JSON is generated server-side using `LiteOrmMcpOptions.JsonSerializerOptions` (default Web/camelCase + `LiteOrmMcpJsonContext`; JIT hosts also keep the reflection resolver for arbitrary entity types), so in-process and remote paths return consistent content.

## 10. Extension and Evolution

- **Prompts**: the SDK supports prompts; add `prompts/list` / `prompts/get` via `McpServerOptions.PromptCollection` / `WithPrompts` with templates such as generating Expr queries from entity schemas or diagnosing slow SQL (LiteOrm currently exposes the 17 built-in tools and 8 built-in resources (4 exact resources + 4 templates) without fabricated business prompts; hosts can extend them with custom tools/resources/skills, see 5.1).
- **Aggregation queries**: add convenient parameters or a dedicated tool for aggregate expressions (`GROUP BY`/`HAVING`/aggregate functions).
- **More remote capabilities**: `RemoteLiteOrmMcpGateway` implements the remote invocation JSON protocol directly over `HttpClient`; custom transports (e.g. gRPC/named pipes) or streaming can be added, and an optional `LiteOrm.Mcp.Remote` package can be extracted from the CLI for reuse.
- **HTTP enhancements**: `WithHttpTransport` in `LiteOrm.Remote.Server` can be configured for stateful sessions, SSE, and SDK authentication/authorization filters.
- **Packaging**: `LiteOrm.Mcp` is published as a minimal-dependency NuGet package (only `ModelContextProtocol.Core` and `LiteOrm.Common`); full MCP hosting ships with `LiteOrm.Remote.Server` (including `ModelContextProtocol.AspNetCore`); `LiteOrm.Cli` is a separate `net10.0` / `net11.0` executable supporting NativeAOT.

## Related Links

- [Data Access for AI Assistants (MCP and CLI)](../typical-applications/mcp-ai-data-access.en.md)
- [CLI Guide](./cli.en.md)
- [Remote Service](./remote-service.en.md)
- [Expr Serialization Format](../extensibility/expr-serialization.en.md)
- [AOT Support](./aot.en.md)
