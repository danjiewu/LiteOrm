# Customer Service AI Assistant: Order Lookup and Support Notes

This document uses a realistic after-sales customer service scenario to show how an AI assistant can safely access business data through LiteOrm MCP / CLI: customer service agents query orders, confirm customer requests, and append support notes to orders. The example also demonstrates API keys bound to user identities, read/write access control, write confirmation, and auditing.

For general capabilities, the tool list, and authentication configuration, see [MCP Service](../advanced-topics/mcp.en.md), [CLI Guide](../advanced-topics/cli.en.md), and [Remote Service](../advanced-topics/remote-service.en.md). This document focuses on the business scenario design and examples.

## 1. Business Requirement

An e-commerce after-sales team plans to integrate an AI assistant into its ticketing system to speed up order lookup and standardize notes. A typical conversation:

> Agent alice: "Find Zhang San's orders that have not shipped yet, and add a note to A2026001: customer confirmed by phone that it will ship this afternoon."

Requirements and constraints:

| Area | Requirement |
|-|-|
| Data access | Access the database only through the internal order data service; the AI assistant never receives connection strings or executes raw SQL |
| Query scope | Query orders by customer, order number, or status; read-only by default; return at most 50 rows |
| Write capability | Allow appending support notes (`OrderNote`); enable order status updates in later phases only as needed |
| User identity | Each agent uses a separate API key bound server-side to the corresponding user (`alice`, etc.) and role (`SupportAgent`) |
| Permission isolation | Non-agent identities such as report bots are read-only; sensitive writes are limited to controlled roles or dedicated deployments |
| Safety controls | Writes are disabled by default; the AI must confirm with the user before writes; writes are auditable to the specific agent |
| Extensibility | Agents use MCP; operations/troubleshooting can use `liteorm-cli`; both share the same gateway and authentication protocol |

## 2. Data Model and Sample Data

Order and note entities:

```csharp
using LiteOrm;

[Table("Orders")]
public class Order
{
    [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
    public long Id { get; set; }

    [Column("OrderNo")]
    public string OrderNo { get; set; } = string.Empty;

    [Column("CustomerName")]
    public string CustomerName { get; set; } = string.Empty;

    [Column("Status")]
    public string Status { get; set; } = "Pending";

    [Column("Amount")]
    public decimal Amount { get; set; }

    [Column("CreatedAt")]
    public DateTime CreatedAt { get; set; }
}

[Table("OrderNotes")]
public class OrderNote
{
    [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
    public long Id { get; set; }

    [Column("OrderNo")]
    public string OrderNo { get; set; } = string.Empty;

    [Column("Content")]
    public string Content { get; set; } = string.Empty;

    [Column("CreatedAt")]
    public DateTime CreatedAt { get; set; }
}
```

Sample data (`Orders`):

| Id | OrderNo | CustomerName | Status | Amount | CreatedAt |
|-|-|-|-|-|-|
| 1 | A2026001 | Zhang San | Pending | 268.00 | 2026-12-15 10:20:00 |
| 2 | A2026002 | Zhang San | Shipped | 99.00 | 2026-12-14 16:05:00 |
| 3 | A2026003 | Li Si | Pending | 520.00 | 2026-12-16 09:10:00 |

## 3. Server Configuration (SupportDataServer)

The order data service runs as a standalone process, exposing an MCP Streamable HTTP endpoint `/mcp` and a remote gateway endpoint `/api/remote/invoke`:

