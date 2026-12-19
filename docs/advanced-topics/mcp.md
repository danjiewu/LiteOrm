# MCP 服务

LiteOrm 基于官方 Model Context Protocol SDK（`ModelContextProtocol.Core` / `ModelContextProtocol.AspNetCore` `2.4.1`）提供 MCP 服务，将 LiteOrm 的实体/服务元数据、Expr 校验与 Common 数据访问能力暴露给 AI 客户端。

- **`LiteOrm.Mcp`**：契约、工具/资源适配与选项，直接依赖 `ModelContextProtocol.Core` 与 `LiteOrm.Common`，无 ASP.NET Core / DI / Hosting 依赖。
- **`LiteOrm.Remote.Server`**：完整 MCP 宿主与进程内网关实现，引用 `LiteOrm.Mcp` 与 `ModelContextProtocol.AspNetCore`。
- **`LiteOrm.Cli`**：可作为 stdio MCP 服务端运行（`liteorm-cli mcp serve --remote <uri>`），连接远程服务端。
- 应用场景、端到端调用示例与统一鉴权见 [AI 助手数据访问（MCP 与 CLI）](../typical-applications/mcp-ai-data-access.md)。
- 架构、宿主扩展 API、测试与演进说明见本文后续章节。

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
    // 默认只读（ToolFilter 为 null 时仅放行只读工具与自定义工具）；
    // 需要写入时显式配置，例如：options.ToolFilter = name => name != "liteorm_delete";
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
    // 默认只读；需要写入时显式配置，例如：options.ToolFilter = _ => true;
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

需要写工具时在 `args` 末尾追加 `--allow-write`；服务端也必须通过 `ToolFilter` 允许对应工具（如 `ToolFilter = _ => true` 或按工具名放行）。CLI 没有单独的 `--allow-service-invoke` 开关，`liteorm_service_invoke` 与写工具同样受 `--allow-write` 与服务端 `ToolFilter` 控制。

### 2.2 Streamable HTTP

进程内宿主将 `MapLiteOrmMcp` 映射到 `/mcp` 后，客户端端点为 `http://localhost:5000/mcp`（不同 MCP 客户端配置字段可能不同，通常为 `url` 或 `type: "streamable-http"`）。

### 2.3 协议与传输

- 协议由标准 SDK 实现，支持当前规范 `2026-07-28` 并兼容旧版 `initialize` 握手（如 `2025-06-18`）。
- 传输支持 stdio 与 Streamable HTTP（默认无状态）；协议版本协商、请求头校验、解析错误与 HTTP 状态行为以 SDK 实现为准。
- stdio 模式 stdout 仅承载 MCP JSON-RPC，启动日志和错误只能写 stderr。

### 2.4 鉴权（HTTP MCP 与远程网关）

鉴权是可选的统一机制，由 `RemoteAuthenticationOptions` 与 `app.UseRemoteAuthentication()` 启用；未配置任何校验委托时保持匿名访问。

```csharp
using LiteOrm.Common;
using LiteOrm.Remote.Server;
using System.Security.Claims;

builder.Services.AddRemoteServer(options =>
{
    options.Assemblies = new[] { typeof(ILiteOrmMcpGateway).Assembly };

    // API Key 校验：可直接放在请求头，也可通过 GrantType.ApiKey 登录换取票据
    options.Authentication.ValidateApiKey = (apiKey, _) =>
        ValueTask.FromResult(apiKey == "alice-key"
            ? new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, "alice"),
                new Claim(ClaimTypes.Role, "LiteOrmUser"),
            }, "LiteOrm"))
            : null);

    // 用户名/密码校验（由委托查库/校验哈希；API Key 登录复用 ValidateApiKey）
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

    // 可选：AllowAnonymous = true 允许匿名访问，携带有效凭据时仍填充 HttpContext.User
    // options.Authentication.AllowAnonymous = true;
});

var app = builder.Build();
app.UseRemoteAuthentication(); // 跳过 SignIn 端点；校验 API Key / Authorization: Bearer 并写入 HttpContext.User
app.MapLiteOrmMcp("/mcp");
```

- 启用鉴权后，除 `SignInPath` 外请求默认要求有效凭据；失败返回 401，`ClaimsPrincipal` 写入 `HttpContext.User`，可供 `IUserContext` 与 `[ServicePermission]` 使用。角色授权可用自定义中间件或业务层 `[ServicePermission(AllowRoles = "...")]`。
- 登录票据由 ASP.NET Core Data Protection 保护（自包含 Claims 与过期时间，`TicketLifetime` 默认 2 小时）；如使用外部 JWT/OIDC，可在宿主中自行验证并写入 `HttpContext.User`，不配置内置鉴权委托即可。
- HTTP MCP 客户端携带 API Key（`X-Api-Key` 头可通过 `ApiKeyHeader` 调整）：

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

  携带登录票据时使用 `Authorization: Bearer <ticket>`。C# SDK 客户端通过 `HttpClientTransportOptions.AdditionalHeaders` 传入对应请求头。
- 原始登录协议：`POST api/remote/signin`，请求体为 `RemoteCredentials`（`grantType` 数字：0=Password 对应 `username`/`password`，1=ApiKey 对应 `apiKey`），成功返回 `{"Success":true,"Ticket":"..."}`，失败返回 401；后续请求携带 `Authorization: Bearer <Ticket>`。`LiteOrm.Remote` 的 `StaticCredentialsResolver`、`LiteOrm.Cli` 的 `--username/--password` 与 `--api-key-login` 均使用该协议。
- 完整服务端/客户端鉴权配置见 [远程服务](./remote-service.md)。

## 三、工具集

所有工具通过 `ILiteOrmMcpGateway` 调用；工具结果返回 `content[0].text`（格式化 JSON）、`structuredContent`（对象）与 `isError`。工具执行失败时 `isError = true`，`content[0].text` 为错误消息 `message`，`structuredContent` 为 `McpToolError` 对象 `{ errorCode, message, hint?, field? }`；`errorCode` 约定为 `invalid_argument`（参数缺失/类型错/JSON 解析，`field` 指向相关参数）、`not_found`、`forbidden`、`tool_disabled`（`ToolFilter` 拒绝）、`output_too_large`（输出超限）、`ambiguous`（方法歧义）、`operation_not_allowed`、`internal_error`。工具入口的 JSON 参数（`filter`、`expr`、`selectExpr`、`updateExpr`、`data`、`arguments` 等）兼容 JSON 对象、数组或 JSON 字符串，服务端统一归一化为 `JsonElement`。

### 3.1 元数据（只读）

| 工具 | 必填参数 | 可选参数 | 返回内容 |
|-|-|-|-|
| `liteorm_list_entities` | 无 | `keyword`, `dataSource` | 按基础实体聚合的 `[Table]` 实体摘要：`entityType`、对应视图类型 `viewType`、`fullName`、表名、数据源、列数、主键属性名；元数据读取失败的实体跳过并记录在 `skipped[]`（`entityType`/`reason`） |
| `liteorm_describe_entity` | `entity` | 无 | 实体表结构（优先基于对应 `viewType`）：`entityType`/`viewType`、列定义、主键、自增列、时间戳列、可插入/可更新列、关联表、表级索引 |
| `liteorm_describe_entity_relations` | `entity` | 无 | 实体正向与反向表关联关系：`entityType`/`viewType`、来源/目标实体与键属性映射 |
| `liteorm_list_services` | 无 | `keyword` | `[Service]` 服务接口摘要：名称、方法数、权限摘要 |
| `liteorm_describe_service` | `service` | 无 | 服务接口方法、参数元数据；支持泛型服务名（如 `IEntityViewService<User>`）与 `[ServiceMethod]` 别名规则 |

关键返回字段：

