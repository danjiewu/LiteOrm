# LiteOrm MCP 与 CLI 指令集及 MCP 服务扩展设计

> 本文档描述基于 LiteOrm 架构特性设计的一套 MCP（Model Context Protocol）工具集、CLI 指令集，以及对应的 MCP 服务扩展实现（`LiteOrm.Mcp` 与 `LiteOrm.Cli` 项目）。

## 1. 背景与目标

LiteOrm 的核心能力由五部分构成：属性驱动的实体/表元数据、Expr 表达式树与表达式校验、Common 服务接口与分表/分页、`[Service]` 服务层与远程调用协议。  
这些能力都具有良好的“结构化入口”，适合直接暴露给 AI 助手与自动化脚本，而不需要引入额外的 SQL 文本解析或绕过 ORM 的安全层。

设计目标：

1. **协议复用**：MCP 工具内核与 CLI 统一基于一个网关契约 `ILiteOrmMcpGateway`，进程内直接复用 LiteOrm 的 `TableInfoProvider` / `ExprValidator` / `IEntityViewService<T>` / `IEntityService<T>`；远程模式复用 `LiteOrm.Remote` + `LiteOrm.Remote.Server` 的现有 `RemoteInvocationRequest` 分发链路。
2. **指令集与架构对齐**：工具与命令按 LiteOrm 领域划分为 **元数据 / Expr 校验 / 运行期数据访问** 三组，命名稳定、入参使用 LiteOrm 原生 Expr JSON 与实体名，不重复发明查询 DSL。
3. **默认安全**：写操作默认关闭（隐藏写工具 + 网关拒绝执行双重门控）；不提供任意 SQL 执行或 SQL 预览；`delete` 必须给出主键或过滤条件；查询行数由 `MaxRows` 限制。
4. **双传输宿主**：MCP 服务扩展同时支持 **stdio**（本地子进程，供桌面 AI 客户端）与 **Streamable HTTP**（挂载到 ASP.NET Core 宿主），并内置轻量 JSON-RPC 2.0 / MCP 协议层，不引入额外第三方依赖。
5. **独立 CLI**：`liteorm-cli` 与 MCP 工具一一对应，经远程网关访问 `LiteOrm.Remote.Server`；也可通过 `mcp serve` 作为 stdio MCP 服务端运行。

## 2. LiteOrm 架构特性与能力映射

| LiteOrm 架构特性 | 关键类型 / 机制 | 暴露的 MCP 工具 / CLI 能力 |
|-|-|-|
| 属性驱动元数据 | `[Table]`、`TableAttribute.DataSource`、`TableInfoProvider`、`TableDefinition`、`ColumnDefinition`、`TableView.JoinedTables` | `liteorm_list_entities`、`liteorm_describe_entity`、resources `liteorm://entities` |
| 服务层与权限声明 | `[Service]`、`[ServiceMethod(MethodName/IsService)]`、`[ServicePermission]`、`ServicePermissionAttribute` | `liteorm_list_services`、`liteorm_describe_service`、resources `liteorm://services` |
| Expr 表达式与 JSON 序列化 | `Expr`、`LogicExpr`、`UpdateExpr`、`ExprJsonConverter`（简洁/正常模式）、`ExprValidator` | `liteorm_validate_expr`（`ExprValidator.CreateQueryOnly/CreateMinimum`） |
| Common 服务接口与分页/分表 | `IEntityViewService<T>`、`IEntityService<T>`、`tableArgs`、`Section(skip,take)`、`OrderByExpr` | `liteorm_query`、`liteorm_count`、`liteorm_get`、`liteorm_insert`、`liteorm_update`、`liteorm_delete`、`liteorm_update_where` |
| 远程调用协议 | `LiteOrm.Remote`（`IRemoteServiceTransport` / `HttpRemoteServiceTransport`）、`LiteOrm.Remote.Server`（`RemoteServiceDispatcher`、`MapRemoteInvokeEndpoint`） | 网关 `ILiteOrmMcpGateway` 经远程分发器暴露，供 CLI / 远程 MCP 使用 |
| DI 注册 | `AddLiteOrm()`、`IServiceScopeFactory` 按调用创建作用域、`IDataSourceProvider` | `AddLiteOrmMcp()` / `AddLiteOrmMcpGateway()` / `MapLiteOrmMcp()` |

## 3. 总体架构

