# LiteOrm.Mcp

[![License](https://img.shields.io/github/license/danjiewu/LiteOrm.svg)](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)
[![GitHub](https://img.shields.io/badge/GitHub-LiteOrm-brightgreen)](https://github.com/danjiewu/LiteOrm)

---

## English Version

`LiteOrm.Mcp` is the **minimal-dependency MCP adapter** for LiteOrm. It exposes LiteOrm entity/service metadata, Expr validation, and Common data access as Model Context Protocol tools and resources through the official SDK.

- **Minimal dependencies**: only `ModelContextProtocol.Core` (`2.4.1`) and `LiteOrm.Common`.
- **No ASP.NET Core / DI / Hosting references**: hosting APIs live in `LiteOrm.Remote.Server` (`ModelContextProtocol.AspNetCore`).
- **NativeAOT friendly**: `IsAotCompatible=true`; contract DTOs use the source-generated `LiteOrmMcpJsonContext`.

### When to Use

- Expose LiteOrm metadata, Expr validation, and entity data operations to AI assistants through MCP.
- Build a standard MCP server over stdio or Streamable HTTP without hand-writing JSON-RPC or protocol schemas.
- Keep the MCP adapter package small and independent from ASP.NET Core hosting.

### Requirements

- **.NET 8.0 / 10.0 / 11.0**
- **Dependencies**: `ModelContextProtocol.Core 2.4.1`, `LiteOrm.Common`
- **For hosting HTTP / stdio endpoints**, also install `LiteOrm.Remote.Server` (`AddLiteOrmMcp`, `AddLiteOrmMcpGateway`, `MapLiteOrmMcp`, `RunStdioAsync`).
- **For CLI access**, use `LiteOrm.Cli` (`liteorm-cli mcp serve --remote <uri>`).

### Installation

```bash
dotnet add package LiteOrm.Mcp
# Hosting extensions for ASP.NET Core / stdio:
dotnet add package LiteOrm.Remote.Server
```

### Quick Start

In-process ASP.NET Core (Streamable HTTP):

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
    // Read-only by default (ToolFilter = null); configure ToolFilter when writes are needed:
    // options.ToolFilter = name => name != "liteorm_delete";
    options.MaxRows = 200;
});

var app = builder.Build();
app.MapLiteOrmMcp("/mcp"); // SDK Streamable HTTP (stateless mode)
app.Run();
```

Remote gateway mode (CLI / stdio MCP clients connect to `LiteOrm.Remote.Server`):

```csharp
builder.Services.AddLiteOrm();
builder.Services.AddRemoteServer();
builder.Services.AddLiteOrmMcpGateway(options =>
{
    options.Assemblies = new[] { typeof(MyEntity).Assembly };
    options.EntityTypes = new[] { typeof(MyEntity) };
    // Read-only by default (ToolFilter = null); set ToolFilter when writes are needed
    options.ToolFilter = null;
});

var app = builder.Build();
app.MapRemoteInvokeEndpoint(); // default: api/remote/invoke
app.Run();
```

For custom stdio hosts built directly on `ModelContextProtocol.Core`, use `LiteOrmMcpServerBuilder.Apply(serverOptions, gateway, options, services)` to attach LiteOrm tool/resource handlers to `McpServerOptions`; pass a host `IServiceProvider` (optional) so custom tools/resources can resolve services via `context.Services`.

### Tools and Resources

All built-in tools call `ILiteOrmMcpGateway` and return `content[0].text` (formatted JSON), `structuredContent`, and `isError`. Tool failures return `isError = true` with `content[0].text` as the error `message` and `structuredContent` as a `McpToolError { errorCode, message, hint?, field? }` (`invalid_argument` / `not_found` / `forbidden` / `operation_not_allowed` / `internal_error`).

| Group | Tools |
|-|-|
| Metadata (read-only) | `liteorm_list_entities` (includes `skipped[]` for entities whose metadata could not be read), `liteorm_describe_entity`, `liteorm_describe_entity_relations`, `liteorm_list_services`, `liteorm_describe_service` |
| Expr validation | `liteorm_validate_expr` (`mode`: `query` default / `minimum` / `any`; validates syntax/structure only, not column names) |
| Data (read-only) | `liteorm_query` (validates `orderBy` fields against entity/view properties), `liteorm_query_dynamic`, `liteorm_count`, `liteorm_get` |
| Data (write, gated) | `liteorm_insert`, `liteorm_update`, `liteorm_delete`, `liteorm_update_where` |
| Custom service invocation (gated) | `liteorm_service_invoke` (service + method + arguments; honors fail-closed `[ServicePermission]` and `[ArgumentOut]`) |

Resources (6 built-in: 3 exact + 3 templates): `liteorm://entities`, `liteorm://services`, `liteorm://expr-format` (`text/plain`, minimal Expr examples), `liteorm://entities/{entity}`, `liteorm://relations/{entity}`, `liteorm://services/{service}`.

Custom tools/resources can be registered through `LiteOrmMcpOptions.Tools` / `Resources` (or `AddTool` / `AddResource`); same-named definitions override built-ins.

### Options (`LiteOrmMcpOptions`)

| Option | Default | Description |
|-|-|-|
| `ServerName` | `liteorm-mcp` | MCP `serverInfo.name` |
| `ServerVersion` | Assembly version | MCP `serverInfo.version` |
| `Instructions` | built-in concise guidance | `initialize.instructions` returned to clients; can be overridden or set to `null` to disable |
| `Assemblies` | caller assemblies | Assemblies scanned for `[Table]` / `[Service]` |
| `EntityTypes` | none | Explicit entity types to avoid full assembly scanning |
| `EntityFilter` | none | `Func<Type, bool>` entity filter; applies to scanning, `EntityTypes`, and name resolution |
| `ServiceFilter` | none | `Func<Type, bool>` service interface filter (generic interfaces passed as generic type definitions) |
| `MethodFilter` | none | `Func<MethodInfo, bool>` service method filter, applied after `[ServiceMethod(IsService = false)]` |
| `ToolFilter` | `null` | `Func<string, bool>?` tool filter deciding by tool name whether a tool is exposed and callable; `null` is read-only (allows built-in read-only tools and custom tools, denies built-in write tools and `liteorm_service_invoke`); shared by tool exposure and gateway write/service-invocation guards |
| `Tools` | empty | Custom tool definitions (`LiteOrmMcpToolDefinition`); add via `AddTool`; same-name tools override built-ins |
| `Resources` | empty | Custom resource definitions (`LiteOrmMcpResourceDefinition`); add via `AddResource`; same-name resources override built-ins |
| `MaxRows` | `200` | Maximum rows returned per query (also bounds `liteorm_query_dynamic`) |
| `MaxSelectItems` | `64` | Maximum select items in a dynamic query `SelectExpr` |
| `MaxOutputCharacters` | `1000000` | Maximum serialized `items` JSON length for dynamic queries |
| `JsonSerializerOptions` | Web/camelCase + `LiteOrmMcpJsonContext` | Entity/result JSON options; default keeps JIT reflection resolver for arbitrary entity types |

### Filtering

Control the MCP exposure scope without adding markers to entities or services:

```csharp
builder.Services.AddLiteOrmMcp(options =>
{
    options.Assemblies = new[] { typeof(Order).Assembly };
    options.EntityFilter = type => type == typeof(Order) || type == typeof(OrderNote);
    options.ServiceFilter = type => type.Namespace == "Support.Services";
    options.MethodFilter = method => method.Name is "GetOrder" or "ListOrders";
});
```

Filtered-out entities/services/methods are absent from catalog/schema tools and data access. When a delegate is `null`, no filtering is applied.

Tool exposure and gateway write/service-invocation guards share `ToolFilter`:

```csharp
builder.Services.AddLiteOrmMcp(options =>
{
    options.Assemblies = new[] { typeof(Order).Assembly };
    options.ToolFilter = name => name is not ("liteorm_update" or "liteorm_delete" or "liteorm_update_where" or "liteorm_service_invoke"); // read-only tools + insert
});
```

`ToolFilter = null` is the read-only default; the CLI's `--allow-write` maps to `ToolFilter = _ => true` in the local stdio host (there is no separate service-invoke switch).

### Extending Tools and Resources

Register custom tools/resources via `Tools` / `Resources` or `AddTool` / `AddResource`; same-name definitions override built-ins. Handlers can resolve host DI services through `context.Services` (host services are passed by `AddLiteOrmMcp` and `RunStdioAsync`):

```csharp
using System.Text.Json.Nodes;

builder.Services.AddLiteOrmMcp(options =>
{
    options.AddTool(new LiteOrmMcpToolDefinition
    {
        Name = "custom_echo",
        Description = "Echo via a host service",
        InputSchema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["name"] = new JsonObject { ["type"] = "string" } },
            ["required"] = new JsonArray("name"),
        },
        Handler = async (ctx, ct) =>
        {
            var service = ctx.Services!.GetRequiredService<IMyService>();
            return await service.EchoAsync(ctx.Arguments.RequireString("name"), ct);
        },
    });
    options.AddResource(new LiteOrmMcpResourceDefinition
    {
        Uri = "custom://info/{name}",
        Name = "info",
        Handler = (ctx, _) => ValueTask.FromResult<object?>(new JsonObject { ["name"] = ctx.Variables["name"] }),
    });
});
```

`LiteOrmMcpToolDefinition` has `Name` / `Description` / `InputSchema` (`JsonObject`) / `Handler`; `LiteOrmMcpResourceDefinition` has `Uri` (supports `{var}` templates) / `Name` / `Title` / `Description` / `MimeType` / `Handler`. Contexts are `LiteOrmMcpToolContext` (`Arguments` / `Services` / `CancellationToken`) and `LiteOrmMcpResourceContext` (`Uri` / `Variables` / `Services`). `ILiteOrmMcpGateway` can still be replaced or wrapped in DI.

### Security and Authentication

- **Read-only by default**: `ToolFilter = null` hides the four data write tools and `liteorm_service_invoke` and rejects gateway calls; custom service invocation enforces fail-closed `[ServicePermission]` rules (missing or scope-unavailable `IUserContext` is rejected).
- **Structured errors**: tool failures return `isError = true` with `McpToolError { errorCode, message, hint?, field? }`; `liteorm_validate_expr` validates syntax/structure only (not column names), and `orderBy` fields are validated against entity/view properties.
- **Audit logging**: write operations and `liteorm_service_invoke` emit audit logs (tool, target, result/elapsed) through the optional `ILoggerFactory`.
- **No raw SQL**: only structured Expr validation and Common service interfaces; no SQL execution/preview.
- **Delete protection**: `liteorm_delete` requires `id` or `filter`; `update_where` requires a full `UpdateExpr`.
- **Dynamic resultType hardening**: `liteorm_query_dynamic` only supports internal basic scalar types in `resultType` (aliases/`System.*`/CLR names); other values fall back to `SearchAsDict` dictionary rows; scalar projections require exactly one selected column; dynamic results are bounded by `MaxRows`, `MaxSelectItems`, and `MaxOutputCharacters` (exceeding returns an error instead of truncating).
- **Optional unified authentication**: configure `RemoteServerOptions.Authentication.ValidateApiKey` / `ValidateCredentials` (API key or username/password) and call `app.UseRemoteAuthentication()`. `LiteOrm.Remote`, `LiteOrm.Cli`, and MCP clients share the same requests headers/sign-in protocol.

### NativeAOT and Trimming

- `LiteOrm.Mcp` has `IsAotCompatible=true`; DTO serialization uses source-generated `LiteOrmMcpJsonContext` (no reflection required under AOT).
- `LiteOrm.Remote.Server` still relies on runtime reflection for entity/service scanning and gateway dispatch (JIT server); provide `Assemblies` / `EntityTypes` and preserve metadata when trimming.
- `LiteOrm.Cli` is a multi-target `net10.0` / `net11.0` executable and supports NativeAOT publishing.

---

## 中文版本

`LiteOrm.Mcp` 是 LiteOrm 的**最小依赖 MCP 适配包**，基于官方 Model Context Protocol SDK，将 LiteOrm 的实体/服务元数据、Expr 校验与 Common 数据访问能力暴露为 MCP 工具与资源。

- **最小依赖**：仅依赖 `ModelContextProtocol.Core`（`2.4.1`）与 `LiteOrm.Common`。
- **无 ASP.NET Core / DI / Hosting 依赖**：HTTP/stdio 宿主扩展位于 `LiteOrm.Remote.Server`（引用 `ModelContextProtocol.AspNetCore`）。
- **NativeAOT 友好**：启用 `IsAotCompatible=true`，契约 DTO 使用源生成 `LiteOrmMcpJsonContext`。

### 适用场景

- 将 LiteOrm 实体/服务元数据、Expr 校验与数据访问能力通过 MCP 暴露给 AI 助手；
- 使用标准协议快速提供 stdio 或 Streamable HTTP MCP 服务，无需手写 JSON-RPC 或协议 Schema；
- 希望 MCP 适配层保持轻量，不强制依赖 ASP.NET Core 宿主。

### 环境要求

- **.NET 8.0 / 10.0 / 11.0**
- **依赖库**：`ModelContextProtocol.Core 2.4.1`、`LiteOrm.Common`
- **宿主端点**（HTTP/stdio）需配合 `LiteOrm.Remote.Server` 使用（`AddLiteOrmMcp` / `AddLiteOrmMcpGateway` / `MapLiteOrmMcp` / `RunStdioAsync`）；
- **CLI 访问**可使用 `LiteOrm.Cli`（`liteorm-cli mcp serve --remote <uri>`）。

### 安装

```bash
dotnet add package LiteOrm.Mcp
# 如需 ASP.NET Core / stdio 宿主扩展：
dotnet add package LiteOrm.Remote.Server
```

### 快速入门

进程内嵌入 ASP.NET Core（Streamable HTTP）：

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
    // 默认只读（ToolFilter 为 null）；需要写入时配置 ToolFilter，例如：
    // options.ToolFilter = name => name != "liteorm_delete";
    options.MaxRows = 200;
});

