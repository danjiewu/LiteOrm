---
name: liteorm-mcp-cli
description: 通过 LiteOrm MCP 服务远程发现实体/服务元数据、校验 LiteOrm Expr JSON、查询或维护业务数据（含动态投影查询）以及调用自定义服务方法。包含 LiteOrm MCP 的接入与鉴权、全部工具的参数与返回示例、Expr JSON 极简格式、内置函数参考及常见错误排查。当外部 agent 需要连接 LiteOrm MCP 服务、构造过滤条件、查询数据、调用业务服务或按用户确认执行写操作时使用。
---

# LiteOrm MCP 使用指南

本 skill 面向外部 agent，说明如何作为 MCP 客户端调用 LiteOrm MCP 服务完成远程数据查询与维护。所有操作都通过标准 MCP 工具完成：默认只读；写操作需服务端开放且用户明确确认。

> 当前 Expr 使用极简格式（v8.2.7+）。历史版本格式仅兼容读取，外部 agent 只应生成极简格式。

## 1. 接入 LiteOrm MCP 服务

LiteOrm MCP 服务以 `liteorm_` 开头的工具和 `liteorm://` 资源对外提供能力：元数据查询、Expr 校验、在线技能获取、数据查询与（可选开启的）数据写入、自定义服务方法调用。使用支持 MCP 的客户端连接部署方提供的地址即可。

### 1.1 Streamable HTTP

- 连接地址：部署方提供的 MCP 端点，通常为 `http://host:5000/mcp`（或 HTTPS）。
- 鉴权：需要时在请求头携带 `X-Api-Key: <api-key>` 或 `Authorization: Bearer <ticket>`。

常见 MCP 客户端配置：

```json
{
  "mcpServers": {
    "liteorm": {
      "type": "streamable-http",
      "url": "http://localhost:5000/mcp",
      "headers": {
        "X-Api-Key": "<api-key>"
      }
    }
  }
}
```

### 1.2 stdio 代理（通过 liteorm-cli）

无法直接连接 HTTP MCP 端点时，用 `liteorm-cli mcp serve` 代理到远程 LiteOrm 服务：

```json
{
  "mcpServers": {
    "liteorm": {
      "command": "liteorm-cli",
      "args": ["mcp", "serve", "--remote", "http://localhost:5000"],
      "env": {
        "LITEORM_API_KEY": "<api-key>"
      }
    }
  }
}
```

stdio 代理常用启动参数：

| 参数 | 说明 |
|------|------|
| `--remote <uri>` | 远程 LiteOrm 服务地址（也可用环境变量 `LITEORM_REMOTE`） |
| `--api-key <key>` | API Key（或环境变量 `LITEORM_API_KEY`） |
| `--api-key-header <name>` | API Key 请求头名（默认 `X-Api-Key`，也可用环境变量 `LITEORM_API_KEY_HEADER`） |
| `--api-key-login` | 用 API Key 调登录接口换取 Bearer 票据 |
| `--username <name>` / `--password <password>` | 用户名密码登录换取 Bearer 票据（也可用环境变量 `LITEORM_USERNAME` / `LITEORM_PASSWORD`） |
| `--signin-path <path>` | 登录接口路径（默认 `api/remote/signin`，可用环境变量 `LITEORM_SIGNIN_PATH`） |
| `--header "Name: Value"` | 附加任意 HTTP 请求头（可重复），例如 `--header "Authorization: Bearer <ticket>"` |
| `--allow-write` | 暴露写工具（含 `liteorm_service_invoke`）；服务端 `ToolFilter` 也必须允许对应工具，否则不会生效 |
| `--invoke-path <path>` | 远程调用路径（默认 `api/remote/invoke`） |

### 1.3 鉴权

- 鉴权为可选项，由服务端部署配置。需要时优先在请求头携带 API Key（默认请求头 `X-Api-Key`）。
- 需要 Bearer 票据时，可先调用登录接口 `POST /api/remote/signin`（默认路径，可用服务端配置或 CLI `--signin-path` 调整），请求体为 `{"grantType":0,"username":"alice","password":"<password>"}`（`grantType`：`0`=用户名密码，`1`=API Key，字段为 `apiKey`）；成功返回 `{"Success":true,"Ticket":"<ticket>"}`，后续请求携带 `Authorization: Bearer <ticket>`。使用 stdio 代理时可直接传 `--api-key-login`（需配合 `--api-key`）、`--username`/`--password`，由代理自动登录；`--api-key` 与 `--username`/`--password` 不能同时使用，`--header` 可重复用于附加自定义请求头。
- HTTP `401`：缺少或无效凭据，重新提供 API Key / Bearer 票据或重新登录。
- HTTP `403`：已认证但无权限（角色/策略不足），停止重试并提示用户。

## 2. 工具完整目录与调用示例

约定：
- 每个示例给出工具名与 `arguments` 参数对象；通过 MCP 客户端调用对应工具并传入该参数对象即可，返回结果为 JSON。
- 工具返回 JSON 结果；若客户端仅以文本展示，则解析文本中的 JSON。对象结果同时通过 `structuredContent` 返回（客户端支持时可直接读取）。
- 工具业务/参数错误通过结果中的 `isError=true` 返回：`content[0].text` 为错误消息 `message`，`structuredContent` 为 `McpToolError { errorCode, message, hint?, field? }`（`errorCode` 约定为 `invalid_argument`（`field` 指出出错参数）/`not_found`/`forbidden`/`tool_disabled`/`output_too_large`/`ambiguous`/`operation_not_allowed`/`internal_error`），按 `errorCode`、`field` 与 `hint` 修正后重试；未知工具名、无效资源 URI 等协议级错误返回 MCP error（`Invalid params`）。
- 若服务端下发业务约束说明（`instructions`），其中可能包含写前确认、禁止改价等要求，必须遵守。
- JSON 参数（`filter`、`expr`、`selectExpr`、`updateExpr`、`arguments`）既可直接传 JSON 对象（`arguments` 也可传数组），也可传 JSON 字符串；服务端统一归一化为 `JsonElement`，推荐直接传对象，避免二次转义。
- `entity` 参数推荐使用 `liteorm_list_entities` 返回的基础实体短名 `entityType`（尤其是写操作，写操作仍使用基础实体类型）；查询类工具也可传对应的视图短名 `viewType` 或类型全名，并会自动优先使用视图类型。Expr 的 `$table` / `$update.$table` 可省略，默认使用 `entity` 对应的类型（查询类优先 `viewType`，写操作使用基础实体）；显式指定时使用 `liteorm_list_entities` 返回的基础实体 `fullName`。
- `data` 为实体 JSON 对象，属性名 camelCase 或 PascalCase 均可（默认输出 camelCase）。
- 所有 `tableArgs` 仅在分表实体需要时使用，数组元素为字符串；`query` / `query_dynamic` / `count` / `get` / `delete` / `update_where` 会将该参数传入 LiteOrm 执行；`insert` / `update` 的分表参数由实体对象自身提供（实现 `IArged` 时），请求中的 `tableArgs` 当前不会传入调用。

### 2.1 元数据（只读）

| 工具 | 必填 | 可选 | 返回 |
|------|------|------|------|
| `liteorm_list_entities` | 无 | `keyword`, `dataSource` | 按基础实体聚合的 `entities[]`（每基础实体一行）：`entityType`、`viewType`、`fullName`、`description`、`tableName`、`dataSource`、`columnCount`、`primaryKeyColumns`；元数据读取失败被跳过的实体记录在 `skipped[]`（`entityType`/`reason`） |
| `liteorm_describe_entity` | `entity` | 无 | 实体结构（存在对应 `viewType` 时列与关联表优先基于视图解析）：`entityType`、`viewType`、`fullName`、`description`、`tableName`、`dataSource`、`columns[]`（含 `description`）、`primaryKeyColumns`、`identityColumn`、`timestampColumn`、`insertableColumns`、`updatableColumns`、`joins[]`、`indexes[]`（`name`、`columns[]`、`isUnique`）等 |
| `liteorm_describe_entity_relations` | `entity` | 无 | 实体正向/反向表关联图：`entityType`、`viewType`、`forward[]`、`reverse[]`，每条边含 `sourceEntity`、`targetEntity`、`keyPairs[]`（`sourcePropertyName`/`targetPropertyName`） |
| `liteorm_list_services` | 无 | `keyword` | `services[]`：`name`、`fullName`、`description`、`methodCount`、`allowAnonymous`、`allowRoles` |
| `liteorm_describe_service` | `service` | 无 | 服务结构：`name`、`fullName`、`description`、`isGeneric`、`allowAnonymous`、`allowRoles`、`methods[]`（`name`、`declaredName`、`returnType`、`description`、`isAsync`、`parameters[]` 含 `name`/`type`/`description`/`hasOutArgument`/`isCancellationToken`） |
| `liteorm_list_skills` | 无 | 无 | `skills[]`：`name`、`title`、`description`、`mimeType`；内置基础技能 `liteorm-basic` |
| `liteorm_get_skill` | `name` | 无 | `name`、`title`、`description`、`mimeType`、`content`（技能文本内容） |