- `liteorm_list_entities`：`entities[]` 含 `entityType`、`viewType`、`fullName`、`description`、`tableName`、`dataSource`、`columnCount`、`primaryKeyColumns`（不再返回冗余的 `name`、`typeName`）。基础实体与名称以 `View` 结尾（大小写不敏感，前缀与基础实体同名）的视图聚合成一行：`entityType` 为基础实体类型短名（写操作及 `entity` 入参的规范名称），`viewType` 为对应视图类型短名（无对应视图时为 `null`，查询时优先使用）；`keyword` 同时匹配实体名、视图名、全名与表名；元数据读取失败的实体会被跳过并记录在 `skipped[]`（`entityType`/`reason`），同时输出 warning 日志。
- `liteorm_describe_entity`：`entityType`、`viewType`、`fullName`、`description`、`tableName`、`dataSource`、`syncTable`、`columns[]`（`propertyName`/`columnName`/`propertyType`/`description`/`dbType`/`mode`、主键/自增/计算列/时间戳/索引/唯一/可空/长度/默认值、`hasExpression`、`hasConstantFilter`）、`primaryKeyColumns`、`identityColumn`、`timestampColumn`、`insertableColumns`、`updatableColumns`、`joins[]`（含 `description`）、`indexes[]`（表级索引：`name`、`columns[]`、`isUnique`；`name` 为 `null` 时使用默认命名）。存在对应 `viewType` 时，列与关联表元数据基于 `viewType` 解析，`fullName` 为解析后实际 schema 类型的全名；`entity` 入参同时接受 `entityType` 与 `viewType`。
- `liteorm_describe_entity_relations`：`entityType`、`viewType`、`forward[]`、`reverse[]`；每条关联边含 `sourceEntity`、`targetEntity`、`keyPairs[]`（`sourcePropertyName`/`targetPropertyName`）。`forward` 返回当前实体声明的全部关联，`reverse` 返回引用当前实体的关联。
- 查询类工具（`liteorm_query`、`liteorm_query_dynamic`、`liteorm_count`、`liteorm_get`）解析实体或视图名称后优先使用对应的 `viewType`（如 `TestUser` → `TestUserView`），无对应视图时回退到 `entityType`。
- `liteorm_list_services`：`services[]` 含 `name`（`[Service].Name` 或类型名）、`fullName`、`description`、`methodCount`、`allowAnonymous`、`allowRoles`。
- `liteorm_describe_service`：`name`、`fullName`、`description`、`isGeneric`、`allowAnonymous`、`allowRoles`、`methods[]`（`name` 为 `[ServiceMethod].MethodName` 别名或方法名、`declaredName`、`returnType`、`description`、`isAsync`、`parameters[]` 含 `description`/`hasOutArgument`/`isCancellationToken`）。
- 上述 `description` 字段均来自 `System.ComponentModel.DescriptionAttribute`（可标注在实体类、属性、服务接口、方法或参数上），未声明时为 `null`。

服务方法枚举规则与 `RemoteServiceDispatcher` 保持一致：遍历接口及父接口的公开方法，`[ServiceMethod(IsService = false)]` 排除，`[ServiceMethod(MethodName = "...")]` 覆盖调用名。

### 3.2 Expr 校验

| 工具 | 参数 | 返回 |
|-|-|-|
| `liteorm_validate_expr` | `expr`（必填，JSON 对象或 JSON 字符串）、`entity?`、`mode?`（`query` 默认 / `minimum` / `any`） | `valid`、`exprType`、`error?` |

`expr` 直接使用 LiteOrm Expr 序列化格式：

```json
{"==": [{"#": "Name"}, {"@": "alice"}]}
```

该工具只反序列化并按模式校验表达式语法/结构（以及可选的实体存在性），不生成或执行 SQL，也不校验列名/属性名；列名需对照 `liteorm_describe_entity` 的 `columns[].propertyName`。Expr 极简格式示例还可通过资源 `liteorm://expr-format` 获取。

### 3.3 数据访问

| 工具 | 写操作 | 参数 | 返回 |
|-|-|-|-|
| `liteorm_query` | 否 | `entity`（必填）、`filter?`（LogicExpr JSON）、`orderBy?`（`[{field, descending?}]` 或 `"Age:desc,Name"`）、`skip?`、`take?`、`tableArgs?`、`includeTotal?` | `items`、`count`、`total?`、`skip`、`take` |
| `liteorm_query_dynamic` | 否 | `entity`（必填）、`selectExpr`（完整 SelectExpr JSON，必填）、`resultType?`（可选标量结果类型：仅支持基础标量白名单，如 `string`/`int`/`DateTime`；省略、空白或其他值均按字典读取）、`tableArgs?`、`includeTotal?` | `items`、`count`、`total?`、`skip`、`take` |
| `liteorm_count` | 否 | `entity`（必填）、`filter?`、`tableArgs?` | `count` |
| `liteorm_get` | 否 | `entity`（必填）、`id`（单主键标量或复合主键数组，必填）、`tableArgs?` | `found`、`entity?` |
| `liteorm_insert` | **是** | `entity`（必填）、`data`（实体 JSON 对象，必填）、`tableArgs?` | `success`、`entity`（含回写自增主键） |
| `liteorm_update` | **是** | `entity`（必填）、`data`（含主键的实体 JSON，必填）、`tableArgs?` | `success` |
| `liteorm_delete` | **是** | `entity`（必填）、`id` 或 `filter`（至少一个）、`tableArgs?` | `success`、`affected` |
| `liteorm_update_where` | **是** | `entity`（必填）、`updateExpr`（UpdateExpr JSON，必填）、`tableArgs?` | `affected` |
| `liteorm_service_invoke` | **是** | `service`（必填）、`method`（必填）、`arguments?`（按参数名的对象、按参数顺序的数组或 JSON 字符串） | `result`、`outArguments?` |

语义约定：