var app = builder.Build();
app.MapLiteOrmMcp("/mcp"); // SDK Streamable HTTP（无状态模式）
app.Run();
```

远程网关模式（供 CLI / stdio MCP 客户端通过 HTTP 访问）：

```csharp
builder.Services.AddLiteOrm();
builder.Services.AddRemoteServer();
builder.Services.AddLiteOrmMcpGateway(options =>
{
    options.Assemblies = new[] { typeof(MyEntity).Assembly };
    options.EntityTypes = new[] { typeof(MyEntity) };
    // 默认只读（ToolFilter 为 null）；需要写入时配置 ToolFilter
    options.ToolFilter = null;
});

var app = builder.Build();
app.MapRemoteInvokeEndpoint(); // 默认 api/remote/invoke
app.Run();
```

自建基于 `ModelContextProtocol.Core` 的 stdio 宿主时，可调用 `LiteOrmMcpServerBuilder.Apply(serverOptions, gateway, options, services)` 把 LiteOrm 工具/资源处理器注册到 `McpServerOptions`；可选传入宿主 `IServiceProvider`，供自定义工具/资源通过 `context.Services` 解析业务服务。

### 工具与资源

所有内置工具通过 `ILiteOrmMcpGateway` 调用，返回 `content[0].text`（格式化 JSON）、`structuredContent` 与 `isError`。工具执行失败时 `isError = true`，`content[0].text` 为错误 `message`，`structuredContent` 为 `McpToolError { errorCode, message, hint?, field? }`（`invalid_argument` / `not_found` / `forbidden` / `operation_not_allowed` / `internal_error`）。

| 分组 | 工具 |
|-|-|
| 元数据（只读） | `liteorm_list_entities`（含元数据读取失败被跳过的 `skipped[]`）、`liteorm_describe_entity`、`liteorm_describe_entity_relations`、`liteorm_list_services`、`liteorm_describe_service` |
| Expr 校验 | `liteorm_validate_expr`（`mode`：`query` 默认 / `minimum` / `any`；只校验语法/结构，不校验列名） |
| 数据（只读） | `liteorm_query`（校验 `orderBy` 字段名）、`liteorm_query_dynamic`、`liteorm_count`、`liteorm_get` |
| 数据（写操作，受门控） | `liteorm_insert`、`liteorm_update`、`liteorm_delete`、`liteorm_update_where` |
| 自定义服务调用（受门控） | `liteorm_service_invoke`（服务名 + 方法 + 参数；支持 fail-closed 的 `[ServicePermission]` 与 `[ArgumentOut]`） |

资源（内置 6 个：3 个精确资源 + 3 个模板）：`liteorm://entities`、`liteorm://services`、`liteorm://expr-format`（`text/plain`，极简 Expr 示例）、`liteorm://entities/{entity}`、`liteorm://relations/{entity}`、`liteorm://services/{service}`。

