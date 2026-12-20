# LiteOrm CLI 使用指南

`liteorm-cli` 是 LiteOrm 的独立命令行客户端，与 MCP 工具共享同一网关契约 `ILiteOrmMcpGateway`，用于查询实体/服务元数据、校验 Expr JSON、执行数据读写，以及作为 MCP stdio 服务端运行。

- 多目标框架 `net10.0` / `net11.0`，`IsAotCompatible=true`、`PublishAot=true`，可直接 NativeAOT 发布。
- 不依赖 `LiteOrm.Remote` / Castle 动态代理 / DI 容器，仅依赖 `LiteOrm.Mcp`（传递 `LiteOrm.Common` + `ModelContextProtocol.Core`）。
- 远程调用使用内置轻量 `HttpClient`，按 `RemoteInvocationRequest` JSON 协议访问 `LiteOrm.Remote.Server`。
- 应用场景与统一鉴权示例见 [AI 助手数据访问（MCP 与 CLI）](../typical-applications/mcp-ai-data-access.md)，MCP 服务架构与协议见 [MCP 服务](./mcp.md)。

## 一、构建与运行

### 1.1 从源码运行（JIT）

```bash
dotnet run --project LiteOrm.Cli -- --help
```

或构建后运行：

```bash
dotnet build LiteOrm.Cli/LiteOrm.Cli.csproj -c Release
```

### 1.2 NativeAOT 发布

```bash
dotnet publish LiteOrm.Cli/LiteOrm.Cli.csproj -c Release -r win-x64 -f net10.0 --self-contained
```

`-f` 可指定 `net10.0` 或 `net11.0`。以 `net10.0` 为例，发布产物位于 `LiteOrm.Cli/bin/Release/net10.0/win-x64/publish/liteorm-cli.exe`，为原生可执行文件，无 JIT 运行时依赖。CLI 关闭了反射式 JSON 序列化（`JsonSerializerIsReflectionEnabledByDefault=false`），远程调用与输出均使用 `LiteOrm.Mcp` 的源生成 `LiteOrmMcpJsonContext`。

## 二、服务端准备

CLI 需要一个开启了远程网关的 `LiteOrm.Remote.Server` 服务端：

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

    // 可选：启用 API Key / 用户名密码鉴权（不配置则保持匿名访问）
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
    // 默认只读（ToolFilter 为 null，所有读工具放行）；需要 CLI 写操作或服务调用时配置 ToolFilter 放行对应工具
    // 注意：自定义 ToolFilter 同时约束读/写/服务调用网关方法，读工具调用也需按工具名放行
    // 例如：options.ToolFilter = name => true;
});

var app = builder.Build();
app.UseRemoteAuthentication(); // 启用统一鉴权中间件（未配置鉴权时直接跳过）
app.MapRemoteInvokeEndpoint(); // 默认 api/remote/invoke，并映射 api/remote/signin
app.Run();
```

CLI 连接配置：

- `--remote <uri>`：服务端基础地址；未指定时读取环境变量 `LITEORM_REMOTE`。
- `--invoke-path <path>`：远程调用路径，默认 `api/remote/invoke`。

## 三、全局选项与退出码

| 选项 | 说明 |
|-|-|
| `--remote <uri>` | `LiteOrm.Remote.Server` 基础地址；缺省读取 `LITEORM_REMOTE` |
| `--invoke-path <path>` | 远程调用路径，默认 `api/remote/invoke` |
| `--api-key <key>` | API Key 鉴权值；缺省读取 `LITEORM_API_KEY` |
| `--api-key-header <name>` | `--api-key` 使用的请求头名称，默认 `X-Api-Key`；缺省读取 `LITEORM_API_KEY_HEADER` |
| `--api-key-login` | 与 `--api-key` 配合：先在 SignIn 端点用 API Key 换取 Bearer 票据，而不是每次请求直接携带 API Key |
| `--username <name>` | 远程登录用户名；缺省读取 `LITEORM_USERNAME` |
| `--password <password>` | 远程登录密码；缺省读取 `LITEORM_PASSWORD` |
| `--signin-path <path>` | 远程登录路径，默认 `api/remote/signin`；缺省读取 `LITEORM_SIGNIN_PATH` |
| `--header <Name: Value>` | 额外远程请求头，可重复传入（如 `--header "Authorization: Bearer <token>"`） |
| `--allow-write` | 允许执行写数据命令，或向 MCP 客户端暴露写工具（含 `liteorm_service_invoke`） |
| `--help`, `-h` | 显示帮助 |
| `--version`, `-v` | 显示版本 |

### 3.1 鉴权

CLI 与 `LiteOrm.Remote`、`LiteOrm.Remote.Server` 共用同一套轻量鉴权机制：

- **API Key**：默认 `--api-key` 直接作为请求头发送（默认 `X-Api-Key`）；加 `--api-key-login` 时改为 POST `api/remote/signin`（`GrantType.ApiKey`）换取 Bearer 票据；
- **用户名/密码**：`--username` + `--password` 先 POST `api/remote/signin` 换取 Bearer 票据，再携带 `Authorization: Bearer <ticket>`；
- **其他方案**：`--header "Name: Value"` 可附加任意请求头（Bearer Token、Basic 等）。

```bash
# API Key（默认发送 X-Api-Key 头）
liteorm-cli entity list --remote http://localhost:5000 --api-key "alice-key"