- **分页**：`skip` 默认 0；`take` 未传时取 `MaxRows`（默认 200），传入值超过上限时截断到上限；`liteorm_query_dynamic` 同样受 `MaxRows` 约束，`selectExpr` 未包含 `Section` 时自动附加 `Section(0, MaxRows)`，已有 `Section` 时 `skip` 不小于 0、`take` 截断到上限。
- **分表**：`tableArgs` 透传到 Common 异步接口的 `IEntityViewServiceAsync<T>.SearchAsync/CountAsync/SearchOneAsync/GetObjectAsync` 与 `IEntityServiceAsync.DeleteIDAsync/DeleteAllAsync/UpdateAllAsync`；`insert`/`update` 仅当实体实现 `IArged` 时按其 `TableArgs` 分表。
- **过滤/排序**：工具入参 `filter` 在 MCP 边界解析并校验为强类型 `LogicExpr`（仅接受逻辑表达式，非法 JSON、属性/常量等非逻辑表达式会返回明确错误）；`orderBy` 的字段名会按实体/视图属性校验，未知字段返回错误并列出可用字段，合法的 `orderBy` 转为 `OrderByItemExpr`；查询表达式按 `Expr.From(type) → Where(filter) → OrderBy(...) → Section(skip, take)` 组合后交给 `IEntityViewServiceAsync<T>.SearchAsync` 执行。
- **动态投影查询**：常规查询与动态查询分离。`liteorm_query_dynamic` 的 `selectExpr` 为完整强类型 `SelectExpr`（包含来源、过滤、排序、分页与投影列），且必须至少包含一个 `SelectItemExpr`；`$table`/来源可省略，省略时默认使用 `entity` 解析出的查询类型（存在 `viewType` 时优先视图类型）；未指定 `resultType`、为空白或不是内部基础标量类型时，调用 `SearchAsDictAsync` 返回按列名/别名索引的字典行；仅当 `resultType` 命中基础标量白名单（C# 别名如 `string`/`int`/`decimal`/`bool`/`long`，`System.*` 简单名如 `Int32`/`DateTime`/`Guid`/`Decimal`，或 CLR 全名；大小写不敏感，不含 `Stream`/`object`/`void` 等）时调用 `SearchAsAsync<TResult>` 返回标量投影结果，并要求 `SelectExpr.Selects` 恰好一项（否则明确报错），标量投影仅读取结果集第 0 列；自定义 DTO、实体类型名、未知类型等不解析为 CLR 类型，而是回退字典模式。动态查询的投影项总数（含 `NextSelects` 集合运算）不能超过 `MaxSelectItems`（默认 64）；所有数据工具（`liteorm_query`、`liteorm_query_dynamic`、`liteorm_count`、`liteorm_get`）的输出与所有 MCP 资源读取（含自定义资源）序列化为 JSON/文本后的字符数不能超过 `MaxOutputCharacters`（默认 1,000,000），超限统一返回 `output_too_large` 错误而不截断。`MaxRows`、`MaxSelectItems`、`MaxOutputCharacters` 在注册时校验必须为正数。`includeTotal` 按 `selectExpr` 中的 `Where` 条件统计总数；返回的 `skip` 默认 0，`take` 始终为实际生效值（无 `Section` 或未提供有效 `Take` 时取 `MaxRows` 上限，有 `Section` 时截断到上限）。
- **工具筛选（ToolFilter）**：`LiteOrmMcpOptions.ToolFilter`（`Func<string, bool>?`）默认 `null`，此时只读：放行内置只读工具与用户注册的自定义工具，拒绝内置写工具（`liteorm_insert`/`liteorm_update`/`liteorm_delete`/`liteorm_update_where`）与 `liteorm_service_invoke`——这些工具不会出现在 `tools/list`，对应网关方法也会抛出 `McpToolException`（`errorCode = tool_disabled`）拒绝调用。配置 `ToolFilter` 后按工具名判断是否允许；工具暴露与**所有**网关方法（元数据/数据读、写、服务调用，如 `liteorm_list_entities`、`liteorm_query`、`liteorm_count`、`liteorm_get` 等）的调用守卫共用同一筛选。`ToolFilter` 仅做静态工具名筛选，不提供按请求的用户/角色授权。CLI 侧保留 `--allow-write` 用于本地显式确认（对应本机 stdio 宿主设置 `ToolFilter = _ => true`），没有单独的 `--allow-service-invoke` 开关。
- **自定义服务方法调用**：`liteorm_service_invoke` 通过 `service`（支持非泛型短名/全名/`[Service].Name` 及 `IEntityViewService<User>` 等泛型服务名）定位 `[Service]` 接口，通过 `method`（`liteorm_describe_service` 的 `methods[].name`；泛型方法写成 `Name<Type,...>`）按与 `RemoteServiceDispatcher` 相同的规则解析方法，并在独立 DI 作用域解析服务实现（实现需已注册）。`arguments` 支持按参数名（大小写不敏感）的对象或按声明顺序的数组，`CancellationToken` 参数由服务端自动注入且不应传入，可选参数省略时使用默认值；未知参数、缺少必填参数、重载歧义与类型反序列化失败返回明确错误。支持同步方法以及 `Task`/`Task<T>`/`ValueTask`/`ValueTask<T>` 返回，返回值序列化为 `result`（`void`/`Task` 为 `null`）；带 `[ArgumentOut]` 标记的参数输出以 `outArguments[]`（`name`、`value`）返回。调用前按 `[ServicePermission]` 校验权限（fail-closed）：`AllowAnonymous=true` 放行；声明 `[ServicePermission]` 且非 `AllowAnonymous` 时，若 `IUserContext` 未注册或在当前作用域不可用则直接拒绝；否则要求 `UserPrincipal.Identity.IsAuthenticated` 为 true，且声明 `AllowRoles` 时命中任一角色。`IUserContext` 定义在 `LiteOrm.Common`（命名空间 `LiteOrm.Service`），网关在服务调用所在的同一 DI 作用域内直接解析用户上下文，与目标服务实例共享 scoped 生命周期。MCP 网关进程内调用无需依赖 AOP 代理。
- **删除保护**：`delete` 未提供 `id` 且未提供 `filter` 时直接拒绝，不执行整表删除；`update_where` 必须提供完整 `UpdateExpr`，其 `$table` 可省略，更新操作始终强制以 `entity` 对应的基础实体为目标表。
- **实体 JSON**：默认使用 `JsonSerializerDefaults.Web`（camelCase 输出、大小写不敏感读取），与实体属性名对应；`liteorm_get` 的主键值按主键属性的 CLR 类型反序列化，复合主键按主键列顺序传数组。
- **错误返回**：参数/业务错误以 `isError = true` 的工具结果返回，`content[0].text` 为 `message`，`structuredContent` 为 `McpToolError` 错误对象（`{ errorCode, message, hint?, field? }`；`errorCode` 约定为 `invalid_argument`（`field` 标识出错参数）、`not_found`、`forbidden`、`tool_disabled`、`output_too_large`、`ambiguous`、`operation_not_allowed`、`internal_error`）；未知工具等协议级错误按 SDK JSON-RPC 错误返回。

### 3.4 工具调用示例（只读查询流程）

使用 MCP C# SDK 先发现实体、查看结构、校验 Expr、执行查询：

```csharp
var transport = new HttpClientTransport(new HttpClientTransportOptions
{
    Endpoint = new Uri("http://localhost:5000/mcp"),
    TransportMode = HttpTransportMode.StreamableHttp,
    // 需要鉴权时附加请求头：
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

业务错误通过工具结果的 `isError = true`、文本 `message` 与 `structuredContent.errorCode`/`hint` 返回，按错误码与提示修正参数后重试。

自定义服务方法调用示例（需服务端 `ToolFilter` 允许 `liteorm_service_invoke`，并先通过 `liteorm_describe_service` 确认服务与参数）：

```csharp
// 命名参数（也支持按声明顺序的 JSON 数组作为 arguments）
var invocation = await client.CallToolAsync(new CallToolRequestParams
{
    Name = "liteorm_service_invoke",
    Arguments = new Dictionary<string, JsonElement>
    {
        ["service"] = JsonSerializer.SerializeToElement("OrderService"),
        ["method"] = JsonSerializer.SerializeToElement("cancelOrder"),
        ["arguments"] = JsonSerializer.SerializeToElement(new { orderId = 123, reason = "缺货" }),
    },
});
```

返回结构为 `{"result": <方法返回值>, "outArguments": [{"name": "...", "value": ...}]}`；方法为 `void`/`Task` 时 `result` 为 `null`，仅存在带 `[ArgumentOut]` 标记的非空输出时返回 `outArguments`。`arguments` 可直接传对象/数组或 JSON 字符串，服务端入口统一归一化为 `JsonElement`。

## 四、资源（Resources）

| URI | 内容 |
|-|-|
| `liteorm://entities` | 实体目录摘要（等同 `liteorm_list_entities`） |
| `liteorm://entities/{entity}` | 实体结构（等同 `liteorm_describe_entity`） |
| `liteorm://relations/{entity}` | 实体正向/反向关联关系（等同 `liteorm_describe_entity_relations`） |
| `liteorm://services` | 服务目录摘要（等同 `liteorm_list_services`） |
| `liteorm://services/{service}` | 服务结构（等同 `liteorm_describe_service`） |
| `liteorm://expr-format` | Expr JSON 极简格式说明与示例（`text/plain`，含属性/变量/逻辑/函数/`$select`/`$update` 等极简示例） |

内置资源共 6 个：`resources/list` 返回 3 个精确资源（`entities`、`services`、`expr-format`），`resources/templates/list` 返回 3 个模板（`entities/{entity}`、`relations/{entity}`、`services/{service}`）；`resources/read` 返回文本（`contents[0].text`），`expr-format` 为 `text/plain`，其余为 `application/json`。资源读取失败（实体不存在等）按 `-32602` 参数错误返回。可通过 `LiteOrmMcpOptions.Resources` / `AddResource` 注册自定义资源，同名 URI/模板覆盖内置资源。

## 五、配置项

`LiteOrmMcpOptions` 主要配置：