可通过 `LiteOrmMcpOptions.Tools` / `Resources`（或 `AddTool` / `AddResource`）注册自定义工具与资源，同名定义覆盖内置定义。

### 配置项（`LiteOrmMcpOptions`）

| 选项 | 默认值 | 说明 |
|-|-|-|
| `ServerName` | `liteorm-mcp` | MCP `serverInfo.name` |
| `ServerVersion` | 程序集版本 | MCP `serverInfo.version` |
| `Instructions` | 内置精简引导说明 | 返回给客户端的 `initialize.instructions`；可覆盖，设为 `null` 关闭 |
| `Assemblies` | 调用方程序集 | 扫描 `[Table]` / `[Service]` 的程序集 |
| `EntityTypes` | 无 | 显式指定实体类型，避免全程序集扫描 |
| `EntityFilter` | 无 | `Func<Type, bool>` 实体筛选委托；作用于扫描、`EntityTypes` 与名称解析 |
| `ServiceFilter` | 无 | `Func<Type, bool>` 服务接口筛选委托（泛型接口以泛型类型定义传入） |
| `MethodFilter` | 无 | `Func<MethodInfo, bool>` 服务方法筛选委托，在 `[ServiceMethod(IsService = false)]` 之后应用 |
| `ToolFilter` | `null` | `Func<string, bool>?` 工具筛选委托：按工具名决定是否暴露与允许调用；`null` 时只读（放行内置只读工具与自定义工具，拒绝内置写工具和 `liteorm_service_invoke`）；工具暴露与网关写操作/服务调用守卫共用该判断 |
| `Tools` | 空集合 | 自定义工具定义集合（`LiteOrmMcpToolDefinition`），可用 `AddTool` 添加；同名工具覆盖内置工具 |
| `Resources` | 空集合 | 自定义资源定义集合（`LiteOrmMcpResourceDefinition`），可用 `AddResource` 添加；同名资源覆盖内置资源 |
| `MaxRows` | `200` | 单次查询最大返回行数上限（同样约束 `liteorm_query_dynamic`） |
| `MaxSelectItems` | `64` | 动态查询 `SelectExpr` 允许的最大投影项数量 |
| `MaxOutputCharacters` | `1000000` | 动态查询结果 `items` 序列化 JSON 的最大字符数 |
| `JsonSerializerOptions` | Web/camelCase + `LiteOrmMcpJsonContext` | 实体与结果 JSON 选项；默认保留 JIT 反射解析器以支持任意实体类型 |

