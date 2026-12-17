---
name: liteorm-mcp-cli
description: Use LiteOrm MCP tools or the liteorm-cli to inspect LiteOrm entity/service metadata, validate LiteOrm Expr JSON, and query or modify data through a LiteOrm.Remote.Server gateway. Trigger when a task needs LiteOrm schema discovery, Expr validation, data access, MCP server setup, or liteorm-cli commands.
---

# LiteOrm MCP / CLI

本 skill 指导 agent 通过 LiteOrm 的 MCP 服务或 `liteorm-cli` 访问业务数据。两者共享同一个网关契约 `ILiteOrmMcpGateway`，能力与参数语义一致：优先通过当前会话可用的 MCP 工具调用；若没有 MCP 连接，则通过 shell 执行 `liteorm-cli`。

完整文档：
- [AI 助手数据访问（MCP 与 CLI）](../../docs/typical-applications/mcp-ai-data-access.md)
- [MCP 服务文档](../../docs/advanced-topics/mcp.md)
- [CLI 使用文档](../../docs/advanced-topics/cli.md)

## 前置条件

- **MCP 模式**：MCP 客户端已连接到 LiteOrm MCP stdio 服务（`liteorm-cli mcp serve --remote <uri>`）或 HTTP 端点（`/mcp`）。
- **CLI 模式**：
  - 设置 `LITEORM_REMOTE=http://host:port` 或每条命令传 `--remote <uri>`。
  - 自定义远程调用路径时传 `--invoke-path <path>`（默认 `api/remote/invoke`）。
  - 服务端启用鉴权时使用 `--api-key <key>`（或环境变量 `LITEORM_API_KEY`，默认请求头 `X-Api-Key`）、`--api-key-header <name>`；加 `--api-key-login` 可用 API Key 登录换取 Bearer 票据；或使用 `--username <name> --password <password>`（环境变量 `LITEORM_USERNAME`/`LITEORM_PASSWORD`，`--signin-path` 默认 `api/remote/signin`）登录换取 Bearer 票据；或用可重复的 `--header "Name: Value"` 传 `Authorization: Bearer <token>` 等任意鉴权头。`mcp serve` 同样支持。
  - 只有明确需要写数据时才考虑 `--allow-write`，且服务端必须同时开启 `EnableWriteOperations = true`。
- 不要猜测实体名或列名；先列目录、再查结构。不要编造不存在的工具或参数。

## 安全与操作约束

1. **默认只读**：未获得用户明确确认时，不执行 `insert` / `update` / `delete` / `update-where`。
2. **写操作双重门控**：MCP 工具侧需要服务端/CLI 开启写能力；CLI 命令侧还需要 `--allow-write`。任一未开启都会失败。
3. **禁止误删**：`delete` 必须提供 `id` 或 `filter`；绝不要为了“先跑通”构造会命中全表的删除/更新条件。
4. **不执行任意 SQL**：LiteOrm MCP/CLI 只支持结构化 Expr 与实体接口，不支持原始 SQL 执行或 SQL 预览。
5. **分页限制**：`take` 受服务端 `MaxRows`（默认 200）限制；大结果集请主动分页并设置合理的 `take`。
6. **敏感数据**：输出可能包含业务数据，仅向用户展示必要字段/行；不要把连接串、令牌写入日志或回复。

## 推荐工作流程

1. **发现实体**：调用 `liteorm_list_entities`（可带 `keyword` / `dataSource`）或 `liteorm-cli entity list`。
2. **查看结构**：调用 `liteorm_describe_entity` 获取表名、列名/属性名、主键、自增、可写列、关联表；调用 `liteorm_list_services` / `liteorm_describe_service` 查看服务接口元数据。
3. **构造并校验条件**：用 Expr JSON 构造 `filter` 或 `updateExpr`，先调用 `liteorm_validate_expr`（`mode` 默认 `query`，可用 `minimum` / `any`）确认 `valid=true`。
4. **读取数据**：`liteorm_query` / `liteorm_count` / `liteorm_get`；按需使用 `orderBy`、`skip`、`take`、`includeTotal`、`tableArgs`。
5. **写入数据（仅在用户确认后）**：`liteorm_insert` / `liteorm_update` / `liteorm_update_where` / `liteorm_delete`，执行后核对返回的 `success`、`affected` 或回写主键。
6. **汇总结果**：向用户说明查询到的实体、条件、行数/影响行数与关键结果；出错时原样保留服务端错误信息并给出修正建议。

## MCP 工具与资源

### 元数据工具（只读）

| 工具 | 必填参数 | 可选参数 | 用途 |
|-|-|-|-|
| `liteorm_list_entities` | 无 | `keyword`, `dataSource` | 列出 `[Table]` 实体摘要（短名、表名、数据源、列数、主键） |
| `liteorm_describe_entity` | `entity` | 无 | 查看实体列、主键、自增、时间戳、可写列、关联表 |
| `liteorm_list_services` | 无 | `keyword` | 列出 `[Service]` 服务接口摘要 |
| `liteorm_describe_service` | `service` | 无 | 查看服务方法/参数元数据，支持泛型服务名（如 `IEntityViewService<User>`） |