| 选项 | 默认值 | 说明 |
|-|-|-|
| `ServerName` | `liteorm-mcp` | MCP `serverInfo.name` |
| `ServerVersion` | 程序集版本（如 `8.2.8`） | MCP `serverInfo.version` |
| `Instructions` | 内置精简引导说明 | 返回给客户端的 `initialize.instructions`；可覆盖，设为 `null` 关闭 |
| `Assemblies` | 调用方程序集 | 扫描 `[Table]` / `[Service]` 的程序集 |
| `EntityTypes` | 无 | 显式指定实体类型，避免全程序集扫描 |
| `EntityFilter` | 无 | `Func<Type, bool>` 实体筛选委托，返回 `true` 才暴露；作用于程序集扫描、`EntityTypes` 与名称解析（含 `UseGlobalType` 全局回退结果） |
| `ServiceFilter` | 无 | `Func<Type, bool>` 服务接口筛选委托（泛型接口以泛型类型定义传入），返回 `true` 才暴露并可解析（含 `UseGlobalType` 全局回退结果） |
| `MethodFilter` | 无 | `Func<MethodInfo, bool>` 服务方法筛选委托，在 `[ServiceMethod(IsService = false)]` 排除规则之后应用 |
| `UseGlobalType` | `false` | 目录名称解析（实体、服务、泛型方法类型参数）未命中目录时是否回退到全局 `TypeResolverHelper.FindType` / `Type.GetType`；默认关闭，仅允许目录内类型；开启后回退结果仍受 `EntityFilter` / `ServiceFilter` 约束 |
| `ToolFilter` | `null` | `Func<string, bool>?` 工具筛选委托：按工具名决定是否暴露与允许调用；`null` 时只读（放行内置只读工具与自定义工具，拒绝内置写工具和 `liteorm_service_invoke`）；工具暴露与所有网关方法（含读、写与服务调用）的调用守卫共用该判断；仅静态筛选，不提供按请求授权 |
| `Tools` | 空集合 | 自定义 MCP 工具定义集合（`LiteOrmMcpToolDefinition`），可用 `AddTool` 添加；同名工具覆盖内置工具 |
| `Resources` | 空集合 | 自定义 MCP 资源定义集合（`LiteOrmMcpResourceDefinition`），可用 `AddResource` 添加；同名资源覆盖内置资源 |
| `MaxRows` | `200` | 单次查询最大返回行数上限；同时约束 `liteorm_query_dynamic`；必须为正整数，注册时校验 |
| `MaxSelectItems` | `64` | 动态查询 `SelectExpr` 允许的最大投影项数量（含 `NextSelects`）；必须为正整数，注册时校验 |
| `MaxOutputCharacters` | `1000000` | 所有数据工具（`liteorm_query` / `liteorm_query_dynamic` / `liteorm_count` / `liteorm_get`）与资源读取输出序列化后的最大字符数，超限返回 `output_too_large` 错误而不截断；必须为正整数，注册时校验 |
| `JsonSerializerOptions` | Web/camelCase + `LiteOrmMcpJsonContext` | 实体与结果 JSON 序列化选项；默认同时保留 JIT 反射解析器以支持任意实体类型 |

NativeAOT 场景如自定义 `JsonSerializerOptions`，请提供自定义 `TypeInfoResolver`/源生成上下文；默认选项已绑定 `LiteOrmMcpJsonContext`，AOT 下不依赖反射序列化。

筛选机制适用于不想在实体/服务上添加额外标记、或需要按部署环境控制暴露范围的场景：

```csharp
builder.Services.AddLiteOrmMcp(options =>
{
    options.Assemblies = new[] { typeof(Order).Assembly };
    options.EntityFilter = type => type == typeof(Order) || type == typeof(OrderNote);
    options.ServiceFilter = type => type.Namespace == "Support.Services";
    options.MethodFilter = method => method.Name is "GetOrder" or "ListOrders";
});
```

未通过筛选的实体/服务/方法不会出现在 `liteorm_list_*` / `liteorm_describe_*` 中，也无法通过数据工具访问；筛选委托为 `null` 时不过滤，保持原有行为。

目录名称解析默认仅在白名单内进行：实体、服务与泛型方法类型参数未命中目录（`Assemblies`、`EntityTypes` 及默认扫描范围）时返回 `not_found`，不会通过全局类型查找解析其他已加载类型。若需兼容历史上未列入目录的已加载类型，可在受控部署中开启 `UseGlobalType = true`（回退结果仍受 `EntityFilter` / `ServiceFilter` 约束）；更推荐将所需类型加入 `Assemblies` / `EntityTypes`。

`ToolFilter` 控制工具暴露与调用范围：

```csharp
builder.Services.AddLiteOrmMcp(options =>
{
    options.Assemblies = new[] { typeof(Order).Assembly };
    // 保留只读工具与 insert；其余内置写工具与 liteorm_service_invoke 被拒绝
    options.ToolFilter = name => name is not ("liteorm_update" or "liteorm_delete" or "liteorm_update_where" or "liteorm_service_invoke");
});
```

- `ToolFilter = null`（默认）只读：放行内置只读工具与自定义工具，拒绝内置写工具和 `liteorm_service_invoke`；`ToolFilter` 只做静态工具名筛选，不提供按请求授权。
- 工具暴露与所有网关方法（含元数据/查询/计数/单条读取等读方法、写方法、服务调用）守卫共用同一筛选；未通过筛选的工具不出现在 `tools/list`，直接调用对应网关方法也会抛出 `McpToolException`（`errorCode = tool_disabled`）。默认只读时所有读工具仍可正常调用。
- CLI 的 `--allow-write` 等价于在本机 stdio 宿主中设置 `ToolFilter = _ => true`；没有单独的 `--allow-service-invoke`。

### 5.1 自定义工具与资源

