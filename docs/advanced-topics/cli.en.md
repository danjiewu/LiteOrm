# LiteOrm CLI Guide

`liteorm-cli` is an independent command-line client for LiteOrm. It shares the same gateway contract `ILiteOrmMcpGateway` with the MCP tools, supporting entity/service metadata queries, Expr JSON validation, data reads/writes, and running as an MCP stdio server.

- Multi-target frameworks `net10.0` / `net11.0`, with `IsAotCompatible=true` and `PublishAot=true`; supports NativeAOT publishing directly.
- Does not depend on `LiteOrm.Remote` / Castle DynamicProxy / DI containers; only depends on `LiteOrm.Mcp` (which transitively brings `LiteOrm.Common` + `ModelContextProtocol.Core`).
- Remote calls use a built-in lightweight `HttpClient` and speak the `RemoteInvocationRequest` JSON protocol to `LiteOrm.Remote.Server`.
- For application scenarios and unified authentication examples, see [Data Access for AI Assistants (MCP and CLI)](../typical-applications/mcp-ai-data-access.en.md); for MCP service architecture and protocols, see [MCP Service](./mcp.en.md).

## 1. Build and Run

### 1.1 Run from Source (JIT)

```bash
dotnet run --project LiteOrm.Cli -- --help
```

Or build and run:

```bash
dotnet build LiteOrm.Cli/LiteOrm.Cli.csproj -c Release
```

### 1.2 NativeAOT Publishing

```bash
dotnet publish LiteOrm.Cli/LiteOrm.Cli.csproj -c Release -r win-x64 -f net10.0 --self-contained
```

Use `-f` to choose `net10.0` or `net11.0`. For `net10.0`, the published artifact is located at `LiteOrm.Cli/bin/Release/net10.0/win-x64/publish/liteorm-cli.exe`, a native executable with no JIT runtime dependency. The CLI disables reflection-based JSON serialization (`JsonSerializerIsReflectionEnabledByDefault=false`); remote calls and output use the source-generated `LiteOrmMcpJsonContext` from `LiteOrm.Mcp`.

## 2. Server Setup

The CLI requires a `LiteOrm.Remote.Server` endpoint with the remote gateway enabled:

```csharp
using LiteOrm;
using LiteOrm.Common;
using LiteOrm.Mcp;
using LiteOrm.Remote.Server;
using System.Security.Claims;

builder.Services.AddLiteOrm();
builder.Services.AddRemoteServer(options =>
{
    options.Assemblies = new[] { typeof(ILiteOrmMcpGateway).Assembly };

    // Optional: enable API key / username-password authentication (omit for anonymous access)
    options.Authentication.ValidateApiKey = (apiKey, _) =>
        ValueTask.FromResult(apiKey == "alice-key"
            ? new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, "alice"),
                new Claim(ClaimTypes.Role, "LiteOrmUser"),
            }, "LiteOrm"))
            : null);
    options.Authentication.ValidateCredentials = (credentials, _) =>
        ValueTask.FromResult(credentials.Username == "alice" && credentials.Password == "demo-password"
            ? new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, "alice"),
                new Claim(ClaimTypes.Role, "LiteOrmUser"),
            }, "LiteOrm"))
            : null);
});
builder.Services.AddLiteOrmMcpGateway(options =>
{
    options.Assemblies = new[] { typeof(MyEntity).Assembly };
    options.EntityTypes = new[] { typeof(MyEntity) };
    // Read-only by default (ToolFilter = null, all read tools allowed); for CLI writes or service invocation configure ToolFilter to allow the tools
    // Note: a custom ToolFilter also guards read/write/service-invocation gateway methods, so read tool calls must be allowed by name too
    // e.g. options.ToolFilter = name => true;
});

var app = builder.Build();
app.UseRemoteAuthentication(); // enable unified authentication middleware (no-op when not configured)
app.MapRemoteInvokeEndpoint(); // default: api/remote/invoke, also maps api/remote/signin
app.Run();
```

CLI connection settings:

- `--remote <uri>`: server base address; falls back to the `LITEORM_REMOTE` environment variable.
- `--invoke-path <path>`: remote invocation path, default `api/remote/invoke`.

## 3. Global Options and Exit Codes

