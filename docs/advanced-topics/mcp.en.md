# MCP Service

LiteOrm provides MCP services based on the official Model Context Protocol SDK (`ModelContextProtocol.Core` / `ModelContextProtocol.AspNetCore` `2.4.1`), exposing LiteOrm entity/service metadata, Expr validation, and Common data access to AI clients.

- **`LiteOrm.Mcp`**: contracts, tool/resource adapters, and options. It directly depends on `ModelContextProtocol.Core` and `LiteOrm.Common`, with no ASP.NET Core / DI / Hosting dependencies.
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
    options.EnableWriteOperations = false; // read-only by default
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
    options.EnableWriteOperations = false; // enable explicitly when writes are needed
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

To expose write tools, append `--allow-write` to `args`; the server must also configure `EnableWriteOperations = true`.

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

All tools are invoked through `ILiteOrmMcpGateway`; tool results return `content[0].text` (formatted JSON), `structuredContent` (object), and `isError`.

### 3.1 Metadata (Read-only)

| Tool | Required Parameters | Optional Parameters | Returns |
|-|-|-|-|
| `liteorm_list_entities` | none | `keyword`, `dataSource` | `[Table]` entity summaries aggregated per base entity: `entityType`, corresponding `viewType`, `fullName`, table name, data source, column count, primary key property names |
| `liteorm_describe_entity` | `entity` | none | Entity table schema (preferring the corresponding `viewType`): `entityType`/`viewType`, description, column definitions (with descriptions), primary key, identity column, timestamp column, insertable/updatable columns, joined tables (with descriptions) |
| `liteorm_describe_entity_relations` | `entity` | none | Forward and reverse table relationships: `entityType`/`viewType`, source/target entities and key property mappings |
| `liteorm_list_services` | none | `keyword` | `[Service]` service interface summaries: name, description, method count, permission summary |
| `liteorm_describe_service` | `service` | none | Service interface description and method/parameter metadata (with descriptions); supports generic service names (e.g. `IEntityViewService<User>`) and `[ServiceMethod]` alias rules |

Key response fields:

- `liteorm_list_entities`: `entities[]` containing `entityType`, `viewType`, `fullName`, `description`, `tableName`, `dataSource`, `columnCount`, `primaryKeyColumns` (the redundant `name` and `typeName` fields are removed). A base entity and a view whose name ends with `View` (case-insensitive; prefix matches the base entity name) are aggregated into one row: `entityType` is the base entity short name (canonical name for writes and the `entity` argument); `viewType` is the corresponding view type short name (`null` when none exists, preferred by queries). `keyword` matches entity name, view name, full name, and table name.
- `liteorm_describe_entity`: `entityType`, `viewType`, `fullName`, `description`, `tableName`, `dataSource`, `syncTable`, `columns[]` (`propertyName`/`columnName`/`propertyType`/`description`/`dbType`/`mode`, primary key/identity/computed/timestamp/index/unique/nullable/length/default, `hasExpression`, `hasConstantFilter`), `primaryKeyColumns`, `identityColumn`, `timestampColumn`, `insertableColumns`, `updatableColumns`, `joins[]` (with `description`). When a corresponding `viewType` exists, column and join metadata are resolved from the `viewType` and `fullName` is the full name of the resolved schema type; the `entity` argument accepts both `entityType` and `viewType`.
- `liteorm_describe_entity_relations`: `entityType`, `viewType`, `forward[]`, `reverse[]`; each relation edge contains `sourceEntity`, `targetEntity`, and `keyPairs[]` (`sourcePropertyName`/`targetPropertyName`). `forward` returns relations declared on the entity; `reverse` returns relations referencing it.
- Query tools (`liteorm_query`, `liteorm_query_dynamic`, `liteorm_count`, `liteorm_get`) resolve an entity or view name and prefer the corresponding `viewType` (e.g. `TestUser` → `TestUserView`), falling back to `entityType` when no view exists.
- `liteorm_list_services`: `services[]` containing `name` (`[Service].Name` or type name), `fullName`, `description`, `methodCount`, `allowAnonymous`, `allowRoles`.
- `liteorm_describe_service`: `name`, `fullName`, `description`, `isGeneric`, `allowAnonymous`, `allowRoles`, `methods[]` (`name` is the `[ServiceMethod].MethodName` alias or method name, `declaredName`, `returnType`, `description`, `isAsync`, `parameters[]` with `description`/`hasOutArgument`/`isCancellationToken`).
- All `description` fields come from `System.ComponentModel.DescriptionAttribute` (on the entity class, property, service interface, method, or parameter) and are `null` when not declared.