**`liteorm_list_entities` 调用：**

```json
{
  "name": "liteorm_list_entities",
  "arguments": {"keyword": "Order"}
}
```

返回字段示例：

```json
{
  "entities": [
    {
      "entityType": "Order",
      "viewType": "OrderView",
      "fullName": "MyApp.Models.Order",
      "description": "订单",
      "tableName": "Orders",
      "dataSource": "Main",
      "columnCount": 8,
      "primaryKeyColumns": ["Id"]
    }
  ],
  "skipped": []
}
```

基础实体与名称以 `View` 结尾（大小写不敏感，前缀与基础实体同名）的视图聚合为一行：`entityType` 为基础实体短名（`entity` 入参的规范名称，写操作使用），`viewType` 为对应视图类型短名（无对应视图时为 `null`，查询类工具优先使用）；`keyword` 不区分大小写匹配实体名、视图名、全名与表名，`dataSource` 精确匹配（不区分大小写）。目录可能受服务端 `EntityFilter` 等配置筛选，仅返回已开放的实体；元数据读取失败的实体会被跳过并记录在 `skipped[]`（`entityType`/`reason`），服务端同时输出 warning 日志。

**`liteorm_describe_entity` 调用：**

```json
{
  "name": "liteorm_describe_entity",
  "arguments": {"entity": "Order"}
}
```

关键字段：
- `entityType` / `viewType`：基础实体类型短名与对应视图类型短名；`entity` 入参可传 `entityType`、`viewType` 或类型全名，查询类工具优先使用 `viewType`；`fullName` 为实际解析出的 schema 类型全名（存在视图时为视图类型全名）。注意：`$table` / `$update.$table` 可省略并默认使用 `entity` 对应类型；显式指定时应使用 `liteorm_list_entities` 返回的基础实体 `fullName`，不要使用此处的视图 `fullName`。
- `description`：实体描述（来自实体类型上的 `System.ComponentModel.DescriptionAttribute`；列、关联表、服务、方法、参数也有对应 `description`，未声明时为 `null`）。
- `syncTable` / `hasConstFilter`：表结构同步模式与是否定义固定筛选。
- `columns[]`：`propertyName`（Expr 中 `#` 必须用它）、`columnName`、`propertyType`、`description`、`dbType`、`mode`、`isPrimaryKey`、`isIdentity`、`isComputed`、`isTimestamp`、`isIndex`、`isUnique`、`allowNull`、`length`、`defaultValue`、`hasExpression`、`hasConstantFilter`。
- `joins[]`：已使用的关联表，含 `alias`、`tableName`、`entity`、`description`、`joinType`。
- 写操作参考 `insertableColumns` / `updatableColumns` / `identityColumn` / `timestampColumn`；不要写入未列出的列（计算列、只读列）。

**`liteorm_describe_entity_relations` 调用：**

```json
{
  "name": "liteorm_describe_entity_relations",
  "arguments": {"entity": "Order"}
}
```

返回实体关系图：`entityType`、`viewType`、`forward[]`（当前实体声明的关联）、`reverse[]`（引用当前实体的关联）。每条关联边包含 `sourceEntity`、`targetEntity` 与 `keyPairs[]`（`sourcePropertyName` → `targetPropertyName`），用于理解实体间如何关联并在构造条件时选择正确的属性。

**`liteorm_list_services` / `liteorm_describe_service` 调用：**

```json
{
  "name": "liteorm_list_services",
  "arguments": {"keyword": "Order"}
}
```

```json
{
  "name": "liteorm_describe_service",
  "arguments": {"service": "IEntityViewService<Order>"}
}
```

- `liteorm_list_services` 只列出非泛型定义的服务接口；`name` 为 `[Service].Name`（未配置时为接口名，与远程调用服务名一致），`keyword` 不区分大小写匹配接口类型名与 `fullName`（若 `[Service].Name` 与接口名不同，不会按该别名匹配）；`allowAnonymous`/`allowRoles` 反映权限配置。目录可能受服务端 `ServiceFilter` 筛选。
- `liteorm_describe_service` 的 `service` 支持非泛型短名/全名、`[Service].Name` 别名，以及 `IEntityViewService<Order>` 这样的泛型形式；返回 `name`、`fullName`、`description`、`isGeneric`、`allowAnonymous`、`allowRoles`、`methods[]`。`methods[]` 含 `name`（`[ServiceMethod].MethodName` 或方法名，即调用名）、`declaredName`（声明方法名）、`returnType`、`description`、`isAsync`、`parameters[]`；参数含 `name`、`type`、`description`、`hasOutArgument`、`isCancellationToken`。标注 `[ServiceMethod(IsService=false)]` 的方法不会暴露。调用服务方法使用 `liteorm_service_invoke`（见 2.5）；泛型方法在 `method` 中写成 `Method<Type,...>` 形式。

### 2.2 Expr 校验

`liteorm_validate_expr` 参数：

| 参数 | 必填 | 说明 |
|------|------|------|
| `expr` | 是 | Expr JSON（对象或 JSON 字符串） |
| `entity` | 否 | 可选实体名，用于校验实体存在 |
| `mode` | 否 | `query`（默认，允许完整 SELECT 查询片段及函数）/ `minimum`（仅基础值/逻辑/排序/分页，不允许函数）/ `any`（仅反序列化） |

返回：`valid`（bool）、`exprType`（解析出的表达式类型名）、`error`（失败时）。

```json
{
  "name": "liteorm_validate_expr",
  "arguments": {
    "entity": "Order",
    "expr": {
      "&": [
        {"==": [{"#": "CustomerName"}, {"@": "张三"}]},
        {"==": [{"#": "Status"}, {"@": "Pending"}]}
      ]
    }
  }
}
```

成功结果示例：`{"valid": true, "exprType": "And"}`（`exprType` 为 `ExprType` 枚举名，常见值有 `And`、`Or`、`Property`、`Table`、`Where`、`Select`、`Update`、`Delete`）。失败时 `valid=false` 且带 `error`。该工具只校验表达式语法/结构与实体存在性，不生成或执行 SQL，也不校验列名/属性名；列名需对照 `liteorm_describe_entity` 的 `columns[].propertyName`，格式不确定时可读取资源 `liteorm://expr-format`。
- `entity` 可选参数支持 `entityType`、`viewType` 或类型全名；实体不存在时返回 `valid=false` 与 `error`。
- `query` 模式仅允许 SELECT 查询相关节点，不能校验 `UpdateExpr`/`DeleteExpr`；校验这类完整语句请用 `any` 模式（仅验证可反序列化，不校验节点类型）。
- `mode` 非法或 `entity` 不存在时同样返回 `valid=false` 与 `error`，不会抛出工具级错误。

### 2.3 数据查询（只读）

| 工具 | 必填 | 可选 | 返回 |
|------|------|------|------|
| `liteorm_query` | `entity` | `filter`（LogicExpr JSON）、`orderBy`、`skip`、`take`、`tableArgs`、`includeTotal` | `items`、`count`、`total?`、`skip`、`take` |
| `liteorm_query_dynamic` | `entity`, `selectExpr` | `resultType`、`tableArgs`、`includeTotal` | `items`、`count`、`total?`、`skip`、`take` |
| `liteorm_count` | `entity` | `filter`、`tableArgs` | `count` |
| `liteorm_get` | `entity`, `id` | `tableArgs` | `found`、`entity?` |

查询类工具（`liteorm_query` / `liteorm_query_dynamic` / `liteorm_count` / `liteorm_get`）解析 `entity` 后会自动优先使用对应 `viewType`，因此传基础实体 `entityType` 即可查询并读取视图关联列；写操作仍使用基础实体类型。

`liteorm_query` 参数细节：
- `filter`：LogicExpr JSON（条件本身，不要包 `$where`）；不传表示不加条件。
- `orderBy`：两种形式任选：
  - 字符串：`"CreatedAt:desc,CustomerName"`（字段属性名，`:desc` 降序，默认升序）
  - 数组：`[{"field":"CreatedAt","descending":true},{"field":"CustomerName","descending":false}]`；数组元素也可用字符串，支持 `-CreatedAt` 前缀表示降序，对象项也接受 `desc`、`direction:"desc"`、`ascending:false`
  - 字段名会按实体/视图属性校验；非法字段返回工具错误（`errorCode=invalid_argument`）并在 `message` 中列出可用字段
- `skip`：默认 0。
- `take`：返回行数；不传、小于等于 0 或超过服务端 `MaxRows`（默认 200）时按上限截断。返回的 `take` 是实际使用值。
- `includeTotal`：为 `true` 时额外返回符合筛选条件的 `total`（可能增加一次 count 查询开销）。
- `tableArgs`：分表表名参数数组。

完整调用示例：