可通过 `LiteOrmMcpOptions.Tools` / `Resources`（或 `AddTool` / `AddResource`）注册自定义工具与资源，同名定义覆盖内置定义；自定义工具在 `ToolFilter = null` 时默认可用（配置 `ToolFilter` 后同样受其按名称约束）。处理器可通过 `LiteOrmMcpToolContext.Services` / `LiteOrmMcpResourceContext.Services` 解析宿主 DI 服务（需由 `AddLiteOrmMcp` 或 `RunStdioAsync` 宿主传入服务提供者）；每次工具调用/资源读取都会创建独立异步 DI 作用域，`Services` 为该作用域内的服务提供者（仅在处理器执行期间有效），可安全解析 scoped 服务，调用结束后自动释放：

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
});
```

- `LiteOrmMcpToolDefinition`：`Name`、`Description`、`InputSchema`（`JsonObject`）、`Handler`。
- `LiteOrmMcpResourceDefinition`：`Uri`（支持 `{var}` 模板变量）、`Name`、`Title`、`Description`、`MimeType`、`Handler`。
- `LiteOrmMcpToolContext`：`Arguments`、`Services`（`IServiceProvider?`，当前调用作用域的服务提供者）、`CancellationToken`；`LiteOrmMcpResourceContext`：`Uri`、`Variables`、`Services`（当前读取作用域的服务提供者）。作用域在处理器返回后释放，不要将 `Services` 或作用域内实例泄漏到处理器返回值之外。
- 处理器返回值可为可 JSON 序列化对象、`JsonNode`、`JsonElement` 或文本；`ILiteOrmMcpGateway` 仍可在 DI 中替换或包装（如添加遥测/策略）。

## 六、安全建议与故障排查

### 6.1 故障排查

| 现象 | 可能原因 | 处理 |
|-|-|-|
| HTTP 401 | 缺少/无效的 API Key 或 Bearer 票据；用户名/密码错误；鉴权已启用但客户端仍匿名 | 检查请求头 `X-Api-Key`、`Authorization: Bearer <ticket>` 或登录凭据；核对服务端 `ApiKeyHeader` / `SignInPath` / `Validate*` 委托 |
| HTTP 403 | 已认证但缺少授权角色或策略拒绝 | 在 `ValidateApiKey` / `ValidateCredentials` 返回的 `ClaimsPrincipal` 中配置角色，或在宿主中间件中授权 |
| 工具调用 `isError = true` 且 `errorCode = forbidden` 或提示权限不足 | 声明 `[ServicePermission]` 且非 `AllowAnonymous`；`IUserContext` 未注册或作用域不可用（fail-closed 拒绝）；主体未认证；或角色不满足 | 确认宿主已注册 `IUserContext`（如 `HttpUserContext`）且当前作用域可用、`ClaimsPrincipal.Identity.IsAuthenticated` 为 true 且角色匹配；`liteorm_service_invoke` 由 MCP 网关直接按规则校验（无需 AOP 代理），其它远程服务调用需 AOP（`RegisterLiteOrm()`）生效 |
| 工具不在 `tools/list` 中或直接调用网关方法报 `tool_disabled` | `ToolFilter` 未允许该工具（默认 `null` 只读：读工具放行，写工具与 `liteorm_service_invoke` 拒绝） | 服务端配置 `ToolFilter`（如 `ToolFilter = name => true` 或按工具名放行）；`ToolFilter` 同时约束所有读/写/服务调用网关方法；CLI 追加 `--allow-write`（仅控制本地 stdio 工具暴露，不是鉴权）；未通过筛选的工具不会出现在 `tools/list` |
| `liteorm_service_invoke` 报未注册服务/方法不存在/参数错误 | 服务实现未注册到 DI、方法名或参数与 `liteorm_describe_service` 不一致、传入 `CancellationToken`、泛型方法未写类型参数 | 注册 `[Service]` 实现（`AddLiteOrm()` 自动注册或手动 `AddScoped`/`AddSingleton`）；按元数据核对 `methods[].name` 与参数名；泛型方法写成 `Name<Type,...>` |
| 实体/服务/方法不在目录中或报 `not_found` | 被筛选委托或声明规则排除，实体元数据读取失败被跳过；或类型未列入目录（默认名称解析仅限目录白名单，不启用全局回退） | 检查 `LiteOrmMcpOptions.EntityFilter` / `ServiceFilter` / `MethodFilter`；确认服务方法未被 `[ServiceMethod(IsService = false)]` 排除；检查 `Assemblies` / `EntityTypes` 是否包含该类型（受控部署可开启 `UseGlobalType = true`）；实体检查 `liteorm_list_entities` 的 `skipped[]` 与服务端 warning 日志 |
| 注册/启动时报 `MaxRows` / `MaxSelectItems` / `MaxOutputCharacters` 必须为正数 | 上述选项被设为 0 或负数 | 将三个限制选项设为正整数；服务端在注册时校验配置 |
| `liteorm_query` 报未知 `orderBy` 字段 | `orderBy` 字段未匹配实体/视图属性名 | 按错误中列出的可用字段（或 `liteorm_describe_entity` 的 `columns[].propertyName`）修正 |
| `liteorm_validate_expr` 返回 `valid = true` 但查询仍报字段错误 | 该工具只校验表达式语法/结构，不校验列名 | 先用 `liteorm_describe_entity` 核对 `columns[].propertyName`，或读取 `liteorm://expr-format` 确认格式 |
| `liteorm_query_dynamic` 指定 `resultType` 后仍返回字典行 | `resultType` 不在基础标量白名单（如自定义 DTO、实体类型名、未知类型等）；当前仅支持内部基础标量类型，其他值统一回退字典方式返回 | 需要标量投影时使用 `string`/`int`/`decimal`/`DateTime` 等基础类型别名或 `System.*` 名称（且 `Selects` 恰好一项）；需要多列或自定义结构时省略 `resultType` 读取字典行 |
| `liteorm_query_dynamic` 报投影项超限 | 投影列过多，超过 `MaxSelectItems` | 减少投影列；必要时调整 `MaxSelectItems`（必须为正数） |
| 数据工具或资源读取报 `output_too_large` | 结果序列化后超过 `MaxOutputCharacters`（覆盖所有数据工具与资源读取） | 降低 `MaxRows`、减少查询列/行数或缩减自定义资源输出体量；必要时调整 `MaxOutputCharacters`（必须为正数） |
| 登录接口返回 400 | 未启用鉴权（`ValidateApiKey` 与 `ValidateCredentials` 均为空） | 在 `AddRemoteServer` 中配置 `options.Authentication.ValidateApiKey` 和/或 `ValidateCredentials` |
| 配置了鉴权但请求全部匿名通过 | 未调用 `app.UseRemoteAuthentication()` 或客户端未携带凭据且 `AllowAnonymous = true` | 在端点映射前调用 `app.UseRemoteAuthentication()`；确认 `AllowAnonymous` 配置 |
| `LiteOrm.Remote` 登录后仍 401 | 服务端票据过期，或客户端覆盖了 `TicketHeaderName/TicketFormat` | 重新登录；默认应为 `Authorization` + `Bearer {0}` |

### 6.2 安全建议与风险控制

| 风险 | 控制措施 |
|-|-|
| 误改数据 | `ToolFilter` 默认 `null` 只读：内置写工具与 `liteorm_service_invoke` 不暴露且网关方法拒绝执行；CLI 额外要求 `--allow-write`；自定义服务调用同时受 `ToolFilter` 与 fail-closed 的 `[ServicePermission]` 约束；写操作与服务调用可通过可选 `ILoggerFactory` 输出审计日志 |
| 误删全表 | `delete` 必须提供 `id` 或 `filter`；`update_where` 必须提供完整 `UpdateExpr` |
| SQL 注入 | 不提供原始 SQL 执行与 SQL 预览；数据访问通过参数化 Expr 经 Common 服务接口执行 |
| 结果过大 | `MaxRows` 限制单次查询行数；`MaxSelectItems` 限制动态投影项数量；`MaxOutputCharacters` 覆盖所有数据工具与资源读取，超限返回 `output_too_large` 错误，不截断 |
| 目录外类型解析与暴露 | 名称解析默认仅限目录白名单（`Assemblies` / `EntityTypes` 及筛选规则）；`UseGlobalType` 默认关闭，开启后沿用全局 `TypeResolverHelper` 回退但结果仍受 `EntityFilter` / `ServiceFilter` 约束 |
| 任意类型解析与实例化 | `resultType` 仅支持内部基础标量白名单，不解析自定义类型/实体/DTO；其他值统一回退 `SearchAsDict` 字典模式，不会触发任意类型构造或属性映射 |
| 远程调用鉴权 | 网关接口标记 `[ServicePermission(false)]`；`[ServicePermission]` 校验为 fail-closed（未注册或作用域不可用 `IUserContext` 时拒绝）；服务端可结合 `IRemoteInvocationInterceptor`、`IUserContext`、HTTPS 与统一鉴权 |
| 本地 stdio | 依赖操作系统进程边界/文件权限；不要在子进程参数中明文传递长期凭据 |
| HTTP 端点 | 使用 SDK `MapMcp` 无状态模式；建议仅在受信内网或反向代理鉴权后暴露 `/mcp`，并结合 SDK 认证/授权过滤器与 HTTPS 凭据 |

- 生产默认保持 `ToolFilter = null`（只读）；确需写入时通过 `ToolFilter` 显式放行所需工具，仅在受控环境和明确审批下开启，并同时限制数据库账号权限。
- 自定义服务权限采用 fail-closed：声明 `[ServicePermission]` 且非 `AllowAnonymous` 时，必须注册 `IUserContext` 且主体已认证并满足角色要求，否则拒绝调用。
- 写操作（`insert`/`update`/`delete`/`update_where`）与 `liteorm_service_invoke` 会通过可选 `ILoggerFactory` 输出审计日志（工具名、目标、结果/耗时）；生产环境建议启用日志并收集到审计系统。
- 统一可选鉴权：在 `AddRemoteServer` 中配置 `options.Authentication.ValidateApiKey` / `ValidateCredentials`，并调用 `app.UseRemoteAuthentication()`；支持 API Key（默认 `X-Api-Key`，可直接携带或登录换取票据）和用户名/密码（`api/remote/signin` 换取 Bearer 票据）。`LiteOrm.Remote`、`LiteOrm.Cli` 与 MCP 客户端共用同一套协议与请求头。完整示例见 [AI 助手数据访问（MCP 与 CLI）](../typical-applications/mcp-ai-data-access.md)。

## 七、NativeAOT 与裁剪