| Option | Description |
|-|-|
| `--remote <uri>` | `LiteOrm.Remote.Server` base address; falls back to `LITEORM_REMOTE` |
| `--invoke-path <path>` | Remote invocation path, default `api/remote/invoke` |
| `--api-key <key>` | API key value; falls back to `LITEORM_API_KEY` |
| `--api-key-header <name>` | Header name for `--api-key`, default `X-Api-Key`; falls back to `LITEORM_API_KEY_HEADER` |
| `--api-key-login` | Used with `--api-key`: exchange the API key at the SignIn endpoint for a Bearer ticket instead of sending it directly on every request |
| `--username <name>` | Remote sign-in username; falls back to `LITEORM_USERNAME` |
| `--password <password>` | Remote sign-in password; falls back to `LITEORM_PASSWORD` |
| `--signin-path <path>` | Remote sign-in path, default `api/remote/signin`; falls back to `LITEORM_SIGNIN_PATH` |
| `--header <Name: Value>` | Additional HTTP request header; may be repeated (e.g. `--header "Authorization: Bearer <token>"`) |
| `--allow-write` | Allow write data commands or expose write tools (including `liteorm_service_invoke`) to MCP clients |
| `--help`, `-h` | Show help |
| `--version`, `-v` | Show version |

### 3.1 Authentication

The CLI shares the same lightweight authentication mechanism with `LiteOrm.Remote` and `LiteOrm.Remote.Server`:

- **API Key**: by default `--api-key` is sent directly as a request header (`X-Api-Key`); with `--api-key-login`, it POSTs to `api/remote/signin` (`GrantType.ApiKey`) to obtain a Bearer ticket instead.
- **Username/password**: `--username` + `--password` POST to `api/remote/signin` for a Bearer ticket, then send `Authorization: Bearer <ticket>`.
- **Other schemes**: `--header "Name: Value"` attaches arbitrary headers (Bearer token, Basic, etc.).

```bash
# API key (sent in X-Api-Key by default)
liteorm-cli entity list --remote http://localhost:5000 --api-key "alice-key"

# API key sign-in to obtain a Bearer ticket
liteorm-cli entity list --remote http://localhost:5000 --api-key "alice-key" --api-key-login

# Provide the API key via environment variable (avoids shell history / process arguments)
export LITEORM_API_KEY=alice-key
liteorm-cli entity list --remote http://localhost:5000

# Custom API key header name (matches server RemoteAuthenticationOptions.ApiKeyHeader)
liteorm-cli entity list --remote http://localhost:5000 \
  --api-key "alice-key" --api-key-header X-Custom-Api-Key

# Username/password sign-in (server configures ValidateCredentials; prefer LITEORM_PASSWORD for the password)
liteorm-cli entity list --remote http://localhost:5000 \
  --username alice --password demo-password

# Custom sign-in path (matches RemoteServerOptions.SignInPath)
liteorm-cli entity list --remote http://localhost:5000 \
  --username alice --password demo-password --signin-path "api/custom/signin"

# Arbitrary authentication header (repeatable; for existing Bearer tokens etc.)
liteorm-cli entity list --remote http://localhost:5000 \
  --header "Authorization: Bearer <access-token>"

# The MCP stdio server supports the same options; credentials are used for subsequent remote gateway calls
liteorm-cli mcp serve --remote http://localhost:5000 --api-key "alice-key"
liteorm-cli mcp serve --remote http://localhost:5000 --username alice --password demo-password
```

- `--api-key` and `--username/--password` are mutually exclusive; `--header` can add extra request headers.
- `--header` uses `Name: Value` format, split at the first colon; repeat the option for multiple headers.
- Headers/tickets are only used for remote calls; the CLI does not print API keys, passwords, or tickets in output or logs.
- For server-side authentication configuration (`RemoteAuthenticationOptions.ValidateApiKey` / `ValidateCredentials` + `app.UseRemoteAuthentication()`), see [MCP Service](./mcp.en.md) and [Remote Service](./remote-service.en.md).

Raw SignIn endpoint protocol (shared by the CLI and `LiteOrm.Remote`):

```bash
# Username/password (grantType=0)
curl -s http://localhost:5000/api/remote/signin \
  -H "Content-Type: application/json" \
  -d '{"grantType":0,"username":"alice","password":"demo-password"}'

# API key sign-in (grantType=1, validated by server ValidateApiKey)
curl -s http://localhost:5000/api/remote/signin \
  -H "Content-Type: application/json" \
  -d '{"grantType":1,"apiKey":"alice-key"}'
# On success {"Success":true,"Ticket":"..."}; subsequent requests send Authorization: Bearer <Ticket>
```

| Exit Code | Meaning |
|-|-|
| `0` | Success |
| `1` | Execution error (network, remote service error, entity not found, argument validation failure, etc.) |
| `2` | Usage error (unknown command, missing required option, missing `--remote`, write command without `--allow-write`) |
| `130` | Cancelled by user (CancellationToken) |