```text
                 ┌──────────────────────────────┐
                 │  AI Client / MCP Host / CLI  │
                 └──────────────┬───────────────┘
                                │
       ┌────────────────────────┼─────────────────────────────┐
       │ MCP stdio (JSON-RPC)   │  MCP Streamable HTTP POST   │  liteorm-cli 命令
       ▼                        ▼                             ▼
 McpStdioTransport ──────► McpServer ◄── MapLiteOrmMcp   RemoteLiteOrmMcpGateway
                                │                             │ LiteOrm.Remote 传输层
                                ▼                             ▼
                       McpToolRegistry              IRemoteServiceTransport
                       (tools / resources)          (LiteOrm.Remote)
                                │                             │
                                ▼                             ▼
                       ILiteOrmMcpGateway  ◄──── RemoteServiceDispatcher
                                │                    (LiteOrm.Remote.Server)
              ┌─────────────────┴──────────────────┐
              │ 进程内实现：LiteOrmMcpService        │ 远程服务端实现：同一 LiteOrmMcpService
              └─────────────────┬──────────────────┘
                                │ 创建 IServiceScope
        ┌───────────────────────┼────────────────────────────┐
        ▼                       ▼                            ▼
 TableInfoProvider       ExprValidator                IEntityViewService<T> / IEntityService<T>
 (实体 / 服务目录)        (表达式校验)                  (Common 接口 / 会话 / 分表 / 数据库)
```

两条部署链路：

- **进程内嵌入**：`AddLiteOrm()` + `AddLiteOrmMcp(options)` + `MapLiteOrmMcp("/mcp")`（HTTP），或在控制台宿主中 `serviceProvider.RunStdioAsync()`。
- **远程网关**：服务端 `AddLiteOrm()` + `AddRemoteServer()` + `AddLiteOrmMcpGateway(options)`；客户端（`LiteOrm.Cli` 中的 `RemoteLiteOrmMcpGateway`）通过 `LiteOrm.Remote` 的 `IRemoteServiceTransport` 调用 `ILiteOrmMcpGateway`。`liteorm-cli mcp serve --remote <uri>` 即该模式下的 stdio MCP 服务。

## 4. MCP 协议层设计

内置协议层位于 `LiteOrm.Mcp/Protocol`，不依赖第三方 MCP SDK：

| 能力 | 实现 | 说明 |
|-|-|-|
| 协议版本协商 | `initialize` | 支持 `2025-06-18`、`2025-03-26`、`2024-11-05`；未知版本回退到 `2025-06-18` |
| 服务端信息 | `serverInfo` / `instructions` | 来自 `LiteOrmMcpOptions.ServerName` / `ServerVersion` / `Instructions` |
| 能力声明 | `capabilities.tools`、`capabilities.resources` | `listChanged=false`、`resources.subscribe=false` |
| 工具 | `tools/list`、`tools/call` | `inputSchema` 为 JSON Schema；结果返回 `content[].text`（格式化 JSON）与 `structuredContent`（对象）及 `isError` |
| 资源 | `resources/list`、`resources/templates/list`、`resources/read` | `liteorm://entities[/{entity}]`、`liteorm://services[/{service}]` |
| 其他 | `ping`、`notifications/*`、JSON-RPC 批量数组 | 通知与无 `id` 消息不返回响应体 |
| 错误码 | `-32700` 解析错误、`-32600` 非法请求、`-32601` 方法不存在、`-32602` 参数错误（含未知工具）、`-32603` 内部错误 | 工具业务执行错误以 `result.isError=true` 返回，协议错误以 JSON-RPC `error` 返回 |

双传输语义：

- **stdio**（`McpStdioTransport`）：按行读取 UTF-8 JSON（每行一条消息，消息之间不允许内嵌换行），单行写回响应并立即刷新；stdin 关闭即结束循环，日志只允许写 stderr。
- **Streamable HTTP**（`MapLiteOrmMcp`）：无状态模式。`POST` 接收单条或批量 JSON-RPC 消息：请求返回 `200` + `application/json`，仅通知返回 `202 Accepted` 空体，JSON 解析失败返回 `400` + `-32700`；`GET` / `DELETE` 返回 `405 Method Not Allowed`（不提供服务端 SSE 流与会话终止）。

## 5. MCP 指令集（Tools）

命名规范：`liteorm_<domain>_<action>`，domain 为 `list/describe/validate/expr/query/count/get/insert/update/delete` 等语义动作；所有实体入参使用实体短名（也可传全名或类型解析名）。