# API Key 登录换取 Bearer 票据模式
liteorm-cli entity list --remote http://localhost:5000 --api-key "alice-key" --api-key-login

# 通过环境变量提供 API Key（避免出现在命令行历史/进程参数）
export LITEORM_API_KEY=alice-key
liteorm-cli entity list --remote http://localhost:5000

# 自定义 API Key 请求头名称（对应服务端 RemoteAuthenticationOptions.ApiKeyHeader）
liteorm-cli entity list --remote http://localhost:5000 \
  --api-key "alice-key" --api-key-header X-Custom-Api-Key

# 用户名/密码登录（服务端配置 ValidateCredentials；密码推荐用 LITEORM_PASSWORD）
liteorm-cli entity list --remote http://localhost:5000 \
  --username alice --password demo-password

# 自定义登录路径（对应 RemoteServerOptions.SignInPath）
liteorm-cli entity list --remote http://localhost:5000 \
  --username alice --password demo-password --signin-path "api/custom/signin"

# 任意鉴权请求头（可重复传入；用于已有 Bearer Token 等）
liteorm-cli entity list --remote http://localhost:5000 \
  --header "Authorization: Bearer <access-token>"

# MCP stdio 服务同样适用；凭据会用于后续远程网关调用
liteorm-cli mcp serve --remote http://localhost:5000 --api-key "alice-key"
liteorm-cli mcp serve --remote http://localhost:5000 --username alice --password demo-password
```

- `--api-key` 与 `--username/--password` 互斥；`--header` 可附加额外请求头。
- `--header` 格式为 `Name: Value`，按第一个冒号分隔，可重复传多个请求头。
- 请求头/票据仅在发起远程调用时使用；CLI 不会在输出或日志中打印 API Key、密码或票据。
- 服务端鉴权配置方式（`RemoteAuthenticationOptions.ValidateApiKey` / `ValidateCredentials` + `app.UseRemoteAuthentication()`）见 [MCP 服务](./mcp.md) 与 [远程服务](./remote-service.md)。

SignIn 端点原始协议（CLI 与 `LiteOrm.Remote` 共用）：

```bash
# 用户名/密码（grantType=0）
curl -s http://localhost:5000/api/remote/signin \
  -H "Content-Type: application/json" \
  -d '{"grantType":0,"username":"alice","password":"demo-password"}'

# API Key 登录（grantType=1，由服务端 ValidateApiKey 校验）
curl -s http://localhost:5000/api/remote/signin \
  -H "Content-Type: application/json" \
  -d '{"grantType":1,"apiKey":"alice-key"}'