Successful results are written as formatted JSON to stdout by default; errors are written to stderr.

## 4. Command Reference

```text
liteorm-cli
├─ entity list            [--keyword <text>] [--data-source <name>]
├─ entity describe <name> [--entity <name>]
├─ entity relations <name> [--entity <name>]
├─ service list           [--keyword <text>]
├─ service describe <name>[--service <name>]
├─ expr validate          --expr <json|@file> [--entity <name>] [--mode query|minimum|any]
├─ data query             --entity <name> [--filter <json|@file>] [--order-by "Field:asc,Other:desc"]
│                         [--skip <n>] [--take <n>] [--table-args a,b] [--include-total]
├─ data query-dynamic     --entity <name> --select-expr <json|@file> [--result-type <type>]
│                         [--table-args a,b] [--include-total]
├─ data count             --entity <name> [--filter <json|@file>] [--table-args a,b]
├─ data get               --entity <name> --id <value|json> [--table-args a,b]
├─ data insert            --entity <name> --data <json|@file> [--table-args a,b] --allow-write
├─ data update            --entity <name> --data <json|@file> [--table-args a,b] --allow-write
├─ data delete            --entity <name> (--id <value> | --filter <json|@file>) [--table-args a,b] --allow-write
├─ data update-where      --entity <name> --update-expr <json|@file> [--table-args a,b] --allow-write
└─ mcp serve              [--allow-write]
```

### 4.1 Metadata Commands

```bash
liteorm-cli entity list --keyword User
liteorm-cli entity list --data-source SQLite
liteorm-cli entity describe User
liteorm-cli entity relations User
liteorm-cli service list --keyword User
liteorm-cli service describe IEntityViewService
```

- `entity describe` displays columns, primary key, identity, timestamp, insertable/updatable columns, joined tables, and table-level indexes.
- `entity relations` displays forward and reverse table relationships (source/target entities and key property mappings).
- `service describe` displays service methods/parameters and permission summaries, supporting generic service names and `[ServiceMethod]` alias rules.

### 4.2 Expr Validation

```bash
liteorm-cli expr validate --entity User --expr '{"==":[{"#":"Name"},{"@":"alice"}]}'
liteorm-cli expr validate --expr @filter.json --mode query
```

- `mode`: `query` (default), `minimum`, `any`.
- Validates expression syntax/structure only; does not generate or execute SQL and does not validate column/property names. When `entity` is provided, it verifies that the entity exists; verify column names against `columns[].propertyName` from `entity describe`.

### 4.3 Data Reads

```bash
liteorm-cli data query --entity User \
  --filter '{">=":[{"#":"Age"},{"@":18}]}' \
  --order-by "Age:desc,Name:asc" --skip 0 --take 10 --include-total

liteorm-cli data count --entity User --filter @filter.json
liteorm-cli data get --entity User --id 1

# Dynamic projection query: omit --result-type to read rows as dictionaries (SearchAsDict)
liteorm-cli data query-dynamic --entity User --select-expr @select.json

# Specify --result-type to read typed projection rows (SearchAs<TResult>)
liteorm-cli data query-dynamic --entity User --select-expr @select.json --result-type MyApp.UserSummary
```

- `--order-by` supports `Field:asc,Other:desc`, `-Field` (descending), and `Field desc`; field names are validated against entity/view properties, and invalid fields return an error listing available fields.
- `--filter` accepts LogicExpr JSON or `@file`; the CLI validates it as a logic expression and rejects non-logic expressions.
- `data query-dynamic` runs dynamic projection queries: `--select-expr <json|@file>` is required and supplies a complete `SelectExpr` JSON; when `--result-type` is omitted, `SearchAsDict` returns rows as dictionaries keyed by column name/alias; when `--result-type <type>` is specified, `SearchAs<TResult>` returns typed projection rows.
- `--id` is parsed as a JSON literal first: `123` → number, `true` → boolean, `[1,"a"]` → composite key array; if parsing fails it is treated as a plain string, so string keys can be passed directly as `--id abc`.
- `take` is capped by the server's `MaxRows` (default 200).
- `--table-args a,b` applies to sharded entities; `tableArgs` is passed through to Common interfaces supporting sharding.

### 4.4 Data Writes

Write operations have two gates:

1. The CLI command must include `--allow-write`;
2. The server must allow the write tools through `ToolFilter` (e.g. `ToolFilter = name => true` or by tool name).