### 5.1 元数据（Metadata）

| 工具 | 入参 | 返回（关键字段） | 对应 CLI |
|-|-|-|-|
| `liteorm_list_entities` | `keyword?`, `dataSource?` | `entities[]`: `name`, `typeName`, `fullName`, `tableName`, `dataSource`, `columnCount`, `primaryKeyColumns` | `entity list` |
| `liteorm_describe_entity` | `entity` (必填) | `tableName`, `dataSource`, `syncTable`, `columns[]`（`propertyName/columnName/propertyType/dbType/mode/主键/自增/计算列/时间戳/索引/唯一/可空/长度/默认值/HasExpression/HasConstantFilter`）, `primaryKeyColumns`, `identityColumn`, `timestampColumn`, `insertableColumns`, `updatableColumns`, `joins[]` | `entity describe <name>` |
| `liteorm_list_services` | `keyword?` | `services[]`: `name`（`[Service].Name` 或类型名）, `fullName`, `methodCount`, `allowAnonymous`, `allowRoles` | `service list` |
| `liteorm_describe_service` | `service`（支持 `IEntityViewService<User>` 泛型服务名） | `name`, `fullName`, `isGeneric`, `allowAnonymous`, `allowRoles`, `methods[]`（`name` 为 `[ServiceMethod].MethodName` 别名或方法名、`declaredName`, `returnType`, `isAsync`, `parameters[]` 含 `hasOutArgument` / `isCancellationToken`） | `service describe <name>` |


服务方法枚举规则与 `RemoteServiceDispatcher` 保持一致：遍历接口及父接口的公开方法，`[ServiceMethod(IsService = false)]` 排除，`[ServiceMethod(MethodName = "...")]` 覆盖调用名。

### 5.2 Expr

| 工具 | 入参 | 返回 | 对应 CLI |
|-|-|-|-|
| `liteorm_validate_expr` | `expr`（JSON 对象或 JSON 字符串，必填）, `entity?`, `mode?`（`query` 默认 / `minimum` / `any`） | `valid`, `exprType`, `error?` | `expr validate --expr ...` |

约定：

- `expr` 直接使用 LiteOrm Expr 序列化格式，例如：

  ```json
  {"$": "==", "Left": {"#": "Name"}, "Right": {"@": "alice"}}
  ```

  `{"#":"Name"}` 为属性引用，`{"@": value}` 为值变量，`{"$and":[...]}` 为逻辑与。
- 该工具仅反序列化并按 `mode` 校验表达式，不生成或执行 SQL。

### 5.3 运行期数据访问

| 工具 | 写操作 | 入参 | 返回 | 对应 CLI |
|-|-|-|-|-|
| `liteorm_query` | 否 | `entity`（必填）, `filter?`（LogicExpr JSON）, `orderBy?`（`[{field, descending?}]` 或 `"Age:desc,Name"`）, `skip?`, `take?`, `tableArgs?`, `includeTotal?` | `items`（camelCase 实体数组）, `count`, `total?`, `skip`, `take` | `data query` |
| `liteorm_count` | 否 | `entity`（必填）, `filter?`, `tableArgs?` | `count` | `data count` |
| `liteorm_get` | 否 | `entity`（必填）, `id`（单主键标量或复合主键数组，必填）, `tableArgs?` | `found`, `entity?` | `data get` |
| `liteorm_insert` | **是** | `entity`（必填）, `data`（实体 JSON 对象，必填）, `tableArgs?` | `success`, `entity`（含回写自增主键） | `data insert` |
| `liteorm_update` | **是** | `entity`（必填）, `data`（包含主键的实体 JSON，必填）, `tableArgs?` | `success` | `data update` |
| `liteorm_delete` | **是** | `entity`（必填）, `id?` 或 `filter?`（至少一个） | `success`, `affected` | `data delete` |
| `liteorm_update_where` | **是** | `entity`（必填）, `updateExpr`（UpdateExpr JSON，必填）, `tableArgs?` | `affected` | `data update-where` |

运行期语义：