- `LiteOrm.Mcp` 已启用 `IsAotCompatible=true`，契约 DTO 与工具/资源结果通过 `LiteOrmMcpJsonContext` 源生成序列化。
- 如自定义 `LiteOrmMcpOptions.JsonSerializerOptions`，AOT 场景需同时提供自定义 `TypeInfoResolver`/源生成上下文。
- `LiteOrm.Remote.Server` 的实体/服务扫描、服务方法枚举与网关反射调用仍依赖运行时反射，服务端当前按 JIT 部署；需要裁剪时显式提供 `Assemblies` / `EntityTypes` 并保留相关元数据，或仅将 CLI 作为 AOT 客户端连接 JIT 服务端。
- 客户端侧 `LiteOrm.Cli` 为 `net10.0` / `net11.0` 多目标可执行程序，不依赖 `LiteOrm.Remote`/Castle/DI，支持 NativeAOT 发布：
  ```bash
  dotnet publish LiteOrm.Cli/LiteOrm.Cli.csproj -c Release -r win-x64 -f net10.0 --self-contained
  ```
  详见 [CLI 使用指南](./cli.md)。

## 八、总体架构与协议实现

```text
                 ┌──────────────────────────────┐
                 │  AI Client / MCP Host / CLI  │
                 └──────────────┬───────────────┘
                                │
       ┌────────────────────────┼─────────────────────────────┐
       │ MCP stdio (JSON-RPC)   │ MCP Streamable HTTP         │  liteorm-cli 命令
       ▼                        ▼                             ▼
 StdioServerTransport     MapMcp (ModelContextProtocol.AspNetCore)   RemoteLiteOrmMcpGateway
       │                        │                             │ 内置轻量 HttpClient + 源生成 JSON
       └──────────┬─────────────┘                             ▼
                  ▼                                   POST api/remote/invoke
        ModelContextProtocol SDK                       RemoteInvocationRequest JSON
        (LiteOrmMcpServerBuilder: tools / resources)         │
                  │                                          ▼
                  ▼                                 RemoteServiceDispatcher
        ILiteOrmMcpGateway  ◄───────────────────────  (LiteOrm.Remote.Server)
                  │
        ┌─────────┴──────────────────────────┐
        │ 进程内实现：LiteOrmMcpService        │ 远程服务端实现：同一 LiteOrmMcpService
        └─────────┬──────────────────────────┘  （LiteOrm.Remote.Server）
                  │ 创建 IServiceScope
        ┌─────────┼────────────────────────────┐
        ▼         ▼                            ▼
 TableInfoProvider       ExprValidator      IEntityViewServiceAsync<T> / IEntityServiceAsync<T>
 (实体 / 服务目录)        (表达式校验)        (Common 接口 / 会话 / 分表 / 数据库)
```

两条部署链路：

- **进程内嵌入**：`AddLiteOrm()` + `AddLiteOrmMcp(options)` + `MapLiteOrmMcp("/mcp")`（HTTP），或在控制台宿主中 `serviceProvider.RunStdioAsync()`。
- **远程网关**：服务端 `AddLiteOrm()` + `AddRemoteServer()` + `AddLiteOrmMcpGateway(options)`；客户端（`LiteOrm.Cli` 的 `RemoteLiteOrmMcpGateway`）通过内置 `HttpClient` 按 `RemoteInvocationRequest` JSON 协议调用 `ILiteOrmMcpGateway`，不经过 `LiteOrm.Remote` 传输层。`liteorm-cli mcp serve --remote <uri>` 即该模式下的 stdio MCP 服务。

协议层由官方 Model Context Protocol SDK（`ModelContextProtocol.Core` / `ModelContextProtocol.AspNetCore` `2.4.1`）提供，`LiteOrm.Mcp` 不包含自定义 JSON-RPC 实现；`LiteOrmMcpServerBuilder` 将 LiteOrm 工具/资源处理器注册到 SDK 的 `McpServerOptions.Handlers`：

| 能力 | 实现 | 说明 |
|-|-|-|
| 协议版本协商 | SDK `initialize` | 实现 `2026-07-28` 规范并兼容旧版 `initialize` 握手（如 `2025-06-18`） |
| 服务端信息 | `serverInfo` / `instructions` | 由 `LiteOrmMcpOptions.ServerName` / `ServerVersion` / `Instructions` 映射到 SDK `McpServerOptions`；`Instructions` 默认提供精简引导，可覆盖或设为 `null` 关闭 |
| 能力声明 | SDK `capabilities.tools`、`capabilities.resources` | 由 SDK 依据已注册的工具/资源处理器生成 |
| 工具 | `tools/list`、`tools/call` | 内置 15 个工具与自定义工具合并（同名覆盖），按 `ToolFilter` 筛选暴露；保留手工编写的 JSON Schema；结果返回 `content[0].text`（格式化 JSON）、`structuredContent`（对象）与 `isError`，错误对象为 `McpToolError { errorCode, message, hint?, field? }` |
| 资源 | `resources/list`、`resources/templates/list`、`resources/read` | 内置 6 个资源（3 个精确资源 + 3 个模板），与自定义资源合并（同名覆盖）：`liteorm://entities`、`liteorm://services`、`liteorm://expr-format` 及 `liteorm://entities/{entity}`、`liteorm://relations/{entity}`、`liteorm://services/{service}` |
| 协议错误 | SDK `McpProtocolException` | 未知工具等参数错误按 SDK 标准 JSON-RPC 错误返回；工具业务执行错误仍以 `result.isError=true` 返回 |

双传输语义：

- **stdio**（SDK `StdioServerTransport`）：本地子进程模式，stdout 仅承载 MCP JSON-RPC，启动日志与错误写 stderr。
- **Streamable HTTP**（`MapLiteOrmMcp` 委托 SDK `MapMcp`）：默认无状态模式（`WithHttpTransport(options => options.Stateless = true)`），协议版本、请求头校验、解析错误与 GET/DELETE 行为均以 SDK Streamable HTTP 实现为准。

## 九、项目结构、依赖与宿主扩展 API

`LiteOrm.Mcp`（类库，`net8.0;net10.0;net11.0`，`IsAotCompatible=true`，最小依赖：直接引用 `ModelContextProtocol.Core` `2.4.1` 与 `LiteOrm.Common`，无 ASP.NET Core / DI / Hosting 引用）：

| 文件 | 职责 |
|-|-|
| `LiteOrmMcpOptions.cs` | 选项：`ServerName`、`ServerVersion`、`Instructions`、`Assemblies`、`EntityTypes`、`EntityFilter`、`ServiceFilter`、`MethodFilter`、`UseGlobalType`、`ToolFilter`、`Tools`、`Resources`、`MaxRows`、`MaxSelectItems`、`MaxOutputCharacters`、`JsonSerializerOptions`；`Clone` 复制 `UseGlobalType`、`ToolFilter`、`Tools`、`Resources` 等；`MaxRows`/`MaxSelectItems`/`MaxOutputCharacters` 注册时校验为正数 |
| `LiteOrmMcpServerBuilder.cs` | 不依赖 DI 的装配辅助：`Apply(McpServerOptions, ILiteOrmMcpGateway, LiteOrmMcpOptions, IServiceProvider? services = null)` 设置服务信息/指令并注册工具/资源处理器（传入宿主服务供自定义工具/资源解析 DI），供 Server 宿主与 CLI 共用 |
| `Extensibility/LiteOrmMcpDefinitions.cs` | 可扩展契约（命名空间 `LiteOrm.Mcp`）：`LiteOrmMcpToolDefinition`、`LiteOrmMcpResourceDefinition`、`LiteOrmMcpToolContext`、`LiteOrmMcpResourceContext` |
| `Gateway/McpContracts.cs` | `ILiteOrmMcpGateway` 契约与全部请求/响应 DTO（`[Service(Name = nameof(ILiteOrmMcpGateway))]`、`[ServicePermission(false)]`）；JSON 字段统一为 `JsonElement`/`JsonElement?`（无 `Json` 后缀）；含 `McpToolError` 错误 DTO |
| `Serialization/LiteOrmMcpJsonContext.cs` | 契约 DTO 的源生成 `JsonSerializerContext`（覆盖全部请求/响应/嵌套 DTO），供工具、资源、CLI 远程调用与输出序列化在 NativeAOT 下使用 |
| `Tools/LiteOrmMcpTools.cs` | 内置 15 个 MCP 工具与自定义工具合并注册（同名覆盖）、手工 JSON Schema、按 `ToolFilter` 过滤暴露、工具名字典查找、缓存工具列表、每次调用创建独立 `AsyncServiceScope`、`ListToolsHandler` / `CallToolHandler` 适配与结构化错误 `McpToolError` 构造（按 `JsonTypeInfo` 序列化） |
| `Tools/LiteOrmMcpResources.cs` | 内置 6 个资源（`entities`、`services`、`expr-format` 及实体/关联关系/服务模板）与自定义资源合并注册（同名覆盖）、模板正则预编译缓存、每次读取创建独立 `AsyncServiceScope`、输出字符数限制及 `ListResourcesHandler` / `ListResourceTemplatesHandler` / `ReadResourceHandler` 适配（按 `JsonTypeInfo` 序列化） |
| `Tools/LiteOrmMcpArguments.cs` | 工具入参访问器（字符串/整数/布尔/数组/OrderBy/JSON 值，供内置与自定义工具使用）；参数校验异常携带 `field` |
| `Tools/McpToolException.cs` | 结构化工具异常 `McpToolException`（`errorCode`/`hint`/`field`）与参数校验异常 `LiteOrmMcpValidationException`（`field`），映射到 `McpToolError` |