```json
{
  "name": "liteorm_query",
  "arguments": {
    "entity": "Order",
    "filter": {
      "&": [
        {"==": [{"#": "CustomerName"}, {"@": "张三"}]},
        {"in": [{"#": "Status"}, {"@": ["Pending", "Paid"]}]},
        {"contains": [{"#": "OrderNo"}, {"@": "A2026"}]}
      ]
    },
    "orderBy": [{"field": "CreatedAt", "descending": true}],
    "skip": 0,
    "take": 10,
    "includeTotal": true
  }
}
```

返回结果示例：

```json
{
  "items": [
    {"id": 1, "orderNo": "A2026001", "customerName": "张三", "status": "Pending", "amount": 268.0}
  ],
  "count": 1,
  "total": 1,
  "skip": 0,
  "take": 10
}
```

**`liteorm_query_dynamic`（动态投影查询）：**

当需要自定义投影列/别名、表达式或聚合计算、分组、排序分页，或普通 `liteorm_query` 无法表达的查询结构时使用。

| 参数 | 必填 | 说明 |
|------|------|------|
| `entity` | 是 | 实体或视图名称；解析后优先使用对应视图类型 |
| `selectExpr` | 是 | 完整 SelectExpr JSON（对象或 JSON 字符串），至少包含一个 `Selects` 投影项；结构见 4.5 |
| `resultType` | 否 | 省略、空白或其他值（如自定义 DTO、实体类型名、未知类型等）时调用 `SearchAsDict` 返回字典行（键为列名/别名）；仅当填写内部基础标量类型时调用 `SearchAs<TResult>` 返回标量投影（`items` 为标量数组），支持 C# 别名（`string`、`int`、`decimal`、`bool`、`long` 等）、`System.*` 简单名（如 `Int32`、`DateTime`、`Guid`、`Decimal`，大小写不敏感）或 CLR 全名；标量投影要求 `Selects` 恰好一项（否则明确报错） |
| `tableArgs` | 否 | 分表表名参数数组 |
| `includeTotal` | 否 | 为 `true` 时按 `selectExpr` 中的 `Where` 条件统计 `total` |

参数与返回约定：
- `selectExpr` 必须是完整 `SelectExpr`（不要传 `filter` 的 LogicExpr）；列引用 `#` 使用实体属性名 `propertyName`。
- `$table` 可以省略（例如 `$from: null`、`$where` 无来源或 `"$select": null`），省略时默认使用 `entity` 解析出的查询类型（存在 `viewType` 时优先视图类型）；显式指定时使用 `liteorm_list_entities` 返回的基础实体 `fullName`。查询的根表类型最终始终由 `entity` 解析出的查询类型决定（即使 `$table` 显式写了其他实体类型也会被替换），不要依赖 `$table` 切换查询实体。
- `entity` 传基础实体短名时可查询并投影视图关联列（如 `DeptName`）；`$table` 显式指定为该基础实体 `fullName` 时同样会按对应视图类型解析。
- `selectExpr` 顶层结构中 `$select` 的值是源片段，`Selects` 与 `$select` 同级；不要将 `Selects` 放进 `$select` 的值对象内部。
- `Section` 提供分页；返回的 `skip` 默认 0，`take` 始终为实际生效值（无 `Section` 或未提供有效 `Take` 时取 `MaxRows` 上限，有 `Section` 时截断到上限）。`count` 为当页行数，`total` 仅在 `includeTotal=true` 时返回。
- 字典结果键保持投影别名/列名大小写；`resultType` 为基础类型（如 `string`、`int`）时 `items` 为标量数组（如 `["alice","bob"]`），仅读取结果集第 0 列，因此必须只投影一列（`Selects` 多于一项会明确报错）；`resultType` 传入自定义类型、实体名或其他不支持的值不会报错，而是按字典行返回。
- 动态查询同样受 `MaxRows` 限制：`selectExpr` 未带 `Section` 时自动附加 `Section(0, MaxRows)`，已有 `Section` 的 `take` 会截断到上限；投影项总数（含 `NextSelects`）不能超过 `MaxSelectItems`（默认 64）；所有数据工具（`liteorm_query`/`liteorm_query_dynamic`/`liteorm_count`/`liteorm_get`）与资源读取输出序列化后的字符数不能超过 `MaxOutputCharacters`（默认 1,000,000），超限返回 `output_too_large` 错误不截断（资源读取以 MCP 协议错误返回，消息包含 `output_too_large` 与 `MaxOutputCharacters`）。

默认按字典读取（省略 `resultType`）：

```json
{
  "name": "liteorm_query_dynamic",
  "arguments": {
    "entity": "Order",
    "selectExpr": {
      "$select": {
        "$section": {
          "$orderby": {
            "$where": null,
            "Where": {
              "&": [
                {"==": [{"#": "Status"}, {"@": "Paid"}]},
                {">=": [{"#": "Amount"}, {"@": 100}]}
              ]
            }
          },
          "OrderBys": [{"Field": {"#": "Amount"}, "Asc": false}]
        },
        "Skip": 0,
        "Take": 20
      },
      "Selects": [
        {"Alias": "OrderNo", "Value": {"#": "OrderNo"}},
        {"Alias": "Amount", "Value": {"#": "Amount"}}
      ]
    },
    "includeTotal": true
  }
}
```

返回示例：

```json
{
  "items": [
    {"OrderNo": "A2026001", "Amount": 268.0}
  ],
  "count": 1,
  "total": 1,
  "skip": 0,
  "take": 20
}
```

指定基础标量 `resultType` 按标量读取（仅支持基础标量类型且 `Selects` 必须恰好一项）：

```json
{
  "name": "liteorm_query_dynamic",
  "arguments": {
    "entity": "Order",
    "selectExpr": {
      "$select": {
        "$where": {"$from": {"$table": "MyApp.Models.Order"}},
        "Where": {"==": [{"#": "Status"}, {"@": "Paid"}]}
      },
      "Selects": [
        {"Alias": "OrderNo", "Value": {"#": "OrderNo"}}
      ]
    },
    "resultType": "string"
  }
}
```

返回示例：`{"items":["A2026001"],"count":1,"skip":0,"take":1}`。多列投影或自定义 DTO/实体类型名等不支持的 `resultType` 会回退为字典方式返回，例如省略 `resultType` 时返回 `{"items":[{"OrderNo":"A2026001","Amount":268.0}],...}`。

**`liteorm_count`：**

```json
{
  "name": "liteorm_count",
  "arguments": {
    "entity": "Order",
    "filter": {"==": [{"#": "Status"}, {"@": "Pending"}]}
  }
}
```

返回：`{"count": 12}`。

**`liteorm_get`：**

```json
{
  "name": "liteorm_get",
  "arguments": {"entity": "Order", "id": 1}
}
```

- 单主键 `id` 传标量（数字/字符串等）；复合主键按主键属性顺序传数组，如 `{"entity":"OrderItem","id":[1,"SKU001"]}`。
- 返回 `{"found": true, "entity": {...}}`；未找到时 `found=false`（`entity` 为 `null`/缺省）。

### 2.4 数据写入（需服务端 ToolFilter 允许写工具 + 用户确认）

四个数据写工具均仅在服务端 `ToolFilter` 允许对应工具时出现（默认 `ToolFilter=null` 只读，不暴露写工具）；调用前先列出工具确认其存在，并向用户确认影响范围。写工具不会出现在只读实例中。自定义服务方法调用工具 `liteorm_service_invoke` 同样只在 `ToolFilter` 允许时暴露，说明见 2.5。

| 工具 | 必填 | 可选 | 返回 |
|------|------|------|------|
| `liteorm_insert` | `entity`, `data` | `tableArgs` | `success`、`entity`（含回写主键） |
| `liteorm_update` | `entity`, `data` | `tableArgs` | `success` |
| `liteorm_delete` | `entity`，且 `id` 或 `filter` 至少一个 | `tableArgs` | `success`、`affected` |
| `liteorm_update_where` | `entity`, `updateExpr` | `tableArgs` | `affected` |

**`liteorm_insert`：**

```json
{
  "name": "liteorm_insert",
  "arguments": {
    "entity": "Order",
    "data": {
      "orderNo": "A2026004",
      "customerName": "王五",
      "status": "Pending",
      "amount": 128.5
    }
  }
}
```

返回：`{"success": true, "entity": {"id": 4, "orderNo": "A2026004", "customerName": "王五", "status": "Pending", "amount": 128.5}}`（自增主键会回写到 `entity`）。`data` 中不要传计算列；主键若为自增可省略。

**`liteorm_update`：**

```json
{
  "name": "liteorm_update",
  "arguments": {
    "entity": "Order",
    "data": {"id": 1, "status": "Shipped", "amount": 268.0}
  }
}
```

`data` 必须包含主键；只修改传入的属性。返回：`{"success": true}`。

**`liteorm_delete`（按主键）：**

```json
{
  "name": "liteorm_delete",
  "arguments": {"entity": "Order", "id": 1}
}
```

**`liteorm_delete`（按条件）：**

