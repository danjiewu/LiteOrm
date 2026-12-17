# LiteOrm CLI 使用指南

`liteorm-cli` 是 LiteOrm 的独立命令行客户端，与 MCP 工具共享同一网关契约 `ILiteOrmMcpGateway`，用于查询实体/服务元数据、校验 Expr JSON、执行数据读写，以及作为 MCP stdio 服务端运行。

- 单一目标框架 `net10.0`，`IsAotCompatible=true`、`PublishAot=true`，可直接 NativeAOT 发布。
- 不依赖 `LiteOrm.Remote` / Castle 动态代理 / DI 容器，仅依赖 `LiteOrm.Mcp`（传递 `LiteOrm.Common` + `ModelContextProtocol.Core`）。
- 远程调用使用内置轻量 `HttpClient`，按 `RemoteInvocationRequest` JSON 协议访问 `LiteOrm.Remote.Server`。
- 完整设计见 [MCP 与 CLI 指令集及 MCP 服务扩展设计](../design/mcp-and-cli-commands.md)。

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
dotnet publish LiteOrm.Cli/LiteOrm.Cli.csproj -c Release -r win-x64 --self-contained
```

发布产物位于 `LiteOrm.Cli/bin/Release/net10.0/win-x64/publish/liteorm-cli.exe`，为原生可执行文件，无 JIT 运行时依赖。CLI 关闭了反射式 JSON 序列化（`JsonSerializerIsReflectionEnabledByDefault=false`），远程调用与输出均使用 `LiteOrm.Mcp` 的源生成 `LiteOrmMcpJsonContext`。

## 二、服务端准备

CLI 需要一个开启了远程网关的 `LiteOrm.Remote.Server` 服务端：

```csharp
using LiteOrm;
using LiteOrm.Remote.Server;

builder.Services.AddLiteOrm();
builder.Services.AddRemoteServer();
builder.Services.AddLiteOrmMcpGateway(options =>
{
    options.Assemblies = new[] { typeof(MyEntity).Assembly };
    options.EntityTypes = new[] { typeof(MyEntity) };
    options.EnableWriteOperations = false; // 需要 CLI 写操作时设为 true
});

var app = builder.Build();
app.MapRemoteInvokeEndpoint(); // 默认 api/remote/invoke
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
| `--allow-write` | 允许执行写数据命令，或向 MCP 客户端暴露写工具 |
| `--help`, `-h` | 显示帮助 |
| `--version`, `-v` | 显示版本 |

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
├─ service list           [--keyword <text>]
├─ service describe <name>[--service <name>]
├─ expr validate          --expr <json|@file> [--entity <name>] [--mode query|minimum|any]
├─ data query             --entity <name> [--filter <json|@file>] [--order-by "Field:asc,Other:desc"]
│                         [--skip <n>] [--take <n>] [--table-args a,b] [--include-total]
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
liteorm-cli service list --keyword User
liteorm-cli service describe IEntityViewService
```

- `entity describe` 展示列、主键、自增、时间戳、可插入/可更新列与关联表。
- `service describe` 展示服务方法/参数及权限摘要，支持泛型服务名与 `[ServiceMethod]` 别名规则。

### 4.2 Expr 校验

```bash
liteorm-cli expr validate --entity User --expr '{"$":"==","Left":{"#":"Name"},"Right":{"@":"alice"}}'
liteorm-cli expr validate --expr @filter.json --mode query
```

- `mode`：`query`（默认）、`minimum`、`any`。
- 仅校验表达式，不生成或执行 SQL；需要 `entity` 时校验实体是否存在。

### 4.3 数据读取

```bash
liteorm-cli data query --entity User \
  --filter '{"$":">=","Left":{"#":"Age"},"Right":{"@":18}}' \
  --order-by "Age:desc,Name:asc" --skip 0 --take 10 --include-total

liteorm-cli data count --entity User --filter @filter.json
liteorm-cli data get --entity User --id 1
```

- `--order-by` 支持 `Field:asc,Other:desc`、`-Field`（降序）、`Field desc`。
- `--id` 优先按 JSON 字面量解析：`123` → 数字、`true` → 布尔、`[1,"a"]` → 复合主键数组；解析失败按普通字符串处理，因此字符串主键可直接写 `--id abc`。
- `take` 受服务端 `MaxRows`（默认 200）限制。
- `--table-args a,b` 用于分表实体；`tableArgs` 透传到支持分表的 Common 接口。

### 4.4 数据写入

写操作有双重门控：

1. CLI 命令必须带 `--allow-write`；
2. 服务端必须配置 `EnableWriteOperations = true`。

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
# 开启写工具（服务端仍需 EnableWriteOperations=true）：
liteorm-cli mcp serve --remote http://localhost:5000 --allow-write
```

客户端配置示例：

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

- stdout 仅输出 MCP JSON-RPC；启动信息与日志写入 stderr。
- 不带 `--allow-write` 时仅暴露 8 个只读工具；带 `--allow-write` 时暴露全部 12 个工具，实际写入仍受服务端 `EnableWriteOperations` 约束。
- 协议层由 SDK 的 `StdioServerTransport` 提供，服务名为 `liteorm-cli-mcp`。
- 更多 MCP 工具/资源配置见 [MCP 服务文档](./mcp.md)。

## 六、完整示例

```bash
export LITEORM_REMOTE=http://localhost:5000

# 1. 发现实体并查看结构
liteorm-cli entity list --keyword User
liteorm-cli entity describe User

# 2. 校验查询条件
liteorm-cli expr validate --entity User --expr '{"$":">=","Left":{"#":"Age"},"Right":{"@":18}}'

# 3. 查询
liteorm-cli data query --entity User \
  --filter '{"$":">=","Left":{"#":"Age"},"Right":{"@":18}}' \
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
| 写操作被拒绝 | 确认服务端 `EnableWriteOperations = true`，且 CLI 带 `--allow-write` |
| 连接失败 / HTTP 错误 | 检查服务端地址、`api/remote/invoke` 或 `--invoke-path`、网络与认证配置 |
| MCP 客户端收不到响应 | 确认使用 `mcp serve`，stdout 没有被额外日志污染，stderr 查看服务端错误 |

## 相关链接

- [MCP 服务文档](./mcp.md)
- [MCP 与 CLI 指令集及 MCP 服务扩展设计](../design/mcp-and-cli-commands.md)
- [远程服务](./remote-service.md)
- [AOT 支持](./aot.md)
- [Expr 序列化格式](../extensibility/expr-serialization.md)
