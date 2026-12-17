# MCP 服务

LiteOrm 基于官方 Model Context Protocol SDK（`ModelContextProtocol.Core` / `ModelContextProtocol.AspNetCore` `2.4.1`）提供 MCP 服务，将 LiteOrm 的实体/服务元数据、Expr 校验与 Common 数据访问能力暴露给 AI 客户端。

- **`LiteOrm.Mcp`**：契约、工具/资源适配与选项，直接依赖 `ModelContextProtocol.Core` 与 `LiteOrm.Common`，无 ASP.NET Core / DI / Hosting 依赖。
- **`LiteOrm.Remote.Server`**：完整 MCP 宿主与进程内网关实现，引用 `LiteOrm.Mcp` 与 `ModelContextProtocol.AspNetCore`。
- **`LiteOrm.Cli`**：可作为 stdio MCP 服务端运行（`liteorm-cli mcp serve --remote <uri>`），连接远程服务端。
- 完整设计与安全说明见 [MCP 与 CLI 指令集及 MCP 服务扩展设计](../design/mcp-and-cli-commands.md)。

## 一、快速开始

### 1.1 进程内嵌入 ASP.NET Core（Streamable HTTP）

适用于业务服务与 MCP 服务同进程部署：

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
    options.EnableWriteOperations = false; // 默认只读
    options.MaxRows = 200;
});

var app = builder.Build();
app.MapLiteOrmMcp("/mcp"); // SDK Streamable HTTP（无状态模式）
app.Run();
```

`AddLiteOrmMcp` 会注册网关、目录、`LiteOrmMcpService` 与标准 SDK 服务端（`AddMcpServer().WithHttpTransport(Stateless = true)`）；`MapLiteOrmMcp` 委托给 SDK 的 `MapMcp`。

### 1.2 远程网关服务端 + CLI stdio MCP

适用于数据库只在独立服务端暴露、CLI/MCP 进程通过 HTTP 访问的场景：

```csharp
using LiteOrm;
using LiteOrm.Remote.Server;

builder.Services.AddLiteOrm();
builder.Services.AddRemoteServer();
builder.Services.AddLiteOrmMcpGateway(options =>
{
    options.Assemblies = new[] { typeof(MyEntity).Assembly };
    options.EntityTypes = new[] { typeof(MyEntity) };
    options.EnableWriteOperations = false; // 需要写入时显式开启
});

var app = builder.Build();
app.MapRemoteInvokeEndpoint(); // 默认 api/remote/invoke
app.Run();
```

客户端执行：

```bash
liteorm-cli mcp serve --remote http://localhost:5000
# 需要写工具时：
liteorm-cli mcp serve --remote http://localhost:5000 --allow-write
```

### 1.3 控制台进程内 stdio

已通过 `AddLiteOrmMcp` 注册的宿主也可直接用 stdio 运行（stdout 仅输出 MCP JSON-RPC，日志写 stderr）：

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

## 二、MCP 客户端配置

### 2.1 stdio（通过 CLI 连接远程服务端）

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

需要写工具时在 `args` 末尾追加 `--allow-write`；服务端也必须配置 `EnableWriteOperations = true`。

### 2.2 Streamable HTTP

进程内宿主将 `MapLiteOrmMcp` 映射到 `/mcp` 后，客户端端点为 `http://localhost:5000/mcp`（不同 MCP 客户端配置字段可能不同，通常为 `url` 或 `type: "streamable-http"`）。

### 2.3 协议与传输

- 协议由标准 SDK 实现，支持当前规范 `2026-07-28` 并兼容旧版 `initialize` 握手（如 `2025-06-18`）。
- 传输支持 stdio 与 Streamable HTTP（默认无状态）；协议版本协商、请求头校验、解析错误与 HTTP 状态行为以 SDK 实现为准。
- stdio 模式 stdout 仅承载 MCP JSON-RPC，启动日志和错误只能写 stderr。

## 三、工具集

所有工具通过 `ILiteOrmMcpGateway` 调用；工具结果返回 `content[0].text`（格式化 JSON）、`structuredContent`（对象）与 `isError`。

### 3.1 元数据（只读）

| 工具 | 必填参数 | 可选参数 | 返回内容 |
|-|-|-|-|
| `liteorm_list_entities` | 无 | `keyword`, `dataSource` | `[Table]` 实体摘要：短名、类型名、全名、表名、数据源、列数、主键属性名 |
| `liteorm_describe_entity` | `entity` | 无 | 实体表结构：列定义、主键、自增列、时间戳列、可插入/可更新列、关联表 |
| `liteorm_list_services` | 无 | `keyword` | `[Service]` 服务接口摘要：名称、方法数、权限摘要 |
| `liteorm_describe_service` | `service` | 无 | 服务接口方法、参数元数据；支持泛型服务名（如 `IEntityViewService<User>`）与 `[ServiceMethod]` 别名规则 |

### 3.2 Expr 校验

| 工具 | 参数 | 返回 |
|-|-|-|
| `liteorm_validate_expr` | `expr`（必填，JSON 对象或 JSON 字符串）、`entity?`、`mode?`（`query` 默认 / `minimum` / `any`） | `valid`、`exprType`、`error?` |

`expr` 直接使用 LiteOrm Expr 序列化格式：

```json
{"$": "==", "Left": {"#": "Name"}, "Right": {"@": "alice"}}
```

该工具只反序列化并按模式校验表达式，不生成或执行 SQL。

### 3.3 数据访问