```csharp
using LiteOrm;
using LiteOrm.Common;
using LiteOrm.DependencyInjection;
using LiteOrm.Mcp;
using LiteOrm.Remote.Server;
using LiteOrm.Service;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;
using System.Security.Principal;

var builder = WebApplication.CreateBuilder(args);

// Configure data sources/entity mapping as usual; only MCP and authentication parts are shown here
builder.Services.AddHttpContextAccessor();
builder.Host.RegisterLiteOrm(options =>
{
    options.Assemblies = new[] { typeof(Order).Assembly };
    options.RegisterUserContext<HttpUserContext>();
});

// Sample API key → agent binding (store only key hashes and support revocation/rotation in production)
var apiKeys = new Dictionary<string, (string UserName, string[] Roles)>
{
    ["alice-agent-key"] = ("alice", new[] { "SupportAgent" }),
    ["carol-supervisor-key"] = ("carol", new[] { "SupportSupervisor" }),
    ["report-bot-key"] = ("report-bot", new[] { "ReportBot" }),
};

ClaimsPrincipal? ResolveApiKey(string apiKey)
{
    if (!apiKeys.TryGetValue(apiKey, out var user)) return null;
    var claims = new[] { new Claim(ClaimTypes.NameIdentifier, user.UserName), new Claim(ClaimTypes.Name, user.UserName) }
        .Concat(user.Roles.Select(role => new Claim(ClaimTypes.Role, role)));
    return new ClaimsPrincipal(new ClaimsIdentity(claims, "LiteOrm"));
}

builder.Services.AddRemoteServer(options =>
{
    options.Assemblies = new[] { typeof(ILiteOrmMcpGateway).Assembly };
    options.Authentication.ApiKeyHeader = "X-Api-Key";
    options.Authentication.ValidateApiKey = (apiKey, _) => ValueTask.FromResult(ResolveApiKey(apiKey));
    // If agents also sign in via username/password on a web portal, configure ValidateCredentials to return the same principal
});

builder.Services.AddLiteOrmMcpGateway(options =>
{
    options.Assemblies = new[] { typeof(Order).Assembly };
    options.EntityTypes = new[] { typeof(Order), typeof(OrderNote) };
    options.MaxRows = 50;
    // This phase enables writes (insert) only: keep read-only tools and liteorm_insert, deny update/delete/update-where and service invocation;
    // keep ToolFilter = null (the default) for strict read-only mode
    options.ToolFilter = name => name != "liteorm_update" && name != "liteorm_delete"
        && name != "liteorm_update_where" && name != "liteorm_service_invoke";
    options.Instructions =
        "You are an after-sales data assistant. Before querying, call liteorm_list_entities / liteorm_describe_entity to confirm entities and fields; "
        + "always validate filters with liteorm_validate_expr; "
        + "before any write (insert/update/delete/update-where), restate the change and obtain explicit confirmation from the agent; "
        + "never modify order amounts or delete orders; if the current user lacks permission, stop and ask to contact a supervisor.";
});

var app = builder.Build();

// Unified authentication: validates X-Api-Key / Authorization: Bearer and populates HttpContext.User
app.UseRemoteAuthentication();

// Allow only support agents/supervisors on business endpoints; expose ReportBot through a separate read-only instance
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/mcp") ||
        context.Request.Path.StartsWithSegments("/api/remote/invoke"))
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        if (!context.User.IsInRole("SupportAgent") && !context.User.IsInRole("SupportSupervisor"))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
    }
    await next();
});

app.MapLiteOrmMcp("/mcp");          // Used by the customer service AI assistant over HTTP MCP
app.MapRemoteInvokeEndpoint();      // Used by operations CLI / remote calls
app.Run();

public sealed class HttpUserContext : IUserContext
{
    private readonly IHttpContextAccessor _accessor;
    public HttpUserContext(IHttpContextAccessor accessor) => _accessor = accessor;
    public IPrincipal? UserPrincipal => _accessor.HttpContext?.User;
}
```

Notes:

- In the example, agent/supervisor identities carry `SupportAgent` / `SupportSupervisor` roles, while the `report-bot-key` identity (`ReportBot`) receives 403 on business endpoints. If the report bot needs queries, deploy a separate read-only instance with the default `ToolFilter = null` that accepts only `ReportBot`.
- If production requires "AI may add notes only, never modify order amount/status or delete orders", do not rely only on prompts: use `ToolFilter` to allow only the required tools (the example only allows `liteorm_insert`), or split read-only and controlled-write instances, or expose controlled business service methods; grant database accounts only the necessary permissions. `ToolFilter` guards all read, write, and service-invocation gateway methods by static tool name only; it is not field-level authorization and does not provide per-request user/role authorization.
- `LiteOrmMcpOptions.Instructions` carries the business rules delivered during `initialize`, helping the AI follow "inspect schema first, validate filters first, confirm before writes, never modify amounts or delete orders"; the server provides concise guidance by default, which can be overridden or disabled by setting it to `null`.

## 4. AI Client Configuration