- **分页**：`skip` 默认 0；`take` 未传取 `LiteOrmMcpOptions.MaxRows`（默认 200），传入值超过 `MaxRows` 时截断到上限。
- **分表**：`tableArgs` 透传到 Common 接口的 `IEntityViewService<T>.Search/Count/SearchOne/GetObject` 与 `IEntityService.DeleteID/DeleteAll/UpdateAll`；`insert`/`update` 仅当实体实现 `IArged` 时按其 `TableArgs` 分表。
- **过滤条件**：`filter` 反序列化为 `LogicExpr`；`orderBy` 转换为 `OrderByItemExpr`；查询表达式按 `Expr.From(type) → Where(filter) → OrderBy(...) → Section(skip, take)` 组合后交由 `IEntityViewService<T>.Search` 执行。
- **写操作门控（双重）**：`LiteOrmMcpOptions.EnableWriteOperations` 默认 `false`。关闭时 `tools/list` 不暴露 4 个写工具；即便直接调用网关方法，网关也会抛出 `InvalidOperationException` 拒绝。CLI 侧额外的 `--allow-write` 用于本地显式确认。
- **删除保护**：`liteorm_delete` 未提供 `id` 且未提供 `filter` 时直接拒绝，不执行整表删除。
- **实体 JSON**：默认使用 `JsonSerializerDefaults.Web`（camelCase 输出、大小写不敏感读取），与实体属性名对应；`liteorm_get` 的主键值按主键属性的 CLR 类型反序列化，复合主键按主键列顺序传数组。

### 5.4 MCP Resources

| URI | 内容 |
|-|-|
| `liteorm://entities` | 实体目录摘要（等同 `liteorm_list_entities`） |
| `liteorm://entities/{entity}` | 实体结构（等同 `liteorm_describe_entity`） |
| `liteorm://services` | 服务目录摘要（等同 `liteorm_list_services`） |
| `liteorm://services/{service}` | 服务结构（等同 `liteorm_describe_service`） |

`resources/list` 返回前两个索引资源；`resources/templates/list` 返回两个模板；`resources/read` 按 URI 返回 `contents[0].text`（`application/json`）。资源读取失败（实体不存在等）按 `-32602` 参数错误返回。

## 6. CLI 指令集

可执行文件：`liteorm-cli`（程序集名 `liteorm-cli`；项目 `LiteOrm.Cli`）。所有指令默认输出格式化 JSON 到 stdout，错误写 stderr。

### 6.1 全局选项与退出码

| 选项 | 说明 |
|-|-|
| `--remote <uri>` | `LiteOrm.Remote.Server` 基础地址；未提供时读取环境变量 `LITEORM_REMOTE` |
| `--invoke-path <path>` | 远程调用路径，默认 `api/remote/invoke` |
| `--allow-write` | 允许执行写数据命令，或向 MCP 客户端暴露写工具 |
| `--help`, `-h` | 帮助 |
| `--version`, `-v` | 版本 |

| 退出码 | 含义 |
|-|-|
| `0` | 成功 |
| `1` | 执行错误（网络、远程服务异常、实体不存在、参数校验失败等） |
| `2` | 用法错误（未知命令、缺少必填选项、缺少 `--remote`、写命令未带 `--allow-write`） |
| `130` | 用户取消（CancellationToken） |

### 6.2 命令树

```text
liteorm-cli
├─ entity list            [--keyword <text>] [--data-source <name>]
├─ entity describe <name> [--entity <name>]
├─ service list           [--keyword <text>]
├─ service describe <name>[--service <name>]
├─ expr validate          --expr <json|@file> [--entity <name>] [--mode query|minimum|any]
├─ data query             --entity <name> [--filter <json|@file>] [--order-by "Field:asc,Other:desc"]
│                         [--skip <n>] [--take <n>] [--table-args a,b] [--include-total]
├─ data count             --entity <name> [--filter <json|@file>] [--table-args a,b]
├─ data get               --entity <name> --id <value|json> [--table-args a,b]
├─ data insert            --entity <name> --data <json|@file> [--table-args a,b] [--allow-write]  (table-args 仅对实现 IArged 的实体生效)
├─ data update            --entity <name> --data <json|@file> [--table-args a,b] [--allow-write]  (table-args 仅对实现 IArged 的实体生效)
├─ data delete            --entity <name> (--id <value> | --filter <json|@file>) [--table-args a,b] [--allow-write]
├─ data update-where      --entity <name> --update-expr <json|@file> [--table-args a,b] [--allow-write]
└─ mcp serve              --remote <uri> [--allow-write]
```

参数约定：