# 成功返回 {"Success":true,"Ticket":"..."}；后续请求携带 Authorization: Bearer <Ticket>
```

| 退出码 | 含义 |
|-|-|
| `0` | 成功 |
| `1` | 执行错误（网络、远程服务异常、实体不存在、参数校验失败等） |
| `2` | 用法错误（未知命令、缺少必填选项、缺少 `--remote`、写命令未带 `--allow-write`） |
| `130` | 用户取消（CancellationToken） |

所有成功结果默认输出格式化 JSON 到 stdout；错误输出到 stderr。

## 四、命令参考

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

### 4.1 元数据命令

```bash
liteorm-cli entity list --keyword User
liteorm-cli entity list --data-source SQLite
liteorm-cli entity describe User
liteorm-cli entity relations User
liteorm-cli service list --keyword User
liteorm-cli service describe IEntityViewService
```

- `entity describe` 展示列、主键、自增、时间戳、可插入/可更新列、关联表与表级索引。
- `entity relations` 展示实体的正向与反向关联关系（来源/目标实体及键属性映射）。
- `service describe` 展示服务方法/参数及权限摘要，支持泛型服务名与 `[ServiceMethod]` 别名规则。

### 4.2 Expr 校验

```bash
liteorm-cli expr validate --entity User --expr '{"==":[{"#":"Name"},{"@":"alice"}]}'
liteorm-cli expr validate --expr @filter.json --mode query
```

- `mode`：`query`（默认）、`minimum`、`any`。
- 仅校验表达式语法/结构，不生成或执行 SQL，也不校验列名/属性名；需要 `entity` 时校验实体是否存在，列名需对照 `entity describe` 的 `columns[].propertyName`。

### 4.3 数据读取

```bash
liteorm-cli data query --entity User \
  --filter '{">=":[{"#":"Age"},{"@":18}]}' \
  --order-by "Age:desc,Name:asc" --skip 0 --take 10 --include-total

liteorm-cli data count --entity User --filter @filter.json
liteorm-cli data get --entity User --id 1

# 动态投影查询：省略 --result-type 时按字典读取（SearchAsDict）
liteorm-cli data query-dynamic --entity User --select-expr @select.json

# 指定 --result-type 时按类型读取（SearchAs<TResult>）
liteorm-cli data query-dynamic --entity User --select-expr @select.json --result-type MyApp.UserSummary
```

- `--order-by` 支持 `Field:asc,Other:desc`、`-Field`（降序）、`Field desc`；字段名会按实体/视图属性校验，非法字段返回错误并列出可用字段。
- `--filter` 传入 LogicExpr JSON 或 `@file`，CLI 会先校验为逻辑表达式，非逻辑表达式会被拒绝。
- `data query-dynamic` 用于动态投影查询：`--select-expr <json|@file>` 必填，传入完整 `SelectExpr` JSON；省略 `--result-type` 时调用 `SearchAsDict` 返回按列名/别名索引的字典行，指定 `--result-type <type>` 时调用 `SearchAs<TResult>` 返回类型投影结果。
- `--id` 优先按 JSON 字面量解析：`123` → 数字、`true` → 布尔、`[1,"a"]` → 复合主键数组；解析失败按普通字符串处理，因此字符串主键可直接写 `--id abc`。
- `take` 受服务端 `MaxRows`（默认 200）限制。
- `--table-args a,b` 用于分表实体；`tableArgs` 透传到支持分表的 Common 接口。

### 4.4 数据写入

写操作有双重门控：

1. CLI 命令必须带 `--allow-write`；
2. 服务端必须通过 `ToolFilter` 允许对应写工具（如 `ToolFilter = name => true` 或按工具名放行）。

```bash
liteorm-cli data insert --entity User --data '{"name":"alice","age":18}' --allow-write
liteorm-cli data update --entity User --data '{"id":1,"name":"alice2","age":19}' --allow-write
liteorm-cli data delete --entity User --id 1 --allow-write
liteorm-cli data delete --entity User --filter @filter.json --allow-write
liteorm-cli data update-where --entity User --update-expr @update.json --allow-write
```

- `data update` 的 `--data` 必须包含主键。
- `data delete` 必须提供 `--id` 或 `--filter`，不接受空条件整表删除。
- `insert` / `update` 的 `--table-args` 仅对实现 `IArged` 的实体生效。

### 4.5 参数约定

- 所有 JSON 入参支持内联文本或 `@path` 从文件读取（如 `--expr @query.json`）。
- 实体 JSON 默认使用 Web 约定（camelCase 输出、大小写不敏感读取），字段名对应实体属性名。
- 输出结果与 MCP 工具返回的 DTO 一致（camelCase JSON）。

## 五、作为 MCP stdio 服务运行

```bash
liteorm-cli mcp serve --remote http://localhost:5000
# 需要鉴权时附加 API Key（直接携带或登录换取票据）或用户名/密码：
liteorm-cli mcp serve --remote http://localhost:5000 --api-key "alice-key"
liteorm-cli mcp serve --remote http://localhost:5000 --api-key "alice-key" --api-key-login
liteorm-cli mcp serve --remote http://localhost:5000 --username alice --password demo-password
# 开启写工具（服务端仍需通过 ToolFilter 允许写工具）：
liteorm-cli mcp serve --remote http://localhost:5000 --allow-write --api-key "alice-key"
```

客户端配置示例：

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

- stdout 仅输出 MCP JSON-RPC；启动信息与日志写入 stderr。
- 不带 `--allow-write` 时仅暴露 10 个只读工具；带 `--allow-write` 时暴露全部 15 个工具（含数据写工具与 `liteorm_service_invoke`），实际调用仍受服务端 `ToolFilter` 约束（自定义 `ToolFilter` 同样约束读工具，被拒绝时错误消息包含工具名与 `tool_disabled`）。
- 协议层由 SDK 的 `StdioServerTransport` 提供，服务名为 `liteorm-cli-mcp`。
- 更多 MCP 工具/资源配置见 [MCP 服务文档](./mcp.md)。

## 六、完整示例

```bash
export LITEORM_REMOTE=http://localhost:5000