```json
{
  "name": "liteorm_delete",
  "arguments": {
    "entity": "Order",
    "filter": {
      "&": [
        {"==": [{"#": "OrderNo"}, {"@": "A2026001"}]},
        {"==": [{"#": "Status"}, {"@": "Cancelled"}]}
      ]
    }
  }
}
```

返回：按 `id` 删除时为 `{"success": true|false, "affected": 1|0}`（`success` 表示是否删除成功）；按 `filter` 删除时为 `{"success": true, "affected": N}`（`affected` 可能为 0）。`id` 与 `filter` 至少提供一个，否则被拒绝；同时提供时 `id` 优先；不要构造会命中全表的条件。

**`liteorm_update_where`：**

```json
{
  "name": "liteorm_update_where",
  "arguments": {
    "entity": "Order",
    "updateExpr": {
      "$update": {},
      "Sets": [
        {"Status": {"@": "Processed"}},
        {"Amount": {"+": [{"#": "Amount"}, {"@": 1}]}}
      ],
      "Where": {"==": [{"#": "Status"}, {"@": "Pending"}]}
    }
  }
}
```

返回：`{"affected": 3}`。`updateExpr` 必须是完整 UpdateExpr JSON，包含 `$update`（`$table` 可省略，如写作 `{"$update": {}}` 或 `"$update": null`；写操作始终强制以 `entity` 对应的基础实体为目标表）、`Sets`、`Where`；显式指定 `$table` 时仍建议使用 `liteorm_list_entities` 返回的基础实体 `fullName`。

### 2.5 自定义服务方法调用（需服务端 ToolFilter 允许 + 用户确认）

`liteorm_service_invoke` 仅在服务端 `ToolFilter` 允许该工具（且 stdio 代理带 `--allow-write`）时出现在工具列表中，用于调用 `[Service]` 接口的公开方法。服务方法可能执行数据写入或其它有副作用的操作，调用前必须向用户确认目标服务、方法及参数。先用 `liteorm_list_services` / `liteorm_describe_service` 确认服务名、调用名和参数，不要猜测方法名；服务实现必须已在服务端 DI 容器注册（通过 `AddLiteOrm()` 自动注册或手动注册）。

| 参数 | 必填 | 说明 |
|------|------|------|
| `service` | 是 | 服务名：非泛型短名/全名/`[Service].Name`，或 `IEntityViewService<Order>` 等泛型服务名 |
| `method` | 是 | 调用名（`liteorm_describe_service` 返回的 `methods[].name`，即 `[ServiceMethod].MethodName` 或声明方法名）；泛型方法写成 `GetConfig<string,Order>` |
| `arguments` | 否 | 参数 JSON：按参数名传参的对象（大小写不敏感，推荐）或按声明顺序传参的数组，也可传 JSON 字符串；无参数方法可省略。`CancellationToken` 参数由服务端自动注入，不要传；可选参数省略时使用默认值 |

调用示例（命名参数）：

```json
{
  "name": "liteorm_service_invoke",
  "arguments": {
    "service": "McpCustomService",
    "method": "greet",
    "arguments": {"name": "Alice"}
  }
}
```

位置参数与泛型方法示例：

```json
{
  "name": "liteorm_service_invoke",
  "arguments": {
    "service": "McpCustomService",
    "method": "greet",
    "arguments": ["Bob", 2]
  }
}
```

```json
{
  "name": "liteorm_service_invoke",
  "arguments": {
    "service": "McpCustomService",
    "method": "echoGeneric<string>",
    "arguments": {"value": "hello"}
  }
}
```

返回：`{"result": <方法返回值>, "outArguments": [{"name": "<参数名>", "value": <输出值>}]}`。方法返回 `void`/`Task` 时 `result` 为 `null`；仅当存在带 `[ArgumentOut]` 标记且产生非空输出值的参数时返回 `outArguments`。

- **鉴权（fail-closed）**：服务或方法上的 `[ServicePermission]` 由 MCP 网关强制执行：`AllowAnonymous=true` 放行；声明 `[ServicePermission]` 且非 `AllowAnonymous` 时，若宿主未注册 `IUserContext` 或当前作用域不可用则直接拒绝；否则要求 `UserPrincipal.Identity.IsAuthenticated` 为 true，并在声明 `AllowRoles` 时要求命中其中任一角色，不满足返回权限错误（`errorCode=forbidden`）。MCP 调用不依赖 AOP 代理即可生效（宿主仍可叠加其它远程鉴权）。
- **参数校验**：缺少必填参数、未知参数（拼写错误）、参数无法反序列化、数组参数过多、方法不存在或同名方法有歧义都会返回 `isError=true` 与明确错误文本；未注册实现也会返回明确错误。服务方法抛出的业务异常会解包后作为工具错误返回。

### 2.6 资源（只读）

| URI | 内容 |
|-----|------|
| `liteorm://entities` | 实体目录摘要（等同 `liteorm_list_entities`） |
| `liteorm://entities/{entity}` | 实体结构（等同 `liteorm_describe_entity`） |
| `liteorm://relations/{entity}` | 实体正向/反向关联关系（等同 `liteorm_describe_entity_relations`） |
| `liteorm://services` | 服务目录摘要（等同 `liteorm_list_services`） |
| `liteorm://services/{service}` | 服务结构（等同 `liteorm_describe_service`） |
| `liteorm://skills` | 技能目录摘要（等同 `liteorm_list_skills`，`application/json`） |
| `liteorm://skills/{name}` | 指定技能的文本内容（等同 `liteorm_get_skill` 的 `content`，`text/markdown`） |
| `liteorm://expr-format` | Expr 极简格式说明与示例（`text/plain`，含属性/变量/逻辑/函数/`$select`/`$update` 等极简示例） |

服务端共内置 8 个资源（上述 4 个精确资源 `entities`、`services`、`skills`、`expr-format` 与 4 个模板 `entities/{entity}`、`relations/{entity}`、`services/{service}`、`skills/{name}`）；这些资源可在 MCP 客户端中读取，元数据与技能目录类资源返回 JSON 文本（与对应工具内容一致），`liteorm://skills/{name}` 返回 `text/markdown` 技能内容，`liteorm://expr-format` 返回 `text/plain` 极简格式示例。`{entity}` 支持 `entityType`、`viewType` 或类型全名，`{service}` 支持泛型服务名但路径段需 URL 编码（如 `liteorm://services/IEntityViewService%3COrder%3E`）；目标不存在或 URI 无效时返回 MCP `Invalid params` 错误。服务端也可注册自定义工具/资源/技能（同名覆盖内置），实际以 `tools/list`、`resources/list` 与 `resources/templates/list` 返回为准。

## 3. 推荐调用流程与安全约束

推荐流程：
1. 不确定实体/字段时，先调用 `liteorm_list_entities` / `liteorm_describe_entity`（或读取对应资源）；需要理解实体关系时调用 `liteorm_describe_entity_relations`；不要猜字段名。
2. 构造 `filter` 后先调用 `liteorm_validate_expr` 校验；需要计数时用 `liteorm_count`，分页用 `liteorm_query` 的 `skip`/`take`，必要时 `includeTotal=true`；需要自定义投影、聚合或完整 SelectExpr 时使用 `liteorm_query_dynamic`（用法见 2.3，可先用 `liteorm_validate_expr` 的 `query` 模式校验 `selectExpr` 结构）。
3. 写操作（`insert`/`update`/`delete`/`update_where`）以及自定义服务方法调用（`liteorm_service_invoke`）必须获得用户明确确认；执行前复述操作对象、条件、服务方法与参数，执行后向用户报告结果、成功与否、影响行数、回写主键或输出参数；写工具只在服务端 `ToolFilter` 允许且代理带 `--allow-write` 时可用，不存在则不要尝试调用。
4. 任何错误先根据错误文本修正参数；`401/403` 不要盲目重试。

安全约束：
- 默认只读；未获用户确认绝不写数据。
- `delete` 必须提供 `id` 或 `filter`；避免无条件更新（`update_where` 的 `Where` 必须写明确条件）；不要为了“先跑通”执行全表删除/更新。
- 不执行原始 SQL（MCP 服务不提供 SQL 执行）；`filter` 与 `updateExpr` 只使用结构化表达式。
- 运行期/用户输入值统一写成 `{"@": value}` 参数化变量；不要把外部输入拼成 SQL 或裸常量。
- `$fn` / `$agg` 禁止使用 `DROP`、`TRUNCATE`、`DELETE`、`INSERT`、`UPDATE`、`UNION`、`SET` 等名称；未注册函数会透传为 SQL 函数名，目标数据库未必支持，服务端也可能拒绝。
- 大结果集主动分页并设置合理 `take`（不超过服务端 `MaxRows`）；结果可能含敏感数据，只向用户展示必要字段。

---

## 4. Expr JSON 完整参考

MCP 数据工具中：
- `filter`（`liteorm_query` / `liteorm_count` / `liteorm_delete`）与 `liteorm_validate_expr` 的 `expr`：通常是 **LogicExpr JSON**。
- `updateExpr`（`liteorm_update_where`）：完整的 **UpdateExpr JSON**（必须含 `$update`、`Sets`、`Where`）。
- `liteorm_validate_expr` 的 `query` 模式还接受完整查询片段（`$from` / `$where` / `$select` 等，见 4.5）。

