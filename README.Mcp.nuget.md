# LiteOrm.Mcp

[![License](https://img.shields.io/github/license/danjiewu/LiteOrm.svg)](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)
[![GitHub](https://img.shields.io/badge/GitHub-LiteOrm-brightgreen)](https://github.com/danjiewu/LiteOrm)

---

## English Version

`LiteOrm.Mcp` is a minimal-dependency MCP adapter that exposes LiteOrm entity/service metadata, Expr validation, and data access as MCP tools and resources.

- Minimal dependencies: `ModelContextProtocol.Core` and `LiteOrm.Common`; no ASP.NET Core / DI references.
- NativeAOT-friendly contract DTOs via `LiteOrmMcpJsonContext`.
- Hosting APIs (`AddLiteOrmMcp`, `MapLiteOrmMcp`, remote gateway, stdio) live in `LiteOrm.Remote.Server`.

### Installation

```bash
dotnet add package LiteOrm.Mcp
# Hosting for ASP.NET Core / stdio / remote gateway:
dotnet add package LiteOrm.Remote.Server
```

### Quick Start

```csharp
builder.Services.AddLiteOrm();
builder.Services.AddLiteOrmMcp(options =>
{
    options.EntityTypes = new[] { typeof(MyEntity) };
    // Read-only by default; configure ToolFilter to enable writes or service invocation.
    // options.ToolFilter = name => name is not ("liteorm_delete" or "liteorm_service_invoke");
});
var app = builder.Build();
app.MapLiteOrmMcp("/mcp");
```

### Included

- **Tools**: entity/service metadata and relation discovery, Expr syntax validation, online skill discovery/retrieval (`liteorm_list_skills` / `liteorm_get_skill`), queries/count/get, and gated write tools (`insert`, `update`, `delete`, `update_where`, `liteorm_service_invoke`). `ToolFilter` defaults to read-only and guards all read/write/service gateway methods (static tool-name filtering only); `liteorm_service_invoke` enforces `[ServicePermission]` via `IUserContext` and supports `[ArgumentOut]`.
- **Resources**: `liteorm://entities`, `liteorm://services`, `liteorm://skills`, `liteorm://expr-format`, and entity/relations/service/skill templates, with the same `MaxOutputCharacters` limit.
- **Skills**: built-in basic skill `liteorm-basic` covering schema discovery, Expr validation, querying, and safe write/service usage; discover via `liteorm://skills` and fetch content via `liteorm://skills/{name}` or `liteorm_get_skill`.
- **Extensible**: add or override tools/resources/skills via `LiteOrmMcpOptions.AddTool` / `AddResource` / `AddSkill`; register middleware-style interceptors via `AddInterceptor` / `ILiteOrmMcpInterceptor` (options or DI) to intercept list, tool call, and resource read requests (argument/result rewriting, short-circuit, auditing); handlers and interceptors receive a per-call scoped host `IServiceProvider` (async DI scope created and disposed per call).
- **Safe by default**: structured `McpToolError` responses (`errorCode`/`message`/`hint`/`field`, including `tool_disabled` and `output_too_large`), catalog-whitelisted name resolution (`UseGlobalType` off by default), audit logs for writes/service calls, positive-validated `MaxRows` / `MaxSelectItems` / `MaxOutputCharacters` limits, no raw SQL execution.

### Documentation

- [MCP Service Docs](https://github.com/danjiewu/LiteOrm/blob/master/docs/advanced-topics/mcp.en.md)
- [GitHub Repository](https://github.com/danjiewu/LiteOrm)
- [Server Package: LiteOrm.Remote.Server](https://www.nuget.org/packages/LiteOrm.Remote.Server)

### License

[MIT License](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)

---

## 中文版本

`LiteOrm.Mcp` 是最小依赖的 MCP 适配包，将 LiteOrm 的实体/服务元数据、Expr 校验与数据访问能力暴露为 MCP 工具和资源。

- 最小依赖：仅 `ModelContextProtocol.Core` 与 `LiteOrm.Common`，不引用 ASP.NET Core / DI。
- 契约 DTO 使用 `LiteOrmMcpJsonContext` 源生成，兼容 NativeAOT。
- HTTP/stdio 宿主扩展（`AddLiteOrmMcp`、`MapLiteOrmMcp`、远程网关、`RunStdioAsync`）位于 `LiteOrm.Remote.Server`。

### 安装

```bash
dotnet add package LiteOrm.Mcp
# 如需 ASP.NET Core / stdio / 远程网关宿主：
dotnet add package LiteOrm.Remote.Server
```

### 快速入门

```csharp
builder.Services.AddLiteOrm();
builder.Services.AddLiteOrmMcp(options =>
{
    options.EntityTypes = new[] { typeof(MyEntity) };
    // 默认只读；需要写入或调用服务时配置 ToolFilter。
    // options.ToolFilter = name => name is not ("liteorm_delete" or "liteorm_service_invoke");
});
var app = builder.Build();
app.MapLiteOrmMcp("/mcp");
```

### 包含能力

- **工具**：实体/服务元数据与关联发现、Expr 语法校验、在线技能列表与读取（`liteorm_list_skills` / `liteorm_get_skill`）、查询/计数/按主键读取，以及受筛选门控的写工具（`insert`、`update`、`delete`、`update_where`、`liteorm_service_invoke`）。`ToolFilter` 默认只读，且统一守卫所有读/写/服务调用网关方法（仅静态按工具名筛选）；`liteorm_service_invoke` 通过 `IUserContext` 做 `[ServicePermission]` 校验并支持 `[ArgumentOut]` 输出。
- **资源**：`liteorm://entities`、`liteorm://services`、`liteorm://skills`、`liteorm://expr-format`，以及实体/关联/服务/技能模板；资源读取同样受 `MaxOutputCharacters` 限制。
- **技能**：内置基础技能 `liteorm-basic`，覆盖实体结构发现、Expr 校验、查询流程与写工具/服务调用安全约定；可通过 `liteorm://skills` 发现、通过 `liteorm://skills/{name}` 或 `liteorm_get_skill` 获取内容。
- **可扩展**：通过 `LiteOrmMcpOptions.AddTool` / `AddResource` / `AddSkill` 添加或覆盖工具、资源与技能；通过 `AddInterceptor` / `ILiteOrmMcpInterceptor`（选项或 DI）注册中间件式拦截器，拦截列表、工具调用与资源读取（参数/结果改写、短路、审计）；处理器与拦截器均可访问当前调用作用域的宿主 `IServiceProvider`（每次调用创建并释放独立异步 DI 作用域）。
- **默认安全**：结构化 `McpToolError` 错误（`errorCode`/`message`/`hint`/`field`，含 `tool_disabled`、`output_too_large`）、目录白名单名称解析（`UseGlobalType` 默认关闭）、写操作/服务调用审计日志、`MaxRows` / `MaxSelectItems` / `MaxOutputCharacters` 注册时正数校验，不提供原始 SQL 执行。

### 文档与资源

- [MCP 服务文档](https://github.com/danjiewu/LiteOrm/blob/master/docs/advanced-topics/mcp.md)
- [GitHub 仓库](https://github.com/danjiewu/LiteOrm)
- [宿主包：LiteOrm.Remote.Server](https://www.nuget.org/packages/LiteOrm.Remote.Server)

### 开源协议

[MIT 协议](https://github.com/danjiewu/LiteOrm/blob/master/LICENSE)