### Expr 工具

- `liteorm_validate_expr`：`expr`（必填，JSON 对象或 JSON 字符串）、`entity?`、`mode?`（`query` 默认 / `minimum` / `any`）；返回 `valid`、`exprType`、`error?`。
- Expr JSON 使用 LiteOrm 极简格式，例如：
  ```json
  {"==":[{"#":"Name"},{"@":"alice"}]}
  ```
  `{"#":"Name"}` 引用属性，`{"@":value}` 表示变量值，常量标量直接裸写，`{"&":[...]}` / `{"|":[...]}` / `{"!":<expr>}` 表示逻辑组合，二元运算写作 `{"<op>":[Left,Right]}`。校验通过不代表已执行 SQL。

### 数据工具

| 工具 | 写 | 参数 | 返回 |
|-|-|-|-|
| `liteorm_query` | 否 | `entity`, `filter?`, `orderBy?`, `skip?`, `take?`, `tableArgs?`, `includeTotal?` | `items`, `count`, `total?`, `skip`, `take` |
| `liteorm_count` | 否 | `entity`, `filter?`, `tableArgs?` | `count` |
| `liteorm_get` | 否 | `entity`, `id`, `tableArgs?` | `found`, `entity?` |
| `liteorm_insert` | **是** | `entity`, `data`, `tableArgs?` | `success`, `entity`（含回写主键） |
| `liteorm_update` | **是** | `entity`, `data`, `tableArgs?` | `success` |
| `liteorm_delete` | **是** | `entity`, `id?` 或 `filter?`, `tableArgs?` | `success`, `affected` |
| `liteorm_update_where` | **是** | `entity`, `updateExpr`, `tableArgs?` | `affected` |

补充说明：
- `orderBy` 支持 `[{field, descending?}]` 或字符串 `"Age:desc,Name"`。
- `id`：单主键传标量（`1` 或 `"abc"`）；复合主键按主键属性顺序传数组。
- `data`：实体 JSON 对象（camelCase 或 PascalCase），`update` 时必须包含主键。
- `tableArgs`：分表表名参数；`insert`/`update` 仅对实现 `IArged` 的实体生效。
- 关闭写能力时，4 个写工具不会出现在 `tools/list` 中。

### 资源

- `liteorm://entities`、`liteorm://entities/{entity}`
- `liteorm://services`、`liteorm://services/{service}`

资源返回 `application/json` 文本，内容等同于对应元数据工具。

## CLI 快速参考

```bash
# 配置远端（或每条命令加 --remote http://host:port）
export LITEORM_REMOTE=http://localhost:5000

liteorm-cli entity list --keyword User
liteorm-cli entity describe User
liteorm-cli service list
liteorm-cli service describe IEntityViewService

liteorm-cli expr validate --entity User --expr '{"==":[{"#":"Name"},{"@":"alice"}]}'

liteorm-cli data query --entity User \
  --filter '{">=":[{"#":"Age"},{"@":18}]}' \
  --order-by "Age:desc" --skip 0 --take 10 --include-total

liteorm-cli data count --entity User --filter '{"==":[{"#":"Name"},{"@":"alice"}]}'
liteorm-cli data get --entity User --id 1

# 写操作：CLI 侧必须有 --allow-write，服务端也必须 EnableWriteOperations=true
liteorm-cli data insert --entity User --data '{"name":"alice","age":18}' --allow-write
liteorm-cli data update --entity User --data '{"id":1,"name":"alice2","age":19}' --allow-write
liteorm-cli data delete --entity User --id 1 --allow-write
liteorm-cli data update-where --entity User --update-expr @update.json --allow-write
```

约定：
- JSON 入参支持内联文本或 `@path` 文件。
- `--id` 优先按 JSON 字面量解析（`123` / `true` / `[1,"a"]`），解析失败按字符串处理。
- `--order-by` 支持 `Field:asc,Other:desc`、`-Field`、`Field desc`。
- 成功输出格式化 JSON 到 stdout；失败写 stderr。退出码：`0` 成功、`1` 执行错误、`2` 用法错误、`130` 取消。
- `liteorm-cli mcp serve [--allow-write]` 通过 SDK stdio 运行 MCP 服务，供 MCP 客户端以子进程方式连接。

## 常见失败与处理

- **缺少 remote / 用法错误**：退出码 `2`；检查 `--remote` 或 `LITEORM_REMOTE`，并补全必填参数。
- **HTTP 401 / 403**：确认 `--api-key`/`LITEORM_API_KEY` 或 `--header` 凭据有效、请求头名称与服务端一致、绑定用户具备所需角色。
- **实体未找到**：先重新 `liteorm_list_entities` 确认实体短名，再 `liteorm_describe_entity`。
- **Expr 非法**：根据 `liteorm_validate_expr` 返回的 `error` 修正字段名、操作符或 JSON 结构。
- **写操作被拒绝**：确认用户已授权写操作、CLI 命令带 `--allow-write`，且服务端 `EnableWriteOperations = true`。
- **连接失败 / HTTP 错误**：检查服务端地址、`api/remote/invoke` 路径、网络与认证配置；不要把错误中的敏感内容扩散。