# 1. 发现实体并查看结构
liteorm-cli entity list --keyword User
liteorm-cli entity describe User

# 2. 校验查询条件
liteorm-cli expr validate --entity User --expr '{">=":[{"#":"Age"},{"@":18}]}'

# 3. 查询
liteorm-cli data query --entity User \
  --filter '{">=":[{"#":"Age"},{"@":18}]}' \
  --order-by "Age:desc" --take 10 --include-total

# 4. 写入（需服务端允许写且命令带 --allow-write）
liteorm-cli data insert --entity User --data '{"name":"alice","age":18}' --allow-write
liteorm-cli data get --entity User --id 1
```

## 七、常见问题

| 现象 | 排查 |
|-|-|
| 退出码 `2` | 用法错误：检查 `--remote` / `LITEORM_REMOTE`、必填参数、写命令是否带 `--allow-write` |
| 退出码 `1` 且提示实体不存在 | 先执行 `entity list` 确认实体短名，再 `entity describe` |
| 写操作被拒绝 | 确认服务端 `ToolFilter` 已放行对应写工具（默认 `null` 只读：读工具放行，写工具与 `liteorm_service_invoke` 拒绝），且 CLI 带 `--allow-write`；自定义 `ToolFilter` 也约束读工具 |
| 工具被拒绝（`tool_disabled`） | 服务端自定义 `ToolFilter` 未放行该工具名；以错误消息中的 `liteorm_*` 工具名为准调整服务端 `ToolFilter`；`ToolFilter` 仅静态按工具名筛选，不提供按请求授权 |
| 结果过大（`output_too_large`） | 查询/读取结果超过服务端 `MaxOutputCharacters`（覆盖所有数据工具与资源读取）；减少行数/投影列或按策略调整服务端上限 |
| 连接失败 / HTTP 401 | 检查服务端地址、`api/remote/invoke` 或 `--invoke-path`；检查 `--api-key`/`LITEORM_API_KEY`、`--username/--password`、`--header` 或请求头/登录路径是否与服务端一致 |
| 登录失败（退出码 1） | 用户名/密码或 API Key 错误，或服务端未配置对应校验委托 | 核对凭据；确认服务端已配置 `ValidateCredentials` / `ValidateApiKey` 并在端点前调用 `UseRemoteAuthentication()` |
| HTTP 403 | 凭据有效但用户缺少访问角色，检查服务端凭据绑定用户的角色或授权策略 |
| MCP 客户端收不到响应 | 确认使用 `mcp serve`，stdout 没有被额外日志污染，stderr 查看服务端错误 |

## 八、项目结构、实现与测试

### 8.1 项目与依赖边界

`LiteOrm.Cli`（控制台程序，程序集 `liteorm-cli`，多目标框架 `net10.0` / `net11.0`，`IsAotCompatible=true`、`PublishAot=true`、`TrimMode=full`、`JsonSerializerIsReflectionEnabledByDefault=false`；项目仅引用 `LiteOrm.Mcp`，不引用 `LiteOrm.Remote`、DI 或服务端宿主包）：

| 文件 | 职责 |
|-|-|
| `CliApplication.cs` | 参数解析、命令分发、`HttpClient` 远程网关构造、鉴权请求头/登录处理、AOT 安全输出格式化与 MCP stdio 启动（SDK `StdioServerTransport`） |
| `RemoteLiteOrmMcpGateway.cs` | 基于 `HttpClient` 的轻量远程网关客户端：`ILiteOrmMcpGateway` → `RemoteInvocationRequest` JSON 协议（`RequestID`/`ServiceName`/`Method`/`Arguments`），响应经 `LiteOrmMcpJsonContext` 反序列化 |

### 8.2 远程网关客户端实现

- `RemoteLiteOrmMcpGateway` 直接 POST `RemoteInvocationRequest` JSON，不依赖 `LiteOrm.Remote` 的 Castle 动态代理与 `RemoteInvocationRequestConverter`。
- 请求参数与响应 DTO 通过 `LiteOrm.Mcp` 的源生成 `LiteOrmMcpJsonContext` 序列化/反序列化（PascalCase/camelCase 均兼容）；失败时读取 `RemoteInvocationResponse.Error.Message` 并抛出 `ServiceException`。
- 鉴权请求头按共享协议写入：API Key 使用 `RemoteAuthProtocol.SetApiKey`（默认 `X-Api-Key`）；用户名/密码或 API Key 登录换取票据使用 `RemoteAuthProtocol.SignInAsync` + `SetBearerTicket`（`Authorization: Bearer`）。
- 回包中的 `Result` 若为 `$type/$value` 包装会自动解包，与进程内网关返回内容保持一致。

### 8.3 作为 MCP stdio 服务的实现细节

- 协议层由 `LiteOrm.Mcp` 传递的 `ModelContextProtocol.Core` 提供：CLI 通过 `LiteOrmMcpServerBuilder.Apply` 装配 `McpServerOptions`，并使用 SDK 的 `StdioServerTransport` 与 `McpServer.Create(...)` 运行 stdio 服务，不引用 `LiteOrm.Remote.Server` 宿主包。
- 远程调用与输出均使用源生成 `LiteOrmMcpJsonContext`（`JsonSerializerIsReflectionEnabledByDefault=false`），在 NativeAOT 下无反射序列化依赖。
- 启动信息写 stderr，stdout 只输出 MCP JSON-RPC 响应。
- 工具清单由本地 `LiteOrmMcpOptions` 决定：不带 `--allow-write` 时仅暴露只读工具；带 `--allow-write` 时暴露全部 15 个工具（含 `liteorm_service_invoke`），实际调用仍受服务端 `ToolFilter` 约束（自定义 `ToolFilter` 也同样约束读工具）。

### 8.4 测试与验证

测试位于 `LiteOrm.Tests/Mcp`：

| 测试文件 | 覆盖内容 |
|-|-|
| `McpCliTests.cs` | `--help` / `--version`、缺少 `--remote`、写命令缺少 `--allow-write`；经真实 HTTP 调用远程网关验证 CLI `entity list`、`data insert/query/get/delete`；经 `StdioClientTransport` 启动 `liteorm-cli mcp serve` 验证 stdio MCP 端到端；断言 CLI 程序集不引用 `LiteOrm.Remote`/Castle/DI |
| `McpApiKeyAuthTests.cs` | API Key 直接携带/登录换取票据、用户名密码登录、无效凭据与 CLI 鉴权使用方式 |

运行 MCP / CLI 测试：

```bash
dotnet test LiteOrm.Tests/LiteOrm.Tests.csproj -f net11.0 -m:1 --filter "FullyQualifiedName~LiteOrm.Tests.Mcp"
```

## 相关链接

- [AI 助手数据访问（MCP 与 CLI）](../typical-applications/mcp-ai-data-access.md)（含统一鉴权、API Key / 用户名密码、MCP 客户端示例）
- [MCP 服务文档](./mcp.md)
- [远程服务](./remote-service.md)
- [AOT 支持](./aot.md)
- [Expr 序列化格式](../extensibility/expr-serialization.md)