```bash
liteorm-cli data insert --entity User --data '{"name":"alice","age":18}' --allow-write
liteorm-cli data update --entity User --data '{"id":1,"name":"alice2","age":19}' --allow-write
liteorm-cli data delete --entity User --id 1 --allow-write
liteorm-cli data delete --entity User --filter @filter.json --allow-write
liteorm-cli data update-where --entity User --update-expr @update.json --allow-write
```

- `data update` requires the primary key in `--data`.
- `data delete` requires `--id` or `--filter`; unconditional full-table deletion is rejected.
- `--table-args` on `insert` / `update` only applies to entities implementing `IArged`.

### 4.5 Argument Conventions

- All JSON arguments accept inline text or `@path` to read from a file (e.g. `--expr @query.json`).
- Entity JSON uses Web conventions by default (camelCase output, case-insensitive input), with field names matching entity property names.
- Output matches the DTOs returned by MCP tools (camelCase JSON).

## 5. Running as an MCP stdio Server

```bash
liteorm-cli mcp serve --remote http://localhost:5000
# Attach API key (direct or sign-in ticket mode) or username/password when authentication is enabled:
liteorm-cli mcp serve --remote http://localhost:5000 --api-key "alice-key"
liteorm-cli mcp serve --remote http://localhost:5000 --api-key "alice-key" --api-key-login
liteorm-cli mcp serve --remote http://localhost:5000 --username alice --password demo-password
# Enable write tools (the server still needs ToolFilter to allow them):
liteorm-cli mcp serve --remote http://localhost:5000 --allow-write --api-key "alice-key"
```

Example client configuration:

```json
{
  "mcpServers": {
    "liteorm": {
      "command": "liteorm-cli",
      "args": ["mcp", "serve", "--remote", "http://localhost:5000", "--api-key", "alice-key"]
    }
  }
}
```

- stdout carries only MCP JSON-RPC; startup messages and logs go to stderr.
- Without `--allow-write`, only the 10 read-only tools are exposed; with `--allow-write`, all 15 tools (data write tools and `liteorm_service_invoke`) are exposed, and actual calls remain subject to the server's `ToolFilter` (a custom `ToolFilter` also guards read tools; rejected errors contain the tool name and `tool_disabled`).
- The protocol layer is provided by the SDK's `StdioServerTransport`; the server name is `liteorm-cli-mcp`.
- For more MCP tool/resource configuration, see [MCP Service](./mcp.en.md).

## 6. Complete Example

```bash
export LITEORM_REMOTE=http://localhost:5000

# 1. Discover entities and inspect schema
liteorm-cli entity list --keyword User
liteorm-cli entity describe User

# 2. Validate the query filter
liteorm-cli expr validate --entity User --expr '{">=":[{"#":"Age"},{"@":18}]}'

# 3. Query
liteorm-cli data query --entity User \
  --filter '{">=":[{"#":"Age"},{"@":18}]}' \
  --order-by "Age:desc" --take 10 --include-total

# 4. Write (server must allow writes and the command must include --allow-write)
liteorm-cli data insert --entity User --data '{"name":"alice","age":18}' --allow-write
liteorm-cli data get --entity User --id 1
```

## 7. Troubleshooting

| Symptom | Resolution |
|-|-|
| Exit code `2` | Usage error: check `--remote` / `LITEORM_REMOTE`, required options, and whether write commands include `--allow-write` |
| Exit code `1` with entity not found | Run `entity list` first to confirm the entity short name, then `entity describe` |
| Write operation rejected | Confirm the server `ToolFilter` allows the write tool (default `null` is read-only: read tools allowed, write tools and `liteorm_service_invoke` denied) and the CLI has `--allow-write`; a custom `ToolFilter` also guards read tools |
| Tool rejected (`tool_disabled`) | The server's custom `ToolFilter` does not allow that tool name; adjust the server `ToolFilter` using the `liteorm_*` name in the error; `ToolFilter` is static tool-name filtering only and does not provide per-request authorization |
| Result too large (`output_too_large`) | Query/read output exceeds the server `MaxOutputCharacters` (covering all data tools and resource reads); reduce rows/projected columns or adjust the server limit per policy |
| Connection failure / HTTP 401 | Check the server address, `api/remote/invoke` or `--invoke-path`; verify `--api-key`/`LITEORM_API_KEY`, `--username/--password`, `--header`, header name, and sign-in path match the server |
| Sign-in failed (exit code 1) | Wrong username/password or API key, or the server did not configure `Authentication.ValidateCredentials` / `ValidateApiKey`; verify credentials and ensure `UseRemoteAuthentication()` is called before endpoints |
| HTTP 403 | Credentials are valid but the user lacks the required role; check roles in the server principal or authorization policy |
| MCP client receives no response | Confirm `mcp serve` is used, stdout is free of extra logs, and inspect stderr for server errors |