### 筛选机制

无需在实体/服务上添加额外标记即可控制 MCP 暴露范围：

```csharp
builder.Services.AddLiteOrmMcp(options =>
{
    options.Assemblies = new[] { typeof(Order).Assembly };
    options.EntityFilter = type => type == typeof(Order) || type == typeof(OrderNote);
    options.ServiceFilter = type => type.Namespace == "Support.Services";
    options.MethodFilter = method => method.Name is "GetOrder" or "ListOrders";
});
```

被筛除的实体/服务/方法不会出现在目录/结构工具中，也无法通过数据工具访问；委托为 `null` 时不过滤。

工具暴露与网关写操作/服务调用守卫共用 `ToolFilter`：

```csharp
builder.Services.AddLiteOrmMcp(options =>
{
    options.Assemblies = new[] { typeof(Order).Assembly };
    options.ToolFilter = name => name is not ("liteorm_update" or "liteorm_delete" or "liteorm_update_where" or "liteorm_service_invoke"); // 保留只读工具 + insert
});
```

`ToolFilter = null` 为默认只读策略；CLI 的 `--allow-write` 等价于在本机 stdio 宿主中设置 `ToolFilter = _ => true`（没有单独的 service-invoke 开关）。

### 扩展工具与资源

通过 `Tools` / `Resources` 或 `AddTool` / `AddResource` 注册自定义工具/资源，同名定义覆盖内置定义；处理器可通过 `context.Services` 解析宿主 DI 服务（`AddLiteOrmMcp` 与 `RunStdioAsync` 会传入宿主服务）：