`LiteOrm.Remote.Server`（类库，`net8.0;net10.0;net11.0`，保留 `LiteOrm.Common` 与 `Microsoft.AspNetCore.App`，引用 `LiteOrm.Mcp` 与 `ModelContextProtocol.AspNetCore` `2.4.1`）：

| 文件 | 职责 |
|-|-|
| `Gateway/LiteOrmMcpCatalog.cs` | 程序集扫描实体（`[Table]`）与服务接口（`[Service]`）；名称解析（短名/全名/属性名/泛型服务名）预构建实体/服务名称字典与开放泛型服务缓存；默认仅目录白名单内解析，`UseGlobalType = true` 时回退全局 `TypeResolverHelper.FindType` / `Type.GetType` 并保留 `EntityFilter` / `ServiceFilter` 约束；基础实体与 `View` 后缀视图匹配；服务方法枚举（与分发器一致规则）；应用 `EntityFilter` / `ServiceFilter` / `MethodFilter` 筛选；动态查询基础标量 `resultType` 白名单解析 |
| `Gateway/LiteOrmMcpService.cs` | 进程内网关实现：元数据（元数据读取失败跳过并记录 `skipped[]`/warning）、Expr 校验、通过 Common `IEntityViewServiceAsync<T>` / `IEntityServiceAsync<T>` 的异步数据访问、`orderBy` 字段校验、动态查询 `take` 返回实际生效值、`TableDefinition` 与关系图按目录缓存、`ToolFilter` 覆盖所有读/写/服务调用网关方法的统一门控（`McpToolException` `tool_disabled`）、数据工具 `MaxOutputCharacters` 输出保护（`output_too_large`）、自定义服务方法调用（参数绑定、通过 `LiteOrm.Common` 的 `IUserContext` 直接做 fail-closed 权限校验、泛型参数经目录解析、`[ArgumentOut]` 输出）、可选 `ILoggerFactory` 审计日志 |
| `LiteOrmMcpExtensions.cs` | `AddLiteOrmMcp`（校验正数配置、`AddMcpServer().WithHttpTransport(Stateless=true)`，向 `Apply` 传入宿主服务）、`AddLiteOrmMcpGateway`、`MapLiteOrmMcp`（委托 `MapMcp`）、`RunStdioAsync`（SDK `StdioServerTransport`，传入宿主服务） |
| `RemoteAuthentication.cs` | 可选统一鉴权；`RemoteAuthenticationOptions` 与 `UseRemoteAuthentication`（详见 [远程服务](./remote-service.md)） |

**依赖边界**：`LiteOrm.Mcp` 只承担“契约、源生成 JSON、可扩展定义与工具/资源适配”，不引用核心库 `LiteOrm`、`LiteOrm.Remote*`、ASP.NET Core、DI 或 Hosting，不提供 SQL 预览与方言能力；可扩展定义不依赖 DI，宿主服务以可选 `IServiceProvider` 传入；`LiteOrm.Remote.Server` 承担完整 MCP 宿主与进程内网关实现；进程内宿主需调用 `AddLiteOrm()` 注册 Common 接口实现（`IEntityViewServiceAsync<>` / `IEntityServiceAsync<>`）。`RemoteLiteOrmMcpGateway` 位于 `LiteOrm.Cli` 并直接实现远程调用 JSON 协议，避免引入 `LiteOrm.Remote` 的 Castle 动态代理依赖，使 CLI 可独立 NativeAOT 发布。若后续需要供第三方复用远程 MCP 客户端，可再从 CLI 抽离为独立可选包 `LiteOrm.Mcp.Remote`。

### 9.1 DI 与宿主扩展 API

以下扩展方法位于 `LiteOrm.Remote.Server`（`LiteOrmMcpExtensions`）；`LiteOrm.Mcp` 只提供契约、选项与 `LiteOrmMcpServerBuilder`：

```csharp
// 1) 进程内嵌入（ASP.NET Core，Streamable HTTP）
builder.Services.AddLiteOrm();
builder.Services.AddLiteOrmMcp(options =>
{
    options.Assemblies = new[] { typeof(MyEntity).Assembly };
    options.EntityTypes = new[] { typeof(MyEntity) };
    // 默认只读（ToolFilter 为 null）；需要写入时按工具名放行
    // options.ToolFilter = name => name != "liteorm_delete";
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
    options.ToolFilter = _ => true; // 按需放行写工具与 liteorm_service_invoke
});
app.MapRemoteInvokeEndpoint();

// 3) 控制台 stdio 宿主（进程内模式）
var provider = services.BuildServiceProvider();
await provider.RunStdioAsync();
```

`AddLiteOrmMcpGateway` 会额外执行 `TypeResolverHelper.Register(nameof(ILiteOrmMcpGateway), typeof(ILiteOrmMcpGateway))`，确保 `RemoteServiceDispatcher` 的 `ITypeNameResolver` 能按服务名解析网关接口；同时将 `LiteOrmMcpService` 注册为单例，每次网关调用内部通过 `IServiceScopeFactory.CreateAsyncScope()` 获取 `IEntityViewServiceAsync<T>` / `IEntityServiceAsync<T>`，避免跨调用共享会话。