Service method enumeration follows the same rules as `RemoteServiceDispatcher`: walk public methods of the interface and parent interfaces, exclude `[ServiceMethod(IsService = false)]`, and override the invocation name with `[ServiceMethod(MethodName = "...")]`.

### 3.2 Expr Validation

| Tool | Parameters | Returns |
|-|-|-|
| `liteorm_validate_expr` | `expr` (required; JSON object or JSON string), `entity?`, `mode?` (`query` default / `minimum` / `any`) | `valid`, `exprType`, `error?` |

`expr` uses the LiteOrm Expr serialization format directly:

```json
{"==": [{"#": "Name"}, {"@": "alice"}]}
```

The tool only deserializes and validates the expression according to the mode; it does not generate or execute SQL.

### 3.3 Data Access

| Tool | Writes | Parameters | Returns |
|-|-|-|-|
| `liteorm_query` | No | `entity` (required), `filter?` (LogicExpr JSON), `orderBy?` (`[{field, descending?}]` or `"Age:desc,Name"`), `skip?`, `take?`, `tableArgs?`, `includeTotal?` | `items`, `count`, `total?`, `skip`, `take` |
| `liteorm_query_dynamic` | No | `entity` (required), `selectExpr` (complete SelectExpr JSON, required), `resultType?` (optional scalar result type: only whitelisted basic scalar types such as `string`/`int`/`DateTime`; omit, blank, or other values read rows as dictionaries), `tableArgs?`, `includeTotal?` | `items`, `count`, `total?`, `skip`, `take` |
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
- **Filter/sort**: the tool argument `filter` is parsed and validated into a strongly typed `LogicExpr` at the MCP boundary (only logic expressions are accepted; invalid JSON or non-logic expressions such as properties/constants return a clear error); `orderBy` is converted into `OrderByItemExpr`; query expressions are composed as `Expr.From(type) → Where(filter) → OrderBy(...) → Section(skip, take)` and executed through `IEntityViewServiceAsync<T>.SearchAsync`.
- **Dynamic projection queries**: regular queries and dynamic queries are separated. `liteorm_query_dynamic` accepts a complete strongly typed `SelectExpr` (source, filter, ordering, paging, and selected columns) that must contain at least one `SelectItemExpr`; `$table`/source may be omitted, in which case the query type resolved from `entity` is used by default (preferring `viewType` when present). When `resultType` is omitted, blank, or not an internal basic scalar type, `SearchAsDictAsync` is called and rows are returned as dictionaries keyed by column name/alias; only when `resultType` matches the basic scalar whitelist (C# aliases such as `string`/`int`/`decimal`/`bool`/`long`, `System.*` simple names such as `Int32`/`DateTime`/`Guid`/`Decimal`, or CLR full names; case-insensitive, excluding `Stream`/`object`/`void`, etc.) is `SearchAsAsync<TResult>` called for scalar projection, which requires exactly one item in `SelectExpr.Selects` (otherwise a clear error is returned) and reads only column 0; custom DTOs, entity type names, and unknown types are not resolved as CLR types and fall back to dictionary mode instead. The total select item count (including `NextSelects` set operations) must not exceed `MaxSelectItems` (default 64), and the serialized `items` JSON must not exceed `MaxOutputCharacters` (default 1,000,000; exceeding returns an error instead of truncating). `includeTotal` counts rows matching the `Where` expression inside `selectExpr`, and `skip`/`take` are taken from its `Section` (0 and `items.Count` when absent).
- **Write gate (double)**: `EnableWriteOperations` defaults to `false`. When disabled, the four data write tools and the custom service invocation tool `liteorm_service_invoke` do not appear in `tools/list`, and the corresponding gateway methods also throw `InvalidOperationException` to reject calls. The CLI's `--allow-write` is an additional local confirmation.
- **Custom service method invocation**: `liteorm_service_invoke` locates a `[Service]` interface via `service` (supporting non-generic short/full names, `[Service].Name`, and generic service names such as `IEntityViewService<User>`), resolves the method via `method` (`methods[].name` from `liteorm_describe_service`; generic methods use `Name<Type,...>`) using the same rules as `RemoteServiceDispatcher`, and resolves the service implementation in an isolated DI scope (the implementation must be registered). `arguments` accepts an object keyed by parameter name (case-insensitive) or an array in declaration order; `CancellationToken` parameters are injected by the server and must be omitted; omitted optional parameters use their defaults. Unknown arguments, missing required arguments, overload ambiguity, and deserialization failures return clear errors. Synchronous methods and `Task`/`Task<T>`/`ValueTask`/`ValueTask<T>` returns are supported; the return value is serialized as `result` (`null` for `void`/`Task`), and `[ArgumentOut]` parameter outputs are returned as `outArguments[]` (`name`, `value`). `[ServicePermission]` is enforced before invocation with the same rules as `ServiceInvokeInterceptor`: `AllowAnonymous=true` allows access; an unregistered `IUserContext` bypasses checks; otherwise `UserPrincipal.Identity.IsAuthenticated` must be true and, when `AllowRoles` is declared, one of the roles must match. The MCP gateway performs this check directly without requiring AOP proxies.
- **Delete protection**: `delete` is rejected when neither `id` nor `filter` is provided, preventing full-table deletion; `update_where` requires a complete `UpdateExpr`, whose `$table` may be omitted; updates always force the base entity resolved from `entity` as the target table.
- **Entity JSON**: uses `JsonSerializerDefaults.Web` by default (camelCase output, case-insensitive input) matching entity property names; `liteorm_get` deserializes key values using the primary key properties' CLR types, and composite keys are passed as an array in primary key column order.
- **Error results**: argument/business errors are returned as tool results with `isError = true`; protocol-level errors such as unknown tools follow SDK JSON-RPC error semantics.

### 3.4 Tool Call Example (Read-only Query Flow)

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

Business errors return tool results with `isError = true` and `content[0].text`; adjust arguments based on the error and retry.

Custom service invocation example (requires write operations and discovery through `liteorm_describe_service`):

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

The response shape is `{"result": <method return value>, "outArguments": [{"name": "...", "value": ...}]}`; `result` is `null` for `void`/`Task` methods, and `outArguments` is present only when `[ArgumentOut]` parameters produce non-null outputs.

## 4. Resources

| URI | Content |
|-|-|
| `liteorm://entities` | Entity catalog summary (same as `liteorm_list_entities`) |
| `liteorm://entities/{entity}` | Entity schema (same as `liteorm_describe_entity`) |
| `liteorm://relations/{entity}` | Entity forward/reverse relationships (same as `liteorm_describe_entity_relations`) |
| `liteorm://services` | Service catalog summary (same as `liteorm_list_services`) |
| `liteorm://services/{service}` | Service schema (same as `liteorm_describe_service`) |

`resources/list` returns the two index resources, `resources/templates/list` returns the three templates, and `resources/read` returns `application/json` text (`contents[0].text`). Resource read failures (such as a missing entity) return a `-32602` parameter error.

## 5. Options

Main `LiteOrmMcpOptions` settings:

| Option | Default | Description |
|-|-|-|
| `ServerName` | `liteorm-mcp` | MCP `serverInfo.name` |
| `ServerVersion` | Assembly version (e.g. `8.2.8`) | MCP `serverInfo.version` |
| `Instructions` | Built-in guidance | `initialize.instructions` returned to clients |
| `Assemblies` | Caller assemblies | Assemblies scanned for `[Table]` / `[Service]` |
| `EntityTypes` | none | Explicit entity types to avoid full assembly scanning |
| `EntityFilter` | none | `Func<Type, bool>` entity filter; only types returning `true` are exposed; applies to assembly scanning, `EntityTypes`, and name resolution |
| `ServiceFilter` | none | `Func<Type, bool>` service interface filter (generic interfaces are passed as their generic type definition); only types returning `true` are exposed and resolvable |
| `MethodFilter` | none | `Func<MethodInfo, bool>` service method filter, applied after the `[ServiceMethod(IsService = false)]` exclusion rule |
| `EnableWriteOperations` | `false` | Whether to expose and allow the four data write tools and `liteorm_service_invoke` |
| `MaxRows` | `200` | Maximum rows returned per query; also caps `liteorm_query_dynamic` |
| `MaxSelectItems` | `64` | Maximum number of select items allowed in a dynamic query `SelectExpr` (including `NextSelects`) |
| `MaxOutputCharacters` | `1000000` | Maximum JSON character count of serialized dynamic query `items`; exceeding returns an error |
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

## 6. Security Recommendations and Troubleshooting

### 6.1 Troubleshooting

| Symptom | Possible Cause | Resolution |
|-|-|-|
| HTTP 401 | Missing/invalid API key or Bearer ticket; wrong username/password; authentication enabled but client is anonymous | Check `X-Api-Key`, `Authorization: Bearer <ticket>`, or sign-in credentials; verify server `ApiKeyHeader` / `SignInPath` / `Validate*` delegates |
| HTTP 403 | Authenticated but missing role or denied by policy | Configure roles in the `ClaimsPrincipal` returned by `ValidateApiKey` / `ValidateCredentials`, or authorize in host middleware |
| Tool call returns `isError = true` with insufficient permission | `IUserContext` is registered but the principal is unauthenticated, or a service declares `[ServicePermission]` role restrictions | Confirm `ClaimsPrincipal.Identity.IsAuthenticated` is true, `HttpUserContext` is registered, and roles match; `liteorm_service_invoke` is checked directly by the MCP gateway (no AOP proxy required), while other remote service calls require AOP (`RegisterLiteOrm()`) |
| Write tools missing from `tools/list` | Write capability is not enabled | Set server `EnableWriteOperations = true`; append `--allow-write` to CLI (controls tool exposure only, not authentication); `liteorm_service_invoke` is gated by the same write capability |
| `liteorm_service_invoke` reports unregistered service / missing method / argument errors | Service implementation is not registered in DI, method or argument names do not match `liteorm_describe_service`, `CancellationToken` was passed, or generic type arguments are missing | Register the `[Service]` implementation (`AddLiteOrm()` auto-registration or manual `AddScoped`/`AddSingleton`); verify `methods[].name` and parameter names from metadata; use `Name<Type,...>` for generic methods |
| Entity / service / method missing from catalog | Excluded by a filter delegate or declaration rule | Check `LiteOrmMcpOptions.EntityFilter` / `ServiceFilter` / `MethodFilter`; confirm the service method is not excluded by `[ServiceMethod(IsService = false)]` |
| `liteorm_query_dynamic` still returns dictionary rows after specifying `resultType` | `resultType` is not in the basic scalar whitelist (e.g. custom DTO, entity type name, unknown type); only internal basic scalar types are supported and all other values fall back to dictionary mode | Use basic type aliases or `System.*` names such as `string`/`int`/`decimal`/`DateTime` for scalar projection (with exactly one `Selects` item); omit `resultType` to read multi-column or custom structures as dictionaries |
| `liteorm_query_dynamic` reports select item or output limit exceeded | Too many projected columns or serialized result exceeds `MaxSelectItems` / `MaxOutputCharacters` | Reduce projected columns, narrow column types, or lower `MaxRows`; adjust server options if appropriate for the deployment security policy |
| Sign-in endpoint returns 400 | Authentication is not enabled (both `ValidateApiKey` and `ValidateCredentials` are unset) | Configure `options.Authentication.ValidateApiKey` / `ValidateCredentials` in `AddRemoteServer` |
| Authentication enabled but requests pass anonymously | `app.UseRemoteAuthentication()` was not called, or clients send no credentials and `AllowAnonymous = true` | Call `app.UseRemoteAuthentication()` before mapping endpoints; verify `AllowAnonymous` |
| `LiteOrm.Remote` still gets 401 after sign-in | Server ticket expired, or client overrode `TicketHeaderName/TicketFormat` | Sign in again; defaults should be `Authorization` + `Bearer {0}` |

### 6.2 Security Recommendations and Risk Controls

| Risk | Control |
|-|-|
| Accidental data modification | `EnableWriteOperations` defaults to `false`: write tools are hidden and gateway methods reject calls; CLI additionally requires `--allow-write`; custom service invocation is subject to the same gate and `[ServicePermission]` |
| Full-table deletion | `delete` requires `id` or `filter`; `update_where` requires a complete `UpdateExpr` |
| SQL injection | No raw SQL execution or SQL preview; data access uses parameterized Expr through Common service interfaces |
| Oversized results | `MaxRows` caps rows returned per query; dynamic queries are additionally bounded by `MaxSelectItems` and `MaxOutputCharacters` |
| Arbitrary type resolution and instantiation | `resultType` only supports the internal basic scalar whitelist and never resolves custom types/entities/DTOs; all other values fall back to `SearchAsDict` dictionary mode without triggering arbitrary type construction or property mapping |
| Remote invocation authentication | Gateway interface is marked `[ServicePermission(false)]`; servers can combine `IRemoteInvocationInterceptor`, `IUserContext`, HTTPS, and unified authentication |
| Local stdio | Relies on OS process boundaries/file permissions; do not pass long-lived credentials in plain text in child process arguments |
| HTTP endpoint | Uses SDK `MapMcp` stateless mode; expose `/mcp` only on trusted networks or behind gateway authentication, with SDK auth filters and HTTPS |

- Keep `EnableWriteOperations = false` by default in production; enable writes only in controlled environments with explicit approval, and restrict database account permissions accordingly.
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
| Server info | `serverInfo` / `instructions` | Mapped from `LiteOrmMcpOptions.ServerName` / `ServerVersion` / `Instructions` to SDK `McpServerOptions` |
| Capabilities | SDK `capabilities.tools`, `capabilities.resources` | Generated by the SDK based on registered tool/resource handlers |
| Tools | `tools/list`, `tools/call` | Hand-authored JSON Schemas preserved; results return `content[0].text` (formatted JSON), `structuredContent` (object), and `isError` |
| Resources | `resources/list`, `resources/templates/list`, `resources/read` | `liteorm://entities[/{entity}]`, `liteorm://relations/{entity}`, `liteorm://services[/{service}]` |
| Protocol errors | SDK `McpProtocolException` | Unknown tools and similar argument errors follow SDK JSON-RPC errors; tool business errors still return `result.isError=true` |

Dual transport semantics:

- **stdio** (SDK `StdioServerTransport`): local child-process mode; stdout carries only MCP JSON-RPC, while startup logs and errors go to stderr.
- **Streamable HTTP** (`MapLiteOrmMcp` delegates to SDK `MapMcp`): stateless by default (`WithHttpTransport(options => options.Stateless = true)`); protocol versions, header validation, parse errors, and GET/DELETE behavior follow the SDK Streamable HTTP implementation.

## 9. Project Structure, Dependencies, and Host Extension APIs

`LiteOrm.Mcp` (library, `net8.0;net10.0;net11.0`, `IsAotCompatible=true`, minimal dependencies: directly references `ModelContextProtocol.Core` `2.4.1` and `LiteOrm.Common`, with no ASP.NET Core / DI / Hosting references):

| File | Responsibility |
|-|-|
| `LiteOrmMcpOptions.cs` | Options: `ServerName`, `ServerVersion`, `Instructions`, `Assemblies`, `EntityTypes`, `EntityFilter`, `ServiceFilter`, `MethodFilter`, `EnableWriteOperations`, `MaxRows`, `MaxSelectItems`, `MaxOutputCharacters`, `JsonSerializerOptions` |
| `LiteOrmMcpServerBuilder.cs` | DI-free assembly helper: `Apply(McpServerOptions, ILiteOrmMcpGateway, LiteOrmMcpOptions)` sets server info and registers tool/resource handlers, shared by Server host and CLI |
| `Gateway/McpContracts.cs` | `ILiteOrmMcpGateway` contract and all request/response DTOs (`[Service(Name = nameof(ILiteOrmMcpGateway))]`, `[ServicePermission(false)]`) |
| `Serialization/LiteOrmMcpJsonContext.cs` | Source-generated `JsonSerializerContext` for contract DTOs (all request/response/nested DTOs), used by tools, resources, CLI remote calls, and output serialization under NativeAOT |
| `Tools/LiteOrmMcpTools.cs` | Definitions, hand-written JSON Schemas, `ListToolsHandler` / `CallToolHandler` adapters, and write-tool filtering for the 15 MCP tools (serialized via `JsonTypeInfo`) |
| `Tools/LiteOrmMcpResources.cs` | `ListResourcesHandler` / `ListResourceTemplatesHandler` / `ReadResourceHandler` adapters for entity/relation/service resources and templates (serialized via `JsonTypeInfo`) |
| `Tools/LiteOrmMcpArguments.cs` | Tool argument accessors (string/int/bool/array/OrderBy/JSON values) |

`LiteOrm.Remote.Server` (library, `net8.0;net10.0;net11.0`, keeps `LiteOrm.Common` and `Microsoft.AspNetCore.App`, adds `LiteOrm.Mcp` and `ModelContextProtocol.AspNetCore` `2.4.1`):

| File | Responsibility |
|-|-|
| `Gateway/LiteOrmMcpCatalog.cs` | Scans assemblies for entities (`[Table]`) and service interfaces (`[Service]`); name resolution (short/full/property/generic service names); base entity / `View` suffix view matching; service method enumeration matching dispatcher rules; applies `EntityFilter` / `ServiceFilter` / `MethodFilter`; dynamic query basic scalar `resultType` whitelist resolution |
| `Gateway/LiteOrmMcpService.cs` | In-process gateway implementation: metadata, Expr validation, async data access via Common `IEntityViewServiceAsync<T>` / `IEntityServiceAsync<T>`, write gating, custom service method invocation (argument binding, permission checks, `[ArgumentOut]` outputs) |
| `LiteOrmMcpExtensions.cs` | `AddLiteOrmMcp` (`AddMcpServer().WithHttpTransport(Stateless=true)`), `AddLiteOrmMcpGateway`, `MapLiteOrmMcp` (delegates to `MapMcp`), `RunStdioAsync` (SDK `StdioServerTransport`) |
| `RemoteAuthentication.cs` | Optional unified authentication; `RemoteAuthenticationOptions` and `UseRemoteAuthentication` (see [Remote Service](./remote-service.en.md)) |

**Dependency boundaries**: `LiteOrm.Mcp` only handles contracts, source-generated JSON, and tool/resource adapters. It does not reference the core `LiteOrm` library, `LiteOrm.Remote*`, ASP.NET Core, DI, or Hosting, and does not provide SQL preview or dialect capabilities. `LiteOrm.Remote.Server` provides the full MCP host and in-process gateway implementation; in-process hosts must call `AddLiteOrm()` to register Common interface implementations (`IEntityViewServiceAsync<>` / `IEntityServiceAsync<>`). `RemoteLiteOrmMcpGateway` lives in `LiteOrm.Cli` and implements the remote invocation JSON protocol directly, avoiding the Castle DynamicProxy dependency of `LiteOrm.Remote` so the CLI can be published with NativeAOT. If third-party reuse of the remote MCP client is needed later, extract it from the CLI into an optional `LiteOrm.Mcp.Remote` package.

### 9.1 DI and Host Extension APIs

All extension methods below live in `LiteOrm.Remote.Server` (`LiteOrmMcpExtensions`); `LiteOrm.Mcp` only provides contracts, options, and `LiteOrmMcpServerBuilder`:

```csharp
// 1) In-process embedding (ASP.NET Core, Streamable HTTP)
builder.Services.AddLiteOrm();
builder.Services.AddLiteOrmMcp(options =>
{
    options.Assemblies = new[] { typeof(MyEntity).Assembly };
    options.EntityTypes = new[] { typeof(MyEntity) };
    options.EnableWriteOperations = false;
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
    options.EnableWriteOperations = true;
});
app.MapRemoteInvokeEndpoint();

// 3) Console stdio host (in-process mode)
var provider = services.BuildServiceProvider();
await provider.RunStdioAsync();
```

`AddLiteOrmMcpGateway` additionally calls `TypeResolverHelper.Register(nameof(ILiteOrmMcpGateway), typeof(ILiteOrmMcpGateway))` so `RemoteServiceDispatcher`'s `ITypeNameResolver` can resolve the gateway interface by service name. It also registers `LiteOrmMcpService` as a singleton; each gateway call creates a scope via `IServiceScopeFactory.CreateAsyncScope()` to resolve `IEntityViewServiceAsync<T>` / `IEntityServiceAsync<T>`, avoiding shared sessions across calls.

### 9.2 Gateway Contract and Remote Transport

Each method on `ILiteOrmMcpGateway` maps to a tool capability with a unique name (no overloads), takes a single request DTO plus an optional `CancellationToken`, and returns `Task<T>` of a response DTO:

- The remote dispatcher locates the method uniquely by name; `RemoteInvocationRequestConverter` filters out `CancellationToken` parameters so the arguments array only contains DTOs, and `RemoteServiceDispatcher` injects the server `CancellationToken` when invoking.
- Request/response DTOs use primitive types, `List<T>`, `string[]`, `JsonElement`, and strongly typed `LogicExpr`/`SelectExpr`; `ServiceInvokeRequest.ArgumentsJson` travels as a JSON string, and `ServiceInvokeResponse.Result`/`OutArguments` are returned as `JsonElement`. `LiteOrmMcpJsonContext` registers `Expr` and its commonly used subclasses (`LogicExpr`, `SelectExpr`, `SelectItemExpr`, `WhereExpr`, `OrderByExpr`, `SectionExpr`, `UpdateExpr`, etc.), collection types, and `ExprJsonConverterFactory`'s precreated converters so nested expressions serialize under NativeAOT. `ExprValidateRequest.ExprJson` and `UpdateWhereRequest.UpdateExprJson` still travel as JSON strings.
- Client adapter `RemoteLiteOrmMcpGateway` POSTs `RemoteInvocationRequest` JSON directly with `HttpClient`; request arguments and response DTOs are serialized/deserialized via source-generated `LiteOrmMcpJsonContext` `JsonTypeInfo` (compatible with PascalCase/camelCase); failures read `RemoteInvocationResponse.Error.Message` and throw `ServiceException`.
- Entity and query result JSON is generated server-side using `LiteOrmMcpOptions.JsonSerializerOptions` (default Web/camelCase + `LiteOrmMcpJsonContext`; JIT hosts also keep the reflection resolver for arbitrary entity types), so in-process and remote paths return consistent content.

## 10. Testing and Verification

Tests live in `LiteOrm.Tests/Mcp`:

| Test file | Coverage |
|-|-|
| `McpTestHost.cs` | Isolated temporary SQLite file database, `AddLiteOrm` + `AddLiteOrmMcp` host; in-process sessions and tool call helpers using SDK `StreamServerTransport` / `StreamClientTransport` + `McpClient` |
| `McpProtocolTests.cs` | serverInfo/instructions/capabilities after SDK client initialize, current `2026-07-28` and legacy `2025-06-18` compatibility, tools/list write filtering and schemas, unknown tool argument errors, missing-argument `isError`, resources list/templates/read |
| `McpToolTests.cs` | Entity listing/filtering, entity schema (columns/keys/identity/writable columns), entity forward/reverse relationships (source/target entities and key property mappings), service listing/schema (`[ServiceMethod]` aliases/hidden methods/generic service names), `EntityFilter` / `ServiceFilter` / `MethodFilter` filtering, Expr validation, insert → query/count/get → update → update-where → delete flow, dynamic query basic scalar `resultType` whitelist/alias/scalar single-column validation and dictionary fallback, `MaxRows` / `MaxSelectItems` / `MaxOutputCharacters` limits, write-disabled and argument errors, `LiteOrm.Mcp` minimal-dependency assembly boundary assertions |
| `McpServiceInvokeTests.cs` | `liteorm_service_invoke`: named/positional arguments, optional defaults, sync/async/void/generic methods, `[ArgumentOut]` outputs, argument/method/unregistered-service errors, write gating, `[ServicePermission]` authentication and role checks |
| `McpRemoteGatewayTests.cs` | In-process `HttpMessageHandler` through `RemoteServiceDispatcher` validating metadata/Expr validation/CRUD/custom service invocation/error propagation JSON round-trips; `RemoteLiteOrmMcpGateway` driving tools/resources through SDK server/client; remote vs in-process result consistency |
| `McpJsonContextTests.cs` | Registered `Expr` types/collections in `LiteOrmMcpJsonContext`, precreated `ExprJsonConverterFactory` converters, and round-trip serialization of requests with strongly typed `Filter`/`SelectExpr` |
| `McpHttpTestServer.cs` + `McpHttpEndpointTests.cs` | Kestrel ephemeral port hosting `MapLiteOrmMcp` (SDK `MapMcp`) and `MapRemoteInvokeEndpoint`; end-to-end Streamable HTTP initialize/tools/resources via SDK `HttpClientTransport` + `McpClient` |
| `McpCliTests.cs` + `McpApiKeyAuthTests.cs` | `--help`/`--version`, missing `--remote`, write command without `--allow-write`; CLI `entity list/relations` and `data insert/query/get/delete` over real HTTP; stdio MCP end-to-end via `StdioClientTransport` launching `liteorm-cli mcp serve`; API key direct/ticket sign-in, username/password sign-in, and CLI dependency boundary assertions |

Run MCP tests:

```bash
dotnet test LiteOrm.Tests/LiteOrm.Tests.csproj -f net11.0 -m:1 --filter "FullyQualifiedName~LiteOrm.Tests.Mcp"
```

## 11. Extension and Evolution

- **Prompts**: the SDK supports prompts; add `prompts/list` / `prompts/get` via `McpServerOptions.PromptCollection` / `WithPrompts` with templates such as generating Expr queries from entity schemas or diagnosing slow SQL (LiteOrm currently exposes the 15 tools and 3 resource templates without fabricated business prompts).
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