## 8. Project Structure, Implementation, and Tests

### 8.1 Project and Dependency Boundaries

`LiteOrm.Cli` (console program, assembly `liteorm-cli`, multi-target frameworks `net10.0` / `net11.0`, `IsAotCompatible=true`, `PublishAot=true`, `TrimMode=full`, `JsonSerializerIsReflectionEnabledByDefault=false`; references only `LiteOrm.Mcp`, with no `LiteOrm.Remote`, DI, or server host packages):

| File | Responsibility |
|-|-|
| `CliApplication.cs` | Argument parsing, command dispatch, `HttpClient` remote gateway setup, authentication header/sign-in handling, AOT-safe output formatting, and MCP stdio startup (SDK `StdioServerTransport`) |
| `RemoteLiteOrmMcpGateway.cs` | Lightweight `HttpClient`-based remote gateway client: `ILiteOrmMcpGateway` → `RemoteInvocationRequest` JSON protocol (`RequestID`/`ServiceName`/`Method`/`Arguments`), deserializing responses via `LiteOrmMcpJsonContext` |

### 8.2 Remote Gateway Client Implementation

- `RemoteLiteOrmMcpGateway` POSTs `RemoteInvocationRequest` JSON directly, without depending on `LiteOrm.Remote`'s Castle DynamicProxy or `RemoteInvocationRequestConverter`.
- Request arguments and response DTOs use `LiteOrmMcpJsonContext` source-generated serialization/deserialization from `LiteOrm.Mcp` (compatible with PascalCase/camelCase); failures read `RemoteInvocationResponse.Error.Message` and throw `ServiceException`.
- Authentication headers follow the shared protocol: API keys use `RemoteAuthProtocol.SetApiKey` (default `X-Api-Key`); username/password or API key sign-in uses `RemoteAuthProtocol.SignInAsync` + `SetBearerTicket` (`Authorization: Bearer`).
- A `Result` wrapped as `$type/$value` is automatically unwrapped, keeping output consistent with the in-process gateway.

### 8.3 Implementation Details of MCP stdio Mode

- The protocol layer comes from `ModelContextProtocol.Core` transitively via `LiteOrm.Mcp`: the CLI builds `McpServerOptions` through `LiteOrmMcpServerBuilder.Apply` and runs stdio using SDK `StdioServerTransport` and `McpServer.Create(...)`, without referencing `LiteOrm.Remote.Server`.
- Remote calls and output use source-generated `LiteOrmMcpJsonContext` (`JsonSerializerIsReflectionEnabledByDefault=false`), so NativeAOT requires no reflection-based serialization.
- Startup messages go to stderr; stdout carries only MCP JSON-RPC responses.
- The tool list is determined by local `LiteOrmMcpOptions`: without `--allow-write`, only read-only tools are exposed; with `--allow-write`, all 15 tools (including `liteorm_service_invoke`) are exposed, and actual calls remain subject to the server's `ToolFilter` (a custom `ToolFilter` also guards read tools).

### 8.4 Tests and Verification

Tests live in `LiteOrm.Tests/Mcp`:

| Test file | Coverage |
|-|-|
| `McpCliTests.cs` | `--help`/`--version`, missing `--remote`, write command without `--allow-write`; CLI `entity list` and `data insert/query/get/delete` over real HTTP; stdio MCP end-to-end via `StdioClientTransport` launching `liteorm-cli mcp serve`; CLI assembly dependency boundary assertions (no `LiteOrm.Remote`/Castle/DI) |
| `McpApiKeyAuthTests.cs` | API key direct header / ticket sign-in, username/password sign-in, invalid credentials, and CLI authentication usage |

Run MCP / CLI tests:

```bash
dotnet test LiteOrm.Tests/LiteOrm.Tests.csproj -f net11.0 -m:1 --filter "FullyQualifiedName~LiteOrm.Tests.Mcp"
```

## Related Links

- [Data Access for AI Assistants (MCP and CLI)](../typical-applications/mcp-ai-data-access.en.md) (unified authentication, API key / username/password, MCP client examples)
- [MCP Service](./mcp.en.md)
- [Remote Service](./remote-service.en.md)
- [AOT Support](./aot.en.md)
- [Expr Serialization Format](../extensibility/expr-serialization.en.md)