- 扩展 API：`LiteOrmMcpServerBuilder.Apply(McpServerOptions, ILiteOrmMcpGateway, LiteOrmMcpOptions, IServiceProvider? services = null)` 可传入宿主服务提供者，并校验 `MaxRows` / `MaxSelectItems` / `MaxOutputCharacters` 为正数；自定义工具/资源通过 `ctx.Services` 解析业务服务，每次调用创建独立异步 DI 作用域并在结束后释放；`AddLiteOrmMcp` 与 `RunStdioAsync` 已自动传入宿主服务（非 DI 的自建 stdio 宿主可显式传入或让 `Services` 为 `null`）。
- 自定义工具/资源：通过 `LiteOrmMcpOptions.Tools` / `Resources` 或 `AddTool` / `AddResource` 注册，同名覆盖内置定义；示例见 [5.1 自定义工具与资源](#51-自定义工具与资源)。
- 网关替换：`ILiteOrmMcpGateway` 仍可在 DI 中替换或包装，例如 `services.AddSingleton<ILiteOrmMcpGateway>(sp => new WrappingGateway(sp.GetRequiredService<LiteOrmMcpService>()));`。

### 9.2 网关契约与远程传输

`ILiteOrmMcpGateway` 的每个方法对应一个工具能力，方法名唯一（无重载），每个方法接收单一请求 DTO 与可选的 `CancellationToken`，返回响应 DTO 的 `Task<T>`：

- 远程分发器按方法名即可唯一定位；`RemoteInvocationRequestConverter` 自动过滤 `CancellationToken` 参数，调用参数数组只包含 DTO，`RemoteServiceDispatcher` 在调用时注入服务端 `CancellationToken`。
- 请求/响应 DTO 使用基本类型、`List<T>`、`string[]`、`JsonElement` 以及强类型 `LogicExpr`/`SelectExpr`；所有 JSON 负载字段统一为 `JsonElement`/`JsonElement?` 并去掉 `Json` 后缀：`ServiceInvokeRequest.Arguments`、`ExprValidateRequest.Expr`、`GetRequest.Key`、`InsertRequest.Data`、`UpdateRequest.Data`、`DeleteRequest.Key`、`UpdateWhereRequest.UpdateExpr`；`ServiceInvokeResponse.Result`/`OutArguments` 也以 `JsonElement` 返回；工具入口仍兼容对象/数组/JSON 字符串，但统一归一化为 `JsonElement`。`LiteOrmMcpJsonContext` 源生成上下文已注册 `Expr` 及其常用子类（`LogicExpr`、`SelectExpr`、`SelectItemExpr`、`WhereExpr`、`OrderByExpr`、`SectionExpr`、`UpdateExpr` 等）、集合类型和 `ExprJsonConverterFactory` 的预创建转换器，保证 NativeAOT 下嵌套表达式可序列化。
- 客户端适配器 `RemoteLiteOrmMcpGateway` 使用 `HttpClient` 直接 POST `RemoteInvocationRequest` JSON；请求参数与响应 DTO 通过 `LiteOrmMcpJsonContext` 源生成 `JsonTypeInfo` 序列化/反序列化（PascalCase/camelCase 均兼容），失败时读取 `RemoteInvocationResponse.Error.Message` 并抛出 `ServiceException`。
- 实体与查询结果 JSON 在网关服务端用 `LiteOrmMcpOptions.JsonSerializerOptions`（默认 Web/camelCase + `LiteOrmMcpJsonContext` 源生成上下文；JIT 宿主同时保留反射解析器支持任意实体类型）生成 `JsonElement`，因此进程内与远程两条链路返回内容一致。

## 十、测试与验证

测试位于 `LiteOrm.Tests/Mcp`（共 70 个 MCP 测试）：

| 测试文件 | 覆盖内容 |
|-|-|
| `McpTestHost.cs` | 隔离的临时 SQLite 文件数据库、`AddLiteOrm` + `AddLiteOrmMcp` 宿主；基于 SDK `StreamServerTransport` / `StreamClientTransport` 与 `McpClient` 的进程内会话与工具调用辅助 |
| `McpProtocolTests.cs` | SDK 客户端 initialize 后的 serverInfo/指令/能力、当前规范 `2026-07-28` 与旧版 `2025-06-18` 兼容、tools/list `ToolFilter` 工具过滤与 schema、未知工具参数错误、工具缺参 `isError`、resources 列表/模板/读取 |
| `McpToolTests.cs` | 实体列表与过滤、实体结构（列/主键/自增/可写列）、实体正向/反向关联关系（来源/目标实体与键属性映射）、服务列表与结构（含 `[ServiceMethod]` 别名/隐藏方法/泛型服务名）、`EntityFilter` / `ServiceFilter` / `MethodFilter` 筛选、Expr 校验、insert → query/count/get → update → update-where → delete 全流程、动态查询基础标量 `resultType` 白名单/别名/标量单列校验与不支持类型回退字典、`MaxRows` / `MaxSelectItems` / `MaxOutputCharacters` 限制（覆盖动态/普通查询/计数/单条读取）、写禁用与参数错误处理、`LiteOrm.Mcp` 最小依赖程序集边界断言 |
| `McpExtensibilityTests.cs` | 自定义工具/资源注册与宿主 DI 服务解析及每调用独立 DI 作用域（scoped 服务实例隔离与释放）、同名工具/资源覆盖内置、`ToolFilter` 同时控制工具暴露与全部读/写/服务调用网关守卫、默认只读读方法可用、`UseGlobalType` 目录白名单与全局回退开关（含筛选约束）、结构化错误（`errorCode`/`message`/`hint`/`field`、`ambiguous`、`output_too_large`、`tool_disabled`）、非法 `Max*` 配置启动报错、资源输出超限、默认 instructions 与 `Instructions = null` 关闭、`liteorm://expr-format`、`orderBy` 非法字段错误、写操作/服务调用审计日志 |
| `McpServiceInvokeTests.cs` | `liteorm_service_invoke`：命名/位置参数、可选默认参数、同步与异步返回值、泛型方法、void 方法、`[ArgumentOut]` 输出、参数/方法/未注册服务错误、写门控、`[ServicePermission]` 认证与角色校验、scoped `IUserContext` 与目标服务同作用域解析、缺少 `IUserContext` 时对受保护服务 fail-closed 拒绝 |
| `McpRemoteGatewayTests.cs` | 进程内 `HttpMessageHandler` 经 `RemoteServiceDispatcher` 验证元数据/Expr 校验/数据 CRUD/自定义服务调用/错误传播的 JSON 协议往返；`RemoteLiteOrmMcpGateway` 经 SDK 服务端/客户端驱动工具与资源；远程网关读方法受 `ToolFilter` 约束；远程与进程内结果一致性 |
| `McpJsonContextTests.cs` | `LiteOrmMcpJsonContext` 中已注册的 `Expr` 类型与集合元数据、`ExprJsonConverterFactory` 预创建转换器，以及带强类型 `Filter`/`SelectExpr` 的查询请求往返序列化 |
| `McpHttpTestServer.cs` + `McpHttpEndpointTests.cs` | Kestrel 临时端口挂载 `MapLiteOrmMcp`（SDK `MapMcp`）与 `MapRemoteInvokeEndpoint`；通过 SDK `HttpClientTransport` + `McpClient` 验证 Streamable HTTP 端到端 initialize、工具列表/调用、资源读取 |
| `McpCliTests.cs` + `McpApiKeyAuthTests.cs` | `--help` / `--version`、缺少 `--remote`、写命令缺少 `--allow-write`；经真实 HTTP 调用远程网关验证 CLI `entity list/relations`、`data insert/query/get/delete`；经 `StdioClientTransport` 启动 `liteorm-cli mcp serve` 验证 stdio MCP 端到端；API Key 直接携带/登录换取票据、用户名密码登录与 CLI 依赖边界断言 |

运行 MCP 测试：

```bash
dotnet test LiteOrm.Tests/LiteOrm.Tests.csproj -f net11.0 -m:1 --filter "FullyQualifiedName~LiteOrm.Tests.Mcp"
```

## 十一、扩展与演进

- **Prompts 能力**：SDK 已支持 prompts 原语，可通过 `McpServerOptions.PromptCollection` / `WithPrompts` 增加 `prompts/list` / `prompts/get`，预置如“根据实体结构生成 Expr 查询”“排查慢查询 SQL”等模板（当前 LiteOrm 业务侧保留现有 15 个内置工具与 6 个内置资源（3 个精确资源 + 3 个模板），不伪造业务 prompts；宿主可通过自定义工具/资源扩展，见 5.1）。
- **聚合查询**：在 MCP 中增加聚合表达式（`GROUP BY`/`HAVING`/聚合函数）的便捷参数或独立的聚合查询工具。
- **更多远程能力**：`RemoteLiteOrmMcpGateway` 直接基于 `HttpClient` 实现远程调用 JSON 协议，可扩展自定义传输（如 gRPC/命名管道）或增加流式推送；需要供多客户端复用时，可从 `LiteOrm.Cli` 抽离为独立包 `LiteOrm.Mcp.Remote`。
- **HTTP 增强**：可按需在 `LiteOrm.Remote.Server` 的 `WithHttpTransport` 中切换有状态会话、SSE 与 SDK 认证/授权过滤器。
- **打包**：`LiteOrm.Mcp` 作为最小依赖 NuGet 包发布（仅 `ModelContextProtocol.Core` 与 `LiteOrm.Common`），完整 MCP 宿主能力随 `LiteOrm.Remote.Server` 发布（含 `ModelContextProtocol.AspNetCore`）；`LiteOrm.Cli` 为单独的 `net10.0` / `net11.0` 可执行程序，支持 NativeAOT 发布。

## 相关链接

- [AI 助手数据访问（MCP 与 CLI）](../typical-applications/mcp-ai-data-access.md)
- [CLI 使用指南](./cli.md)
- [远程服务](./remote-service.md)
- [Expr 序列化格式](../extensibility/expr-serialization.md)
- [AOT 支持](./aot.md)