- 所有 JSON 入参支持内联文本或 `@path` 从文件读取（如 `--expr @query.json`）。
- `--order-by` 支持 `Field:asc,Other:desc`、`-Field`（降序）、`Field desc`。
- `--id` 的取值优先按 JSON 字面量解析（`123` → 数字、`true` → 布尔、`[1,"a"]` → 数组），解析失败时按普通字符串处理；因此字符串主键可直接写 `--id abc`。
- 写命令需要在 CLI 侧带 `--allow-write`，同时服务端仍需配置 `EnableWriteOperations = true`，两者缺一不可。

示例：

```bash
export LITEORM_REMOTE=http://localhost:5000
liteorm-cli entity list
liteorm-cli entity describe User
liteorm-cli expr validate --entity User --expr '{"$":"==","Left":{"#":"Name"},"Right":{"@":"alice"}}'
liteorm-cli data query --entity User --filter '{"$":">=","Left":{"#":"Age"},"Right":{"@":18}}' --order-by "Age:desc" --take 10 --include-total
liteorm-cli data insert --entity User --data '{"name":"alice","age":18}' --allow-write
```

### 6.3 CLI 作为 MCP stdio 服务

```bash
liteorm-cli mcp serve --remote http://localhost:5000
```

- 启动信息写 stderr，stdout 只输出 MCP JSON-RPC 响应。
- 工具清单由本地 `LiteOrmMcpOptions` 决定：不带 `--allow-write` 时仅暴露只读工具；带 `--allow-write` 时暴露全部 12 个工具，实际写操作仍受服务端 `EnableWriteOperations` 约束。
- MCP 客户端配置示例：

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

## 7. MCP 服务扩展设计

### 7.1 项目与文件结构

`LiteOrm.Mcp`（类库，`net8.0;net10.0;net11.0`，仅引用 `LiteOrm.Common` 与 `FrameworkReference Microsoft.AspNetCore.App`）：

| 文件 | 职责 |
|-|-|
| `LiteOrmMcpOptions.cs` | 选项：`ServerName`、`ServerVersion`、`Instructions`、`Assemblies`、`EntityTypes`、`EnableWriteOperations`、`MaxRows`、`JsonSerializerOptions` |
| `Gateway/McpContracts.cs` | `ILiteOrmMcpGateway` 契约与全部请求/响应 DTO（`[Service(Name = nameof(ILiteOrmMcpGateway))]`、`[ServicePermission(false)]`） |
| `Gateway/LiteOrmMcpCatalog.cs` | 程序集扫描实体（`[Table]`）与服务接口（`[Service]`）；名称解析（短名/全名/属性名/泛型服务名）；服务方法枚举（与分发器一致规则） |
| `Gateway/LiteOrmMcpService.cs` | 进程内网关实现：元数据、Expr 校验、通过 Common `IEntityViewService<T>` / `IEntityService<T>` 的数据访问、写门控 |
| `Protocol/McpServer.cs` | JSON-RPC 2.0 / MCP 消息处理、工具与资源路由、错误码与工具结果构建 |
| `Protocol/McpTool.cs` | 工具描述、入参访问器（字符串/整数/布尔/数组/OrderBy/JSON 值） |
| `Protocol/McpStdioTransport.cs` | stdio 行分隔 JSON 传输 |
| `Tools/LiteOrmMcpTools.cs` | 12 个 MCP 工具的定义、JSON Schema 与调用转发 |
| `LiteOrmMcpExtensions.cs` | `AddLiteOrmMcp`、`AddLiteOrmMcpGateway`、`MapLiteOrmMcp`、`RunStdioAsync` |

`LiteOrm.Cli`（控制台程序，程序集 `liteorm-cli`，`net8.0;net10.0;net11.0`，引用 `LiteOrm.Mcp` 与 `LiteOrm.Remote`）：

| 文件 | 职责 |
|-|-|
| `CliApplication.cs` | 参数解析、命令分发、远程网关构造与 MCP stdio 启动 |
| `RemoteLiteOrmMcpGateway.cs` | 远程网关客户端：`ILiteOrmMcpGateway` → `RemoteInvocationRequest`，依赖 `IRemoteServiceTransport` |