```csharp
using System.Text.Json.Nodes;

builder.Services.AddLiteOrmMcp(options =>
{
    options.AddTool(new LiteOrmMcpToolDefinition
    {
        Name = "custom_echo",
        Description = "Echo via a host service",
        InputSchema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["name"] = new JsonObject { ["type"] = "string" } },
            ["required"] = new JsonArray("name"),
        },
        Handler = async (ctx, ct) =>
        {
            var service = ctx.Services!.GetRequiredService<IMyService>();
            return await service.EchoAsync(ctx.Arguments.RequireString("name"), ct);
        },
    });
    options.AddResource(new LiteOrmMcpResourceDefinition
    {
        Uri = "custom://info/{name}",
        Name = "info",
        Handler = (ctx, _) => ValueTask.FromResult<object?>(new JsonObject { ["name"] = ctx.Variables["name"] }),
    });
});
```

`LiteOrmMcpToolDefinition` 含 `Name` / `Description` / `InputSchema`（`JsonObject`）/ `Handler`；`LiteOrmMcpResourceDefinition` 含 `Uri`（支持 `{var}` 模板）/ `Name` / `Title` / `Description` / `MimeType` / `Handler`；上下文为 `LiteOrmMcpToolContext`（`Arguments` / `Services` / `CancellationToken`）与 `LiteOrmMcpResourceContext`（`Uri` / `Variables` / `Services`）。`ILiteOrmMcpGateway` 仍可在 DI 中替换或包装。