### 4.1 基本规则

- **使用属性名，不用数据库列名**：先调用 `liteorm_describe_entity` 查看 `columns[].propertyName`；名称匹配通常忽略大小写。
- **带表别名的属性**：`{"#":"u.Name"}`（点号前为别名，点号后为属性名）。
- **运行期值用 `{"@": value}`**：参数化，适合所有外部输入。
- **常量直接裸写**：`42`、`"abc"`、`true`、`[1,2,3]`、`null`（反序列化为 `IsConst=true` 常量）。
- **只允许极简格式**：历史版本格式仅兼容读取，新请求不得生成。
- **对象即语法**：JSON 对象被解析为表达式节点；字典类型常量必须写成 `{"$const": {...}}`。
- **类型化值**：`DateTime`、`DateTimeOffset`、`TimeSpan`、`Guid`、`byte[]` 用类型标记（见 4.2），否则可能只得到字符串。
- **嵌套即优先级**：二元运算固定为 `{"<op>":[Left,Right]}`，复杂运算通过嵌套表达。
- **`filter` 只写条件**：排序/分页由 `liteorm_query` 参数传入，不要把 `$section`/`$orderby` 塞进 `filter`。

### 4.2 标记与值表达式

| 标记 | 含义 | 示例 |
|-----|------|------|
| `#` | 属性引用 | `{"#":"Name"}`、`{"#":"u.Name"}` |
| `@` | 变量值（参数化，`IsConst=false`） | `{"@":42}`、`{"@":"alice"}` |
| 直接值 | 常量标量/数组/`null`（`IsConst=true`） | `42`、`"abc"`、`true`、`[1,2,3]`、`null` |
| `$const` | 常量字典（仅字典常量使用） | `{"$const":{"a":1}}` |
| `$datetime` 等 | 已映射 CLR 类型标记（常量） | `{"$datetime":"2024-01-15T10:30:45Z"}` |
| `<op>` | 二元运算 | `{"==":[{"#":"Age"},{"@":18}]}`、`{"+":[{"#":"X"},{"@":1}]}` |
| `&` / `\|` / `!` | 逻辑与 / 或 / 非 | `{"&":[...]}`、`{"\|":[...]}`、`{"!":<expr>}` |
| `$fn` / `$agg` | 普通函数 / 聚合函数 | `{"$fn":["ToUpper",{"#":"Name"}]}`、`{"$agg":["COUNT",{"#":"Id"}]}` |
| `$table` / `$from` / `$join` / `$where` / `$group` / `$having` / `$select` / `$orderby` / `$section` / `$update` / `$delete` / `$cte` | SQL 片段/语句节点 | 见 4.5 |
| `$` | 特殊表达式标记 | `{"$":"sql","Key":"...","Arg":...}`、`{"$":"unary","Distinct":...}`、`{"$":"set","List":[...]}` |

**常量值（`IsConst=true`）：**

```json
42
```
```json
"hello"
```
```json
true
```
```json
null
```
```json
[1, 2, 3]
```
```json
{"$const": {"a": 1}}
```
```json
{"$datetime": "2024-01-15T10:30:45Z"}
```
```json
{"$datetimeoffset": "2024-01-15T10:30:45+08:00"}
```
```json
{"$timespan": "01:00:00"}
```
```json
{"$guid": "6f9619ff-8b86-d011-b42d-00c04fc964ff"}
```
```json
{"$bytes": "AQID/w=="}
```

**变量值（`IsConst=false`，参数化）：**

```json
{"@": 42}
```
```json
{"@": "alice"}
```
```json
{"@": [1, 2, "a"]}
```
```json
{"@": null}
```
```json
{"@": {"$datetime": "2024-01-15T10:30:45Z"}}
```
```json
{"@": {"$guid": "6f9619ff-8b86-d011-b42d-00c04fc964ff"}}
```
```json
{"@": {"$bytes": "AQID/w=="}}
```

> `{"$bytes": "..."}` 内为 Base64 字符串。传递外部输入时优先使用 `{"@": ...}`，而不是裸常量。

### 4.3 操作符

**逻辑/比较操作符**（`LogicBinaryExpr`），左右两侧为值表达式：

| 操作符 | 含义 | 示例 |
|--------|------|------|
| `==` | 等于 | `{"==":[{"#":"Status"},{"@":"Pending"}]}` |
| `!=` | 不等于 | `{"!=":[{"#":"Deleted"},true]}` |
| `>` / `>=` / `<` / `<=` | 大于 / 大于等于 / 小于 / 小于等于 | `{">=":[{"#":"Age"},{"@":18}]}` |
| `in` | 属于集合或子查询 | `{"in":[{"#":"Status"},{"@":["Pending","Paid"]}]}` |
| `notin` | 不属于 | `{"notin":[{"#":"Role"},{"@":["Guest"]}]}` |
| `like` | LIKE 模式匹配（模式需自带通配符） | `{"like":[{"#":"Name"},{"@":"A%"}]}` |
| `notlike` | 不匹配 LIKE 模式 | `{"notlike":[{"#":"Name"},{"@":"Test%"}]}` |
| `contains` | 包含子串（自动加通配符并转义特殊字符） | `{"contains":[{"#":"Name"},{"@":"adm"}]}` |
| `notcontains` | 不包含子串 | `{"notcontains":[{"#":"Name"},{"@":"test"}]}` |
| `startswith` / `endswith` | 前缀 / 后缀匹配 | `{"startswith":[{"#":"Code"},{"@":"SO"}]}` |
| `notstartswith` / `notendswith` | 非前缀 / 非后缀匹配 | `{"notendswith":[{"#":"Code"},{"@":"X"}]}` |
| `regexp` | 正则匹配 | `{"regexp":[{"#":"Code"},{"@":"^[A-Z]{2}[0-9]+$"}]}` |
| `notregexp` | 正则不匹配 | `{"notregexp":[{"#":"Code"},{"@":"^X"}]}` |

特殊写法：
- **IS NULL / IS NOT NULL**：与 `null` 比较会自动生成：

  ```json
  {"==": [{"#": "DeletedAt"}, null]}
  ```

  ```json
  {"!=": [{"#": "DeletedAt"}, null]}
  ```

- **BETWEEN**：没有单独操作符，等价于 `>=` AND `<=`：

  ```json
  {"&": [
    {">=": [{"#": "Age"}, {"@": 18}]},
    {"<=": [{"#": "Age"}, {"@": 65}]}
  ]}
  ```

- **IN 子查询**：右侧也可以是完整 SQL 片段：

  ```json
  {"in": [
    {"#": "DeptId"},
    {"$select": {"$from": {"$table": "MyApp.Models.Department"}}, "Selects": [{"Value": {"#": "Id"}}]}
  ]}
  ```

**值运算操作符**（`ValueBinaryExpr`）：

| 操作符 | 含义 | 示例 |
|--------|------|------|
| `+` | 加法 | `{"+":[{"#":"Age"},{"@":1}]}` |
| `-` | 减法 | `{"-":[{"#":"EndTime"},{"#":"StartTime"}]}` |
| `*` | 乘法 | `{"*":[{"#":"Price"},{"#":"Quantity"}]}` |
| `/` | 除法 | `{"/":[{"#":"Total"},{"@":2}]}` |
| `%` | 取余 | `{"%":[{"#":"Id"},{"@":2}]}` |
| `||` | 字符串连接 | `{"||":[{"#":"FirstName"}," ",{"#":"LastName"}]}` |

> 字符串拼接推荐显式使用 `{"||": [...]}` 或 `{"$fn": ["Concat", ...]}`，不要依赖 `+` 做字符串拼接。

### 4.4 逻辑组合与函数

**逻辑组合：**

```json
{"&": [{"==": [{"#": "Status"}, {"@": "Pending"}]}, {">=": [{"#": "Amount"}, {"@": 100}]}]}
```
```json
{"|": [{"==": [{"#": "Status"}, {"@": "A"}]}, {"==": [{"#": "Status"}, {"@": "B"}]}]}
```
```json
{"!": {"==": [{"#": "IsDeleted"}, true]}}
```

**普通函数（`$fn: [函数名, 参数...]`）：**

```json
{"$fn": ["Now"]}
```
```json
{"$fn": ["ToUpper", {"#": "Name"}]}
```
```json
{"$fn": ["AddDays", {"$fn": ["Now"]}, {"@": -7}]}
```
```json
{"$fn": ["Substring", {"#": "Name"}, 0, 3]}
```
```json
{"$fn": ["Format", {"#": "CreatedTime"}, "yyyy-MM-dd"]}
```

**聚合函数（`$agg: [函数名, 参数...]`）：**

```json
{"$agg": ["COUNT", {"#": "Id"}]}
```
```json
{"$agg": ["SUM", {"#": "Amount"}]}
```
```json
{"$agg": ["SUM", {"$": "unary", "Distinct": {"#": "Amount"}}]}
```