**依赖边界说明**：`LiteOrm.Mcp` 只承担“服务端扩展”职责（MCP 协议、工具、进程内网关、服务端网关契约），仅引用 `LiteOrm.Common`，不引用核心库 `LiteOrm` 与 `LiteOrm.Remote`，不提供 SQL 预览与方言能力；进程内宿主需调用 `AddLiteOrm()` 注册 Common 接口实现（`IEntityViewService<>` / `IEntityService<>`）。远程调用适配器 `RemoteLiteOrmMcpGateway` 是客户端桥接逻辑，放在 `LiteOrm.Cli` 中，使嵌入式服务端宿主引入 `LiteOrm.Mcp` 时不会连带引入 Remote 客户端及其传输/代理依赖。若后续需要供第三方复用远程 MCP 客户端，可再从 CLI 抽离为独立可选包 `LiteOrm.Mcp.Remote`。

### 7.2 DI 与宿主扩展 API

```csharp
// 1) 进程内嵌入（ASP.NET Core，Streamable HTTP）
builder.Services.AddLiteOrm();
builder.Services.AddLiteOrmMcp(options =>
{
    options.Assemblies = new[] { typeof(MyEntity).Assembly };
    options.EntityTypes = new[] { typeof(MyEntity) };
    options.EnableWriteOperations = false; // 默认只读
    options.MaxRows = 200;
});
var app = builder.Build();
app.MapLiteOrmMcp("/mcp");

// 2) 远程网关服务端（配合 LiteOrm.Remote.Server）
builder.Services.AddLiteOrm();
builder.Services.AddRemoteServer();
builder.Services.AddLiteOrmMcpGateway(options =>
{
    options.Assemblies = new[] { typeof(MyEntity).Assembly };
    options.EnableWriteOperations = true;
});
app.MapRemoteInvokeEndpoint(); // 默认 api/remote/invoke

// 3) 控制台 stdio 宿主（进程内模式）
var provider = services.BuildServiceProvider();
await provider.RunStdioAsync();
```

`AddLiteOrmMcpGateway` 会额外执行 `TypeResolverHelper.Register(nameof(ILiteOrmMcpGateway), typeof(ILiteOrmMcpGateway))`，确保 `RemoteServiceDispatcher` 的 `ITypeNameResolver` 能按服务名解析网关接口；同时将 `LiteOrmMcpService` 注册为单例，每次网关调用内部通过 `IServiceScopeFactory.CreateScope()` 获取 `IEntityViewService<T>` / `IEntityService<T>`，避免跨调用共享会话。

### 7.3 网关契约与远程传输

`ILiteOrmMcpGateway` 的每个方法对应一个工具能力，方法名唯一（无重载），每个方法接收单一请求 DTO 与可选的 `CancellationToken`，返回响应 DTO 的 `Task<T>`：

- 远程分发器按方法名即可唯一定位；`RemoteInvocationRequestConverter` 自动过滤 `CancellationToken` 参数，调用参数数组只包含 DTO，`RemoteServiceDispatcher` 在调用时注入服务端 `CancellationToken`。
- 请求/响应 DTO 仅使用基本类型、`List<T>`、`string[]` 与 `JsonElement`；Expr 以 JSON 字符串（`FilterJson`、`ExprJson`、`UpdateExprJson`）传输，避免远程序列化层再次解析 Expr 类型信息。
- 客户端适配器 `RemoteLiteOrmMcpGateway`（位于 `LiteOrm.Cli`）通过 `IRemoteServiceTransport.InvokeAsync` 发送请求；失败时读取 `RemoteInvocationResponse.Error.Message` 并抛出 `ServiceException`；响应 `Result` 为 `JsonElement` 时按 DTO 反序列化（PascalCase/camelCase 均兼容）。
- 实体与查询结果 JSON 在网关服务端用 `LiteOrmMcpOptions.JsonSerializerOptions`（默认 Web/camelCase）生成 `JsonElement`，因此进程内与远程两条链路返回内容一致。

### 7.4 安全设计

| 风险 | 控制措施 |
|-|-|
| 误改数据 | `EnableWriteOperations` 默认 `false`：工具不暴露 + 网关方法拒绝执行；CLI 额外要求 `--allow-write` |
| 误删全表 | `delete` 必须提供 `id` 或 `filter`；`update_where` 必须提供完整 `UpdateExpr` |
| SQL 注入 | 不提供原始 SQL 执行与 SQL 预览；数据访问通过参数化 Expr 经 Common 服务接口执行 |
| 结果过大 | `MaxRows` 限制单次查询行数 |
| 远程调用鉴权 | 网关接口标记 `[ServicePermission(false)]`（需登录）；远程服务端可继续使用 `IRemoteInvocationInterceptor`、`IUserContext`、传输层 HTTPS/凭据（`ICredentialsResolver`） |
| 本地 stdio | 依赖操作系统进程边界/文件权限；不要在子进程参数中明文传递长期凭据 |
| HTTP 端点 | 无状态、无会话；建议仅在受信内网或反向代理鉴权后暴露 `/mcp`；`GET`/`DELETE` 返回 405 |