The agent desktop creates an MCP connection per signed-in agent and sends that agent's API key in the `X-Api-Key` header (do not share one key across agents):

```json
{
  "mcpServers": {
    "support-data": {
      "type": "streamable-http",
      "url": "https://support-data.internal/mcp",
      "headers": {
        "X-Api-Key": "<current agent's API key>"
      }
    }
  }
}
```

If the desktop client can only use local stdio MCP and cannot reach the internal HTTP endpoint directly, proxy through the CLI and pass the agent's API key:

```json
{
  "mcpServers": {
    "support-data": {
      "command": "liteorm-cli",
      "args": [
        "mcp", "serve",
        "--remote", "https://support-data.internal",
        "--api-key", "<current agent's API key>",
        "--allow-write"
      ]
    }
  }
}
```

> Write tools require `--allow-write` on the CLI side and the server `ToolFilter` to allow the corresponding tools. For lookup-only assistants, remove `--allow-write` and keep the server `ToolFilter = null` (the default read-only mode).

## 5. Example Conversation and Tool Calls

Below is a typical tool call sequence after agent alice starts a request (HTTP MCP with `X-Api-Key: alice-agent-key`).

### 5.1 Step 1: Discover Entities and Confirm Schema

```json
// tools/call: liteorm_list_entities
{ "keyword": "Order" }
```

The summary returns `Order` and `OrderNote` (with `tableName`, `primaryKeyColumns`, etc.). The AI then calls `liteorm_describe_entity` to confirm queryable/writable fields on `Order` instead of guessing column names.

### 5.2 Step 2: Validate the Query Filter

The agent says: "Find Zhang San's orders that have not shipped yet." The AI turns the intent into Expr JSON (accepted as a JSON object or a JSON string) and calls `liteorm_validate_expr`:

```json
// tools/call: liteorm_validate_expr
{
  "entity": "Order",
  "expr": "{\"&\":[{\"==\":[{\"#\":\"CustomerName\"},{\"@\":\"张三\"}]},{\"==\":[{\"#\":\"Status\"},{\"@\":\"Pending\"}]}]}"
}
```

A `{ "valid": true, "exprType": "..." }` result only means the syntax/structure is valid (this tool does not validate column/property names); the AI must still verify `columns[].propertyName` via `liteorm_describe_entity` before executing the query. If the syntax/structure is invalid, `valid=false` and `error` are returned, and the AI must correct it rather than guessing a query.

### 5.3 Step 3: Execute the Read-only Query

```json
// tools/call: liteorm_query
{
  "entity": "Order",
  "filter": "{\"&\":[{\"==\":[{\"#\":\"CustomerName\"},{\"@\":\"张三\"}]},{\"==\":[{\"#\":\"Status\"},{\"@\":\"Pending\"}]}]}",
  "orderBy": "CreatedAt:desc",
  "take": 5,
  "includeTotal": true
}
```

Example response:

```json
{
  "items": [
    {
      "id": 1,
      "orderNo": "A2026001",
      "customerName": "张三",
      "status": "Pending",
      "amount": 268.00,
      "createdAt": "2026-12-15T10:20:00"
    }
  ],
  "count": 1,
  "total": 1,
  "skip": 0,
  "take": 5
}
```

The AI summarizes the result for the agent and notes that only one pending order was found.

### 5.4 Step 4: Add a Support Note After Confirmation

The agent confirms: "Add a note to A2026001: customer confirmed by phone that it ships this afternoon." The AI restates the order number and note content, obtains confirmation, and calls the write tool:

```json
// tools/call: liteorm_insert
{
  "entity": "OrderNote",
  "data": {
    "orderNo": "A2026001",
    "content": "Customer confirmed by phone that it ships this afternoon",
    "createdAt": "2026-12-17T10:30:00"
  }
}
```

It returns `{ "success": true, "entity": { "id": 101, "orderNo": "A2026001", ... } }`. The server emits write audit logs through the optional `ILoggerFactory` (tool name, target entity, result, elapsed time) and can correlate the operator identity via `HttpContext.User` (production projects can use `IRemoteInvocationInterceptor` or business services for full auditing).

### 5.5 Equivalent Operations/Troubleshooting Commands (CLI)

Operations or technical support can verify query results in a terminal using the same API key:

```bash
export LITEORM_REMOTE=https://support-data.internal
export LITEORM_API_KEY=alice-agent-key

liteorm-cli entity list --keyword Order
liteorm-cli entity describe Order
liteorm-cli expr validate --entity Order \
  --expr '{"&":[{"==":[{"#":"CustomerName"},{"@":"Zhang San"}]},{"==":[{"#":"Status"},{"@":"Pending"}]}]}'
liteorm-cli data query --entity Order \
  --filter '{"&":[{"==":[{"#":"CustomerName"},{"@":"Zhang San"}]},{"==":[{"#":"Status"},{"@":"Pending"}]}]}' \
  --order-by "CreatedAt:desc" --take 5 --include-total

# When the server ToolFilter allows writes and a note is needed:
liteorm-cli data insert --entity OrderNote \
  --data '{"orderNo":"A2026001","content":"Customer confirmed by phone that it ships this afternoon","createdAt":"2026-12-17T10:30:00"}' \
  --allow-write
```

The CLI reads `LITEORM_API_KEY` by default (sent in the `X-Api-Key` header). With `--api-key-login` or `--username/--password`, it signs in first for a Bearer ticket; see [CLI Guide](../advanced-topics/cli.en.md).

## 6. Notes and Production Guidance

1. **Schema first, then query**: the AI must call `liteorm_list_entities` / `liteorm_describe_entity`, then `liteorm_validate_expr`, before querying. Do not let the AI guess table or column names from natural language; `liteorm_validate_expr` only validates syntax/structure and entity existence (not column names), reporting invalid JSON/operators via `valid=false`; verify column names against `columns[].propertyName` from `liteorm_describe_entity`. Invalid `orderBy` fields return a tool error listing available fields.
2. **Confirm writes**: `ToolFilter` / `--allow-write` are tool-level capability switches, not user confirmation. The assistant should restate the target and content and obtain explicit agent confirmation before `insert/update/delete/update-where`; `delete` requires a primary key or filter.
3. **User identity and permissions**: each agent has an independent API key, and the server binds a `ClaimsPrincipal` via `ValidateApiKey`; `UseRemoteAuthentication()` writes it to `HttpContext.User`, and `HttpUserContext` forwards it to `[ServicePermission]` and other service-layer checks. Custom service permissions are fail-closed: when `[ServicePermission]` is declared and not `AllowAnonymous`, a missing or scope-unavailable `IUserContext` rejects the call, so ensure `HttpUserContext` is registered and the user is authenticated with matching roles. For high-risk scenarios, use separate deployments, role policies, and least-privilege database accounts rather than relying on prompts.
4. **Auditing and field ownership**: in the example, `createdAt` is supplied by the request; if a note must be stamped server-side with the current agent identity (such as `CreatedBy = alice`), fill it in a business service or gateway policy based on `HttpContext.User` instead of trusting AI-supplied usernames. The MCP server emits basic write/service-invocation audit logs through the optional `ILoggerFactory` (tool name, target, result/elapsed time); record `User.Identity.Name`, method, and parameter summaries in `IRemoteInvocationInterceptor` or business services for full auditing.
5. **Data minimization**: keep `MaxRows` reasonable (50 in the example); route report exports through dedicated report APIs or read-only instances instead of letting the AI pull entire tables. Queries should include constraints such as customer, order number, or status.
6. **Credential management**: store only API key hashes, support expiry/revocation/rotation, and never write keys to logs or prompts. Use HTTPS for HTTP endpoints; apply gateway authentication and source restrictions even on internal networks.
7. **Scenario evolution**: when order status updates are needed later, follow the same pattern to allow the required write tools through `ToolFilter` or add controlled business service methods, and split read-only/write instances by role. For general tools and authentication configuration, see [MCP Service](../advanced-topics/mcp.en.md) and [CLI Guide](../advanced-topics/cli.en.md).

## Related Links

- [MCP Service](../advanced-topics/mcp.en.md)
- [CLI Guide](../advanced-topics/cli.en.md)
- [Remote Service (Unified Authentication and Sign-In Protocol)](../advanced-topics/remote-service.en.md)
- [Service Authorization](../di/service-authorization.en.md)
- [Expr Serialization Format](../extensibility/expr-serialization.en.md)