**CASE WHEN 条件值：**

```json
{"$fn": [
  "CASE",
  {"<": [{"#": "Age"}, {"@": 18}]}, "Minor",
  {"<": [{"#": "Age"}, {"@": 60}]}, "Adult",
  "Senior"
]}
```

**窗口函数（`Over(内层函数, 分区列表, 排序列表, [frame])`）：**

```json
{"$fn": [
  "Over",
  {"$agg": ["SUM", {"#": "Amount"}]},
  {"$": "set", "List": [{"#": "DeptId"}]},
  {"$": "set", "List": [{"$": "orderbyitem", "Field": {"#": "CreatedTime"}, "Asc": true}]}
]}
```

- `$fn` 表示普通函数，`$agg` 表示聚合函数；两者数组第一个元素为函数名，其余为参数。
- 聚合参数中的 `DISTINCT` 用 `{"$": "unary", "Distinct": <expr>}` 表示。
- 标量 `Max` / `Min` 用 `$fn`（生成 `GREATEST` / `LEAST`，SQLite 为 `max` / `min`）；聚合 `MAX` / `MIN` 用 `$agg`。

### 4.5 特殊表达式、查询片段与 UpdateExpr

| 结构 | 极简 JSON 形状 | 说明 |
|------|----------------|------|
| 一元表达式 | `{"$":"unary","Distinct":<expr>}` | `DISTINCT`；其他一元运算不常用，建议用值运算替代 |
| 值集合 | `{"$":"set","List":[...]}` 或 `{"$":"set","Concat":[...]}` | `List` 用于列表/分区；`Concat` 用于拼接 |
| 动态 SQL 片段 | `{"$":"sql","Key":"ServerRegisteredKey","Arg":{...}}` | 必须由服务端预先注册 key；MCP 不提供任意 SQL；未注册时不要使用 |
| 外键 EXISTS | `{"$":"foreign",...}` | 结构复杂，不建议手写；MCP 外部 agent 通常不需要使用 |
| ORDER BY 项 | `{"Field":<expr>,"Asc":false}` | 内联到 `OrderBys`；省略 `Asc` 表示升序 |
| SELECT 项 | `{"Alias":"Name","Value":<expr>}` | 内联到 `Selects`；`Alias` 可省略 |
| CTE | `{"$cte":<SelectExpr>,"Alias":"ActiveUsers"}`；引用 `{"$cte":"ActiveUsers"}` | 同一别名首次完整定义、后续仅别名引用 |

**查询片段节点**（用于 `liteorm_validate_expr` 的 `query` 模式、`liteorm_query_dynamic` 的 `selectExpr` 或接受完整查询 Expr 的接口；MCP 数据工具的 `filter` 只接受 LogicExpr）：

| 节点 | 极简 JSON 形状（内层片段放在 `$标记` 的键值上，自身属性与 `$标记` 同级） |
|------|---------------------------------------------------------------------------|
| 表 TableExpr | `{"$table":"MyApp.Models.User","TableArgs":["202601"],"Alias":"u"}`，`TableArgs`/`Alias` 可省略 |
| FROM | `{"$from": <TableExpr 或 null>, "Joins":[...]}` |
| JOIN 项 | `{"$join": <TableExpr>, "On": <LogicExpr>, "JoinType":"Inner"}`，`JoinType` 可省略（默认 `Left`；可选 `Inner`/`Left`/`Right`/`Full`/`Cross`） |
| WHERE | `{"$where": <源片段或 null>, "Where": <LogicExpr>}` |
| GROUP BY | `{"$group": <源片段>, "GroupBys":[<ValueTypeExpr>, ...]}` |
| HAVING | `{"$having": <源片段>, "Having": <LogicExpr>}` |
| SELECT | `{"$select": <源片段>, "Selects":[{"Alias":"...","Value":<ValueTypeExpr>}, ...]}` |
| ORDER BY | `{"$orderby": <源片段>, "OrderBys":[{"Field":<ValueTypeExpr>,"Asc":false}, ...]}` |
| SECTION | `{"$section": <源片段>, "Skip":0, "Take":10}` |
| DELETE | `{"$delete": <TableExpr>, "Where": <LogicExpr>}` |
| UPDATE | `{"$update": <TableExpr>, "Sets":[{"属性名":<ValueTypeExpr>}, ...], "Where": <LogicExpr>}` |
| CTE 定义 | `{"$cte": <SelectExpr>, "Alias":"AliasName"}` |

完整查询片段示例（条件 → 排序 → 分页，最外层为 `$section`）：

```json
{
  "$section": {
    "$orderby": {
      "$where": null,
      "Where": {
        "&": [
          {"==": [{"#": "Status"}, {"@": 1}]},
          {">=": [{"#": "Amount"}, {"@": 100}]},
          {"contains": [{"#": "OrderNo"}, {"@": "SO2026"}]}
        ]
      }
    },
    "OrderBys": [
      {"Field": {"#": "Amount"}, "Asc": false},
      {"Field": {"#": "Id"}, "Asc": false}
    ]
  },
  "Skip": 20,
  "Take": 20
}
```

说明：
- 不指定表时 `$where` / `$from` 的值写 `null`，或将 `$table` 省略；在 MCP 动态查询与 `update_where` 中省略 `$table` 时默认使用 `entity` 解析出的类型（查询类优先 `viewType`，写操作使用基础实体）。多层片段通过各层 `$标记` 的键值嵌套，外层自身属性与 `$标记` 同级。
- MCP 查询工具的 `filter` 只传条件 LogicExpr 本身；要在 MCP 中排序/分页请用 `orderBy`、`skip`、`take` 参数。

**UpdateExpr JSON（`liteorm_update_where` 的 `updateExpr`，必须完整）：**

```json
{
  "$update": {"$table": "MyApp.Models.User"},
  "Sets": [
    {"Age": {"+": [{"#": "Age"}, {"@": 1}]}},
    {"UpdatedAt": {"$fn": ["Now"]}}
  ],
  "Where": {
    "&": [
      {"==": [{"#": "Status"}, {"@": "Pending"}]},
      {"<=": [{"#": "Age"}, {"@": 18}]}
    ]
  }
}
```

- `$table` 可省略；写操作始终强制以 `liteorm_update_where` 的 `entity` 对应基础实体为目标表。显式指定时仍建议使用 `liteorm_list_entities` 返回的基础实体 `fullName`（如 `MyApp.Models.User`），不要使用视图 schema 的 `fullName`。
- `Sets` 数组每个元素是单属性对象：键为属性名（不是列名），值为值表达式；`Where` 为 LogicExpr，必须写明确条件。

**DeleteExpr JSON**（仅当接口接受完整 Expr / `validate` `any` 模式时使用；MCP `liteorm_delete` 直接用 `id` 或 LogicExpr `filter`）：

```json
{
  "$delete": {"$table": "MyApp.Models.User"},
  "Where": {"==": [{"#": "Id"}, {"@": 123}]}
}
```

**NextSelects 集合运算（完整 `SelectExpr`，用于 `liteorm_query_dynamic` 或 `validate` 的 `query` 模式）：**

- 根 `SelectExpr` 使用 `$select` + `Selects`，并可通过 `NextSelects` 数组追加集合运算分支。
- `NextSelects` 每个元素都是完整的 `SelectExpr`（包含自己的 `$select` 源片段和 `Selects`），并带 `SetType` 属性。
- `SetType` 取值（字符串，大小写不敏感）：`UnionAll`（默认，省略时即 `UnionAll`）、`Union`、`Intersect`、`Except`；表示当前分支与前一个查询之间的集合运算符（Oracle 的 `Except` 映射为 `MINUS`）。
- 各分支的投影列数量、顺序和类型必须兼容；分支 `$table` 使用完整实体类型名，并显式指定 `$from`。
- 分页 `Section` 放在根查询源片段中；所有分支的 `Selects` 投影项总数计入 `MaxSelectItems`；`includeTotal` 按根查询 `Where` 统计。

```json
{
  "name": "liteorm_query_dynamic",
  "arguments": {
    "entity": "Order",
    "selectExpr": {
      "$select": {
        "$section": {
          "$from": {"$table": "MyApp.Models.Order"},
          "Skip": 0,
          "Take": 50
        }
      },
      "Selects": [
        {"Alias": "Code", "Value": {"#": "OrderNo"}}
      ],
      "NextSelects": [
        {
          "$select": {"$from": {"$table": "MyApp.Models.Refund"}},
          "Selects": [{"Alias": "Code", "Value": {"#": "RefundNo"}}],
          "SetType": "UnionAll"
        },
        {
          "$select": {"$from": {"$table": "MyApp.Models.Adjustment"}},
          "Selects": [{"Alias": "Code", "Value": {"#": "AdjustmentNo"}}],
          "SetType": "Except"
        }
      ]
    }
  }
}
```