### 7.5 AOT 与裁剪注意事项

- 实体/服务扫描、服务方法枚举与网关反射调用依赖运行时反射，当前 `LiteOrm.Mcp` 未声明 AOT 兼容。
- 在 NativeAOT / 强裁剪宿主中建议显式设置 `EntityTypes` / `Assemblies`，并保留实体与服务接口的元数据；或仅在 JIT 环境部署 MCP 扩展，生产业务库继续使用 LiteOrm 的源生成 AOT 路径。
- DTO 序列化当前使用反射式 `System.Text.Json`；后续可为契约 DTO 增加 `JsonSerializerContext` 源生成上下文。

## 8. 测试与验证

测试位于 `LiteOrm.Tests/Mcp`：

| 测试文件 | 覆盖内容 |
|-|-|
| `McpTestHost.cs` | 隔离的临时 SQLite 文件数据库、`AddLiteOrm` + `AddLiteOrmMcp` 宿主与 JSON-RPC 调用辅助 |
| `McpProtocolTests.cs` | initialize 版本协商与能力、ping、tools/list 写工具过滤与 schema、未知方法/未知工具/非法请求错误码、通知与批量消息、stdio 传输（含解析错误）、resources 列表/模板/读取 |
| `McpToolTests.cs` | 实体列表与过滤、实体结构（列/主键/自增/可写列）、服务列表与结构（含 `[ServiceMethod]` 别名/隐藏方法/泛型服务名）、Expr 校验、insert → query/count/get → update → update-where → delete 全流程、写禁用与参数错误处理、程序集不引用核心库断言 |
| `McpRemoteGatewayTests.cs` | 回环 `IRemoteServiceTransport` 经 `RemoteServiceDispatcher` 验证元数据/Expr 校验/数据 CRUD/错误传播的 JSON 协议往返；远程网关驱动 `McpServer` 的工具与资源；远程与进程内结果一致性 |
| `McpHttpTestServer.cs` + `McpHttpEndpointTests.cs` | Kestrel 临时端口挂载 `MapLiteOrmMcp` 与 `MapRemoteInvokeEndpoint`；验证 HTTP POST、202 通知、tools/call、GET 405、解析错误 400 |
| `McpCliTests.cs` | `--help` / `--version`、缺少 `--remote`、写命令缺少 `--allow-write`；经真实 HTTP 调用远程网关验证 CLI `entity list`、`data insert/query/get/delete` |

运行命令：

```bash
dotnet test LiteOrm.Tests/LiteOrm.Tests.csproj -f net11.0 -m:1 --filter "FullyQualifiedName~LiteOrm.Tests.Mcp"
```

## 9. 扩展与演进

- **Prompts 能力**：可在 `McpServer` 增加 `prompts/list` / `prompts/get`，预置如“根据实体结构生成 Expr 查询”“排查慢查询 SQL”等模板。
- **服务调用工具**：增加 `liteorm_service_invoke`（服务名 + 方法 + 参数），复用 `RemoteServiceDispatcher` 的调用规则，并通过 `EnableWriteOperations` 与 `[ServicePermission]` 控制。
- **投影与聚合查询**：在 `liteorm_query` 中增加 `selectExpr`（SelectExpr JSON）或 `columns`，由 `ObjectViewDAO<T>.SearchAs` 返回投影结果。
- **更多远程能力**：`RemoteLiteOrmMcpGateway` 仅依赖 `IRemoteServiceTransport`，可替换为自定义传输（如 gRPC/命名管道）或增加流式推送；需要供多客户端复用时，可从 `LiteOrm.Cli` 抽离为独立包 `LiteOrm.Mcp.Remote`。
- **HTTP 增强**：按需支持 `Mcp-Session-Id` 会话、SSE 流式响应、Origin 校验与内置认证策略。
- **打包**：将 `LiteOrm.Mcp` 作为独立 NuGet 包发布，将 `LiteOrm.Cli` 配置为 .NET 全局工具（`dotnet tool install`）。