| 工具 | 写操作 | 参数 | 返回 |
|-|-|-|-|
| `liteorm_query` | 否 | `entity`（必填）、`filter?`（LogicExpr JSON）、`orderBy?`（`[{field, descending?}]` 或 `"Age:desc,Name"`）、`skip?`、`take?`、`tableArgs?`、`includeTotal?` | `items`、`count`、`total?`、`skip`、`take` |
| `liteorm_count` | 否 | `entity`（必填）、`filter?`、`tableArgs?` | `count` |
| `liteorm_get` | 否 | `entity`（必填）、`id`（单主键标量或复合主键数组，必填）、`tableArgs?` | `found`、`entity?` |
| `liteorm_insert` | **是** | `entity`（必填）、`data`（实体 JSON 对象，必填）、`tableArgs?` | `success`、`entity`（含回写自增主键） |
| `liteorm_update` | **是** | `entity`（必填）、`data`（含主键的实体 JSON，必填）、`tableArgs?` | `success` |
| `liteorm_delete` | **是** | `entity`（必填）、`id` 或 `filter`（至少一个）、`tableArgs?` | `success`、`affected` |
| `liteorm_update_where` | **是** | `entity`（必填）、`updateExpr`（UpdateExpr JSON，必填）、`tableArgs?` | `affected` |

语义约定：

- **分页**：`skip` 默认 0；`take` 未传时取 `MaxRows`（默认 200），超过上限会截断。
- **分表**：`tableArgs` 透传到支持分表的 Common 接口；`insert`/`update` 仅对实现 `IArged` 的实体生效。
- **过滤/排序**：`filter` 反序列化为 `LogicExpr`；`orderBy` 转为 `OrderByItemExpr`，再与分页组合后交给 `IEntityViewService<T>` 执行。
- **写门控**：`EnableWriteOperations` 默认 `false`。关闭时 4 个写工具不会出现在 `tools/list`，网关也会二次拒绝调用。
- **删除保护**：`delete` 未提供 `id` 且未提供 `filter` 时直接拒绝，不执行整表删除。
- **错误返回**：参数/业务错误以 `isError = true` 工具结果返回；未知工具等协议级错误按 SDK JSON-RPC 错误返回。

## 四、资源（Resources）

| URI | 内容 |
|-|-|
| `liteorm://entities` | 实体目录摘要（等同 `liteorm_list_entities`） |
| `liteorm://entities/{entity}` | 实体结构（等同 `liteorm_describe_entity`） |
| `liteorm://services` | 服务目录摘要（等同 `liteorm_list_services`） |
| `liteorm://services/{service}` | 服务结构（等同 `liteorm_describe_service`） |

`resources/list` 返回两个索引资源，`resources/templates/list` 返回两个模板，`resources/read` 返回 `application/json` 文本。

## 五、配置项

`LiteOrmMcpOptions` 主要配置：

| 选项 | 默认值 | 说明 |
|-|-|-|
| `ServerName` | `liteorm-mcp` | MCP `serverInfo.name` |
| `ServerVersion` | `8.2.6` | MCP `serverInfo.version` |
| `Instructions` | 内置引导说明 | 返回给客户端的 `initialize.instructions` |
| `Assemblies` | 调用方程序集 | 扫描 `[Table]` / `[Service]` 的程序集 |
| `EntityTypes` | 无 | 显式指定实体类型，避免全程序集扫描 |
| `EnableWriteOperations` | `false` | 是否暴露并允许 4 个写工具 |
| `MaxRows` | `200` | 单次查询最大返回行数上限 |
| `JsonSerializerOptions` | Web/camelCase + `LiteOrmMcpJsonContext` | 实体与结果 JSON 序列化选项；默认同时保留 JIT 反射解析器以支持任意实体类型 |

NativeAOT 场景如自定义 `JsonSerializerOptions`，请提供自定义 `TypeInfoResolver`/源生成上下文；默认选项已绑定 `LiteOrmMcpJsonContext`，AOT 下不依赖反射序列化。

## 六、安全建议

- 生产默认保持 `EnableWriteOperations = false`；确需写入时仅在受控环境和明确审批下开启，并同时限制数据库账号权限。
- 不提供原始 SQL 执行/SQL 预览；查询与更新均通过 Expr 与 Common 接口执行。
- 网关契约标记 `[ServicePermission(false)]`；远程服务端可结合 `IRemoteInvocationInterceptor`、`IUserContext`、HTTPS 与 `ICredentialsResolver` 做鉴权。
- `/mcp` 端点建议仅在受信网络或反向代理/网关鉴权后暴露，并启用 SDK 认证/授权过滤器与 HTTPS。
- 本地 stdio 模式依赖进程边界；不要在子进程参数或日志中明文传递长期凭据。

## 七、NativeAOT 与裁剪

- `LiteOrm.Mcp` 已启用 `IsAotCompatible=true`，契约 DTO 通过 `LiteOrmMcpJsonContext` 源生成序列化。
- `LiteOrm.Remote.Server` 的实体/服务扫描、服务方法枚举与网关反射调用仍依赖运行时反射，服务端当前按 JIT 部署；需要裁剪时显式提供 `Assemblies` / `EntityTypes` 并保留相关元数据。
- 客户端侧 `LiteOrm.Cli` 为单一 `net10.0` 可执行程序，不依赖 `LiteOrm.Remote`/Castle/DI，支持 NativeAOT 发布，详见 [CLI 使用文档](./cli.md)。

## 相关链接

- [CLI 使用文档](./cli.md)
- [MCP 与 CLI 指令集及 MCP 服务扩展设计](../design/mcp-and-cli-commands.md)
- [远程服务](./remote-service.md)
- [Expr 序列化格式](../extensibility/expr-serialization.md)
- [AOT 支持](./aot.md)