多分支按数组顺序依次组合：`第一分支 + SetType1 + 第二分支 + SetType2 + 第三分支 ...`。分页 `Section` 放在根查询源片段中，MCP 会按整体结果截断；当前 SQL 生成不支持在集合运算根/分支中设置 `OrderBy`（会生成在 UNION 之前），如需排序请在客户端处理或改用单查询。

### 4.6 内置函数完整参考

LiteOrm 为各数据库注册了常用函数处理器；未注册函数走默认渲染 `函数名(参数)`（标准 SQL 同名函数如 `ABS`、`ROUND`、`FLOOR`、`SQRT`、`COALESCE` 等可直接用 `$fn` 透传，但需目标数据库支持）。下表的函数名大小写不敏感，建议保持列出的写法。

**系统与条件函数：**

| 函数名 | 参数 | 说明 | JSON 示例 |
|--------|------|------|-----------|
| `Now` | 无 | 当前时间戳 | `{"$fn":["Now"]}` |
| `Today` | 无 | 当前日期 | `{"$fn":["Today"]}` |
| `CASE` | `条件1, 结果1, [条件2, 结果2, ...], [ELSE结果]` | 条件分支；偶数个参数时每两个一组，奇数个参数时最后一个为 ELSE | `{"$fn":["CASE",{"<":[{"#":"Age"},{"@":18}]},"Minor","Adult"]}` |
| `CAST` | `expr, type` | 类型转换；JSON 中因第二参数需类型元数据不推荐手写 | — |

**聚合函数（使用 `$agg`）：**

| 函数名 | 参数 | 说明 | JSON 示例 |
|--------|------|------|-----------|
| `COUNT` | `expr`（如 `{"#":"Id"}` 或常量 `1`） | 计数；`DISTINCT` 用一元表达式包裹参数 | `{"$agg":["COUNT",{"#":"Id"}]}`；`{"$agg":["COUNT",{"$":"unary","Distinct":{"#":"Id"}}]}` |
| `SUM` | `expr` | 求和 | `{"$agg":["SUM",{"#":"Amount"}]}` |
| `AVG` | `expr` | 平均值 | `{"$agg":["AVG",{"#":"Amount"}]}` |
| `MAX` | `expr` | 最大值（聚合；标量 `Max` 用 `$fn`） | `{"$agg":["MAX",{"#":"Amount"}]}` |
| `MIN` | `expr` | 最小值（聚合；标量 `Min` 用 `$fn`） | `{"$agg":["MIN",{"#":"Amount"}]}` |
| `StringAgg` | `expr, separator, [orderBy]` | 字符串聚合；各方言分别生成 `LISTAGG` / `GROUP_CONCAT` / `STRING_AGG` / `group_concat` | `{"$agg":["StringAgg",{"#":"Name"},", "]}` |

**日期时间函数：**

| 函数名 | 参数 | 说明 | JSON 示例 |
|--------|------|------|-----------|
| `AddSeconds` / `AddMinutes` / `AddHours` / `AddDays` / `AddMonths` / `AddYears` | `dateExpr, amount` | 日期加减；`amount` 为负数表示减 | `{"$fn":["AddDays",{"$fn":["Now"]},{"@":-7}]}` |
| `DateDiffSeconds` / `DateDiffMinutes` / `DateDiffHours` / `DateDiffDays` / `DateDiffMilliseconds` | `endExpr, startExpr` | 返回 `end - start` 的时间差（单位见函数名） | `{"$fn":["DateDiffDays",{"#":"EndTime"},{"#":"StartTime"}]}` |
| `TotalSeconds` / `TotalMinutes` / `TotalHours` / `TotalDays` / `TotalMilliseconds` | `timeSpanExpr` | 将 TimeSpan 值转换为对应单位总时长 | `{"$fn":["TotalSeconds",{"#":"Duration"}]}` |
| `Format` | `value, format` | 按 .NET/C# 格式字符串格式化日期/时间（各方言转换实现；SQL Server 使用原生 FORMAT） | `{"$fn":["Format",{"#":"CreatedTime"},"yyyy-MM-dd"]}` |

**字符串与正则函数：**

| 函数名 | 参数 | 说明 | JSON 示例 |
|--------|------|------|-----------|
| `ToLower` | `str` | 转小写 | `{"$fn":["ToLower",{"#":"Name"}]}` |
| `ToUpper` | `str` | 转大写 | `{"$fn":["ToUpper",{"#":"Name"}]}` |
| `Trim` | `str [, chars]` | 去首尾空白，或去指定字符 | `{"$fn":["Trim",{"#":"Name"}]}` |
| `TrimStart` | `str [, chars]` | 去左侧空白/字符 | `{"$fn":["TrimStart",{"#":"Name"}]}` |
| `TrimEnd` | `str [, chars]` | 去右侧空白/字符 | `{"$fn":["TrimEnd",{"#":"Name"}]}` |
| `IndexOf` | `str, substr [, startIndex]` | 子串首次位置，0 基 | `{"$fn":["IndexOf",{"#":"Name"},"a"]}` |
| `Substring` | `str, startIndex [, length]` | 截取子串，startIndex 为 0 基 | `{"$fn":["Substring",{"#":"Name"},0,3]}` |
| `Remove` | `str, length` | 生成 `LEFT(str, length)`（取左侧字符） | `{"$fn":["Remove",{"#":"Code"},4]}` |
| `Char` | `code` | 字符编码转字符 | `{"$fn":["Char",65]}` |
| `Concat` | `arg1, arg2, ...` | 拼接多个值 | `{"$fn":["Concat",{"#":"FirstName"}," ",{"#":"LastName"}]}` |
| `Length` | `str` | 字符串长度；MySQL 用 `CHAR_LENGTH`，SQL Server 用 `LEN`，其他方言透传 `Length` | `{"$fn":["Length",{"#":"Name"}]}` |
| `REGEXP_LIKE` | `input, pattern` | 正则匹配；也可直接用逻辑操作符 `regexp` | `{"$fn":["REGEXP_LIKE",{"#":"Name"},"^[A-Z]+$"]}` |
| `REGEXP_REPLACE` | `input, pattern, replacement` | 正则替换 | `{"$fn":["REGEXP_REPLACE",{"#":"Name"},",\\d+","#"]}` |
| `REGEXP_SUBSTR` | `input, pattern` | 提取首个匹配子串 | `{"$fn":["REGEXP_SUBSTR",{"#":"Name"},"\\d+"]}` |
| `REGEXP_INSTR` | `input, pattern` | 匹配起始位置（数据库原生多为 1 基） | `{"$fn":["REGEXP_INSTR",{"#":"Name"},"\\d+"]}` |
| `REGEXP_COUNT` | `input, pattern` | 匹配次数 | `{"$fn":["REGEXP_COUNT",{"#":"Name"},"\\d+"]}` |

> 正则函数是否可用取决于数据库方言支持；跨方言优先用比较操作符 `regexp` / `notregexp`。

**数学函数：**

| 函数名 | 参数 | 说明 | JSON 示例 |
|--------|------|------|-----------|
| `Pow` | `x, y` | 幂（POWER） | `{"$fn":["Pow",{"#":"X"},{"@":2}]}` |
| `Ceiling` | `x` | 向上取整 | `{"$fn":["Ceiling",{"#":"Amount"}]}` |
| `Truncate` | `x` | 截断小数 | `{"$fn":["Truncate",{"#":"Amount"}]}` |
| `Log` | `x` | 自然对数（Oracle/PostgreSQL 为 LN） | `{"$fn":["Log",{"#":"X"}]}` |
| `Log10` | `x` | 以 10 为底对数 | `{"$fn":["Log10",{"#":"X"}]}` |
| `Atan2` | `y, x` | 反正切（SQL Server 为 ATN2） | `{"$fn":["Atan2",{"#":"Y"},{"#":"X"}]}` |
| `Max`（标量） | `a, b, ...` | 非聚合时生成 GREATEST（SQLite 为 max）；聚合最大值用 `$agg` | `{"$fn":["Max",{"#":"UpdatedAt"},{"#":"CreatedAt"}]}` |
| `Min`（标量） | `a, b, ...` | 非聚合时生成 LEAST（SQLite 为 min）；聚合最小值用 `$agg` | `{"$fn":["Min",{"#":"StartAt"},{"#":"EndAt"}]}` |
| `Abs` / `Round` / `Floor` / `Sqrt` / `Sin` / `Cos` / `Tan` / `Exp` / `Sign` 等 | 按函数定义 | 标准 SQL 同名函数透传为 `函数名(参数)`；需目标数据库支持 | `{"$fn":["Abs",{"#":"Balance"}]}`、`{"$fn":["Round",{"#":"Amount"},{"@":2}]}` |

**JSON 函数：**