### 安全与鉴权

- **默认只读**：`ToolFilter = null` 时隐藏 4 个数据写工具与 `liteorm_service_invoke`，对应网关方法也会拒绝调用；自定义服务调用按 fail-closed 的 `[ServicePermission]` 校验权限（未注册或作用域不可用 `IUserContext` 时拒绝）；
- **结构化错误**：工具失败返回 `isError = true` 与 `McpToolError { errorCode, message, hint?, field? }`；`liteorm_validate_expr` 只校验语法/结构（不校验列名），`orderBy` 字段会按实体/视图属性校验；
- **审计日志**：写操作与 `liteorm_service_invoke` 通过可选 `ILoggerFactory` 输出审计日志（工具名、目标、结果/耗时）；
- **不执行原始 SQL**：仅提供 Expr 校验与 Common 服务接口数据访问，不提供 SQL 执行/预览；
- **删除保护**：`liteorm_delete` 必须提供 `id` 或 `filter`；`liteorm_update_where` 必须提供完整 `UpdateExpr`；
- **动态 `resultType` 加固**：`liteorm_query_dynamic` 的 `resultType` 仅支持内部基础标量类型（别名/`System.*`/CLR 全名），其他值回退 `SearchAsDict` 字典行；标量投影要求恰好一列；动态结果受 `MaxRows`、`MaxSelectItems`、`MaxOutputCharacters` 约束（超限返回错误而不截断）；
- **可选统一鉴权**：在 `LiteOrm.Remote.Server` 中配置 `RemoteServerOptions.Authentication.ValidateApiKey` / `ValidateCredentials`（API Key 或用户名密码）并调用 `app.UseRemoteAuthentication()`；`LiteOrm.Remote`、`LiteOrm.Cli` 与 MCP 客户端共用同一套请求头/登录协议。

### NativeAOT 与裁剪

- `LiteOrm.Mcp` 已启用 `IsAotCompatible=true`，DTO 序列化使用源生成 `LiteOrmMcpJsonContext`，AOT 下不依赖反射；
- `LiteOrm.Remote.Server` 的实体/服务扫描与网关分发仍依赖运行时反射（服务端按 JIT 部署），裁剪时请显式提供 `Assemblies` / `EntityTypes` 并保留相关元数据；
- `LiteOrm.Cli` 为 `net10.0` / `net11.0` 多目标可执行程序，支持 NativeAOT 发布。

---

## 相关资源 / Resources

- [LiteOrm 主仓库 / Main Repository](https://github.com/danjiewu/LiteOrm)
- [MCP 服务文档 / MCP Service Docs](https://github.com/danjiewu/LiteOrm/blob/master/docs/advanced-topics/mcp.md)
- [MCP English Docs](https://github.com/danjiewu/LiteOrm/blob/master/docs/advanced-topics/mcp.en.md)
- [售后客服 AI 助手场景 / Customer Service AI Assistant Scenario](https://github.com/danjiewu/LiteOrm/blob/master/docs/typical-applications/mcp-ai-data-access.md)
- [服务器宿主包 / Server Host Package: LiteOrm.Remote.Server](https://www.nuget.org/packages/LiteOrm.Remote.Server)
- [CLI 包 / CLI: LiteOrm.Cli](https://github.com/danjiewu/LiteOrm/tree/master/LiteOrm.Cli)

## License

[MIT License](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)