| 函数名 | 参数 | 说明 | JSON 示例 |
|--------|------|------|-----------|
| `JsonExtract` | `jsonExpr, path` | 提取 JSON 节点 | `{"$fn":["JsonExtract",{"#":"Extra"},"$.profile"]}` |
| `JsonValue` | `jsonExpr, path` | 提取标量值 | `{"$fn":["JsonValue",{"#":"Extra"},"$.level"]}` |
| `JsonQuery` | `jsonExpr, path` | 提取 JSON 子文档/数组 | `{"$fn":["JsonQuery",{"#":"Extra"},"$.tags"]}` |
| `JsonContains` | `jsonExpr, candidate` | 判断 JSON 是否包含候选（MySQL / PostgreSQL；其他方言视支持情况） | `{"$fn":["JsonContains",{"#":"Extra"},"{\"a\":1}"]}` |
| `JsonObject` | `key1, value1, ...` | 构造 JSON 对象 | `{"$fn":["JsonObject","name",{"#":"Name"}]}` |
| `JsonArray` | `value1, value2, ...` | 构造 JSON 数组 | `{"$fn":["JsonArray",{"#":"A"},{"#":"B"}]}` |
| `IsJson` | `expr` | 校验是否为合法 JSON（SQLite/MySQL/Oracle/SQL Server；PostgreSQL 用其他方式） | `{"$fn":["IsJson",{"#":"Extra"}]}` |

**PostgreSQL 专用函数：** `ANY(array)`、`array_to_string`、`array_append`、`jsonb_contains`、`jsonb_extract_path`、`jsonb_extract_path_text`、`jsonb_build_object`、`jsonb_build_array`（仅在 PostgreSQL 数据源使用；数组参数建议用 `{"@":[...]}` 绑定）。

**窗口函数：**

窗口表达式统一用 `Over`，形如 `{"$fn":["Over", 窗口函数, 分区列表, 排序列表?, frame?]}`。按部门分区、按创建时间升序的累计金额示例：

```json
{"$fn": [
  "Over",
  {"$agg": ["SUM", {"#": "Amount"}]},
  {"$": "set", "List": [{"#": "DeptId"}]},
  {"$": "set", "List": [{"$": "orderbyitem", "Field": {"#": "CreatedTime"}, "Asc": true}]}
]}
```

| 函数名 | 参数 | 说明 |
|--------|------|------|
| `Over` | `func, partitionByList, [orderByList], [frame]` | 窗口函数包装；生成 `func(...) OVER (PARTITION BY ... ORDER BY ... frame)` |
| `RowsBetween` / `RangeBetween` | `begin [, end]` | 窗口帧边界：`null` 为无边界，负数 `-n` 为 `n PRECEDING`，`0` 为 `CURRENT ROW`，正数 `n` 为 `n FOLLOWING`；两参数生成 `BETWEEN begin AND end`，如 `{"$fn":["RowsBetween",-6,0]}` |
| `ROW_NUMBER` / `RANK` / `DENSE_RANK` / `LAG` / `LEAD` / `NTILE` / `FIRST_VALUE` / `LAST_VALUE` 等 | 按函数定义 | 作为普通 `$fn` 透传，配合外层 `Over` 使用（各数据库支持程度不同） |

说明：
- `Over` 外层的 `$fn` 中的内层聚合使用 `$agg`；分区/排序参数为 `{"$":"set","List":[...]}`。
- 窗口/聚合函数通常用于 `$select` 投影或 HAVING；`liteorm_query.filter` 是 WHERE 行级条件，不能直接放聚合函数。

## 5. 常见错误与排查

- **工具返回实体不存在错误**：先 `liteorm_list_entities` / `liteorm_describe_entity` 确认实体短名/全名；`entity` 参数用 `entityType`（或 `viewType`）；若目录中也没有，可能该实体未在服务端开放（`EntityFilter`/`Assemblies` 配置），或元数据读取失败被跳过（检查 `skipped[]` 与服务端 warning 日志）。
- **字段非法或查询报列不存在**：确认使用 `propertyName` 而不是 `columnName`，且大小写与元数据一致（匹配通常忽略大小写）；别名引用写成 `{"#":"u.Name"}`。
- **Expr 解析失败**：确认是极简格式：`{"<op>":[Left,Right]}`、`{"&":[...]}`、`{"$fn":[...]}`、`{"$agg":[...]}`；`filter` 是 LogicExpr 本身，不要包 `$where`；先调用 `liteorm_validate_expr`。
- **函数调用失败**：仅使用 4.6 节列出的内置函数；禁止 `DROP`、`TRUNCATE`、`DELETE`、`INSERT`、`UPDATE`、`UNION`、`SET` 等名称；未注册函数数据库未必支持。
- **`update_where` 报无效 UpdateExpr**：必须提供完整 `{"$update":{"$table":"<fullName>"},"Sets":[...],"Where":{...}}` 或省略 `$table` 的 `{"$update":{},"Sets":[...],"Where":{...}}`；`Sets` 是单属性对象数组；写操作始终强制以 `entity` 对应实体为目标表，显式 `$table` 建议使用 `liteorm_list_entities` 返回的基础实体 `fullName` 而非短名。
- **日期/Guid/字节数组比较失败**：使用 `{"@":{"$datetime":"..."}}`、`{"@":{"$guid":"..."}}`、`{"@":{"$bytes":"..."}}` 等类型标记。
- **`LIKE` 与 `CONTAINS` 混淆**：`contains`/`startswith`/`endswith` 自动加通配符并转义；`like` 需自行提供 `%`/`_` 模式。
- **`Substring`/`IndexOf` 索引偏移错误**：按 0 基书写，引擎/方言处理器负责转换，不要手动 +1/-1。
- **`liteorm_query_dynamic` 报 SelectExpr 错误**：`selectExpr` 必须是完整 SelectExpr（含至少一个 `Selects`），不能传 LogicExpr/filter；`resultType` 仅支持基础标量类型（别名如 `string`/`int`、`System.*` 简单名如 `Int32`/`DateTime`；标量只取第 0 列且 `Selects` 必须恰好一项）；省略 `resultType` 或传入自定义 DTO、实体名、未知类型等其他值时按字典方式返回（`SearchAsDict`），需要字典结果时直接省略 `resultType`；$table 可省略并默认使用 `entity` 对应类型，显式指定时用 `liteorm_list_entities` 返回的基础实体 `fullName`。
- **`liteorm_query_dynamic` 报投影项超限**：`SelectExpr` 投影项总数超过 `MaxSelectItems`；减少投影列或收窄投影范围。
- **数据工具或资源读取报 `output_too_large`**：结果序列化后超过 `MaxOutputCharacters`（覆盖所有数据工具与资源读取，不截断）；减少投影列、收窄列类型、降低 `MaxRows` 或缩减资源读取范围；动态查询未带 `Section` 时默认只返回 `MaxRows` 行。
- **`id` 找不到记录**：单主键传标量；复合主键按 `primaryKeyColumns` 顺序传数组；数字主键不要传成带空格的字符串。
- **工具不存在或直接调用网关方法报 `tool_disabled`**：服务端 `ToolFilter` 未允许该工具（默认 `ToolFilter=null` 只读：读工具放行，写工具与 `liteorm_service_invoke` 拒绝）；`ToolFilter` 同时约束所有读/写/服务调用网关方法且仅按工具名静态筛选，不提供按请求授权；写工具还需 stdio 代理带 `--allow-write`。只读场景不要尝试写，按 `tool_disabled` 停止调用对应工具。
- **`liteorm_service_invoke` 报未注册服务**：服务实现未在服务端 DI 容器注册（需通过 `AddLiteOrm()` 的 `[AutoRegister]` 自动注册或手动注册实现类）。
- **`liteorm_service_invoke` 报参数/方法错误**：先用 `liteorm_describe_service` 核对 `methods[].name`、参数名与类型；`CancellationToken` 不要传；泛型方法写成 `Method<Type>`，类型参数默认仅从目录白名单解析（服务端未开启 `UseGlobalType` 时，自定义类型需列入目录或使用目录内全名）；方法别名冲突时返回 `ambiguous`（`field=method`）。
- **`liteorm_service_invoke` 报权限不足**：`[ServicePermission]` 要求已认证用户及指定角色；检查宿主是否注册 `IUserContext` 且当前作用域可用、用户主体已认证、角色匹配（声明 `[ServicePermission]` 且非 `AllowAnonymous` 时，未注册或不可用 `IUserContext` 会直接拒绝，fail-closed）。
- **`liteorm_query` 报未知 `orderBy` 字段**：错误 `message` 会列出可用字段；按错误提示或 `liteorm_describe_entity` 的 `columns[].propertyName` 修正，不要猜测字段名。
- **校验通过但查询仍报字段错误**：`liteorm_validate_expr` 只校验语法/结构，不校验列名；先对照 `liteorm_describe_entity` 的 `columns[].propertyName` 核对属性名。
- **`tableArgs` 无效**：仅分表实体（通常实现 `IArged`）需要，按分表字段对应顺序传字符串数组；无法确认是否为分表实体或参数顺序时不要传，先询问部署方。
- **`includeTotal` 开销大**：只在需要总数时设为 `true`；大表分页可改用 `liteorm_count` 单独计数。
- **HTTP 401/403**：401 检查 API Key/Bearer 票据或重新登录；403 为权限/角色不足，停止重试并告知用户。
