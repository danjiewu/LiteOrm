# 售后客服 AI 助手：订单查询与客服备注

本文以一个真实的售后客服场景为例，说明如何通过 LiteOrm MCP / CLI 让 AI 助手安全地访问业务数据：客服在对话框中查询订单、确认客户诉求，并为订单追加客服备注。示例同时展示 API Key 与用户身份绑定、读写权限控制、写操作确认与审计等落地做法。

通用能力、工具清单与鉴权配置见 [MCP 服务](../advanced-topics/mcp.md)、[CLI 使用指南](../advanced-topics/cli.md) 与 [远程服务](../advanced-topics/remote-service.md)；本文只描述该业务场景的设计与示例。

## 一、业务需求

某电商售后团队计划在工单系统中接入 AI 助手，解决客服查单慢、备注不规范的问题。典型对话：

> 客服 alice：“查一下张三还没发货的订单，并给 A2026001 记一条备注：客户电话确认今天下午发货。”

需求与约束：

| 项目 | 要求 |
|-|-|
| 数据访问 | 只能通过内部订单数据服务访问数据库，AI 助手不接触连接串，不执行原始 SQL |
| 查询范围 | 支持按客户、订单号、状态查询订单；默认只读；查询最多返回 50 行 |
| 写能力 | 允许追加客服备注（`OrderNote`）；是否开放订单状态更新按阶段推进 |
| 用户身份 | 每个客服使用独立 API Key，服务端将 API Key 绑定为对应用户（`alice` 等）与角色（`SupportAgent`） |
| 权限隔离 | 报表机器人等非客服身份只读；敏感写操作仅开放给受控角色或独立部署实例 |
| 安全保护 | 写操作默认关闭；AI 执行写操作前必须先向用户确认；写操作可审计到具体客服 |
| 可扩展性 | 客服端使用 MCP；运维/排障可使用 `liteorm-cli`，两者共用同一网关与鉴权协议 |

## 二、数据模型与示例数据

订单与备注实体：

```csharp
using LiteOrm;

[Table("Orders")]
public class Order
{
    [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
    public long Id { get; set; }

    [Column("OrderNo")]
    public string OrderNo { get; set; } = string.Empty;

    [Column("CustomerName")]
    public string CustomerName { get; set; } = string.Empty;

    [Column("Status")]
    public string Status { get; set; } = "Pending";

    [Column("Amount")]
    public decimal Amount { get; set; }

    [Column("CreatedAt")]
    public DateTime CreatedAt { get; set; }
}

[Table("OrderNotes")]
public class OrderNote
{
    [Column("Id", IsPrimaryKey = true, IsIdentity = true)]
    public long Id { get; set; }

    [Column("OrderNo")]
    public string OrderNo { get; set; } = string.Empty;

    [Column("Content")]
    public string Content { get; set; } = string.Empty;

    [Column("CreatedAt")]
    public DateTime CreatedAt { get; set; }
}
```

示例数据（`Orders`）：

| Id | OrderNo | CustomerName | Status | Amount | CreatedAt |
|-|-|-|-|-|-|
| 1 | A2026001 | 张三 | Pending | 268.00 | 2026-12-15 10:20:00 |
| 2 | A2026002 | 张三 | Shipped | 99.00 | 2026-12-14 16:05:00 |
| 3 | A2026003 | 李四 | Pending | 520.00 | 2026-12-16 09:10:00 |

## 三、服务端配置（SupportDataServer）

订单数据服务作为独立进程部署，对外暴露 MCP Streamable HTTP 端点 `/mcp` 与远程网关端点 `/api/remote/invoke`：

```csharp
using LiteOrm;
using LiteOrm.Common;
using LiteOrm.DependencyInjection;
using LiteOrm.Mcp;
using LiteOrm.Remote.Server;
using LiteOrm.Service;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;
using System.Security.Principal;

var builder = WebApplication.CreateBuilder(args);

// 数据源、实体映射等按项目既有方式配置；此处仅展示 MCP 与鉴权部分
builder.Services.AddHttpContextAccessor();
builder.Host.RegisterLiteOrm(options =>
{
    options.Assemblies = new[] { typeof(Order).Assembly };
    options.RegisterUserContext<HttpUserContext>();
});

// 示例：API Key 与客服用户绑定（生产环境应只保存 API Key 哈希，并支持吊销/轮换）
var apiKeys = new Dictionary<string, (string UserName, string[] Roles)>
{
    ["alice-agent-key"] = ("alice", new[] { "SupportAgent" }),
    ["carol-supervisor-key"] = ("carol", new[] { "SupportSupervisor" }),
    ["report-bot-key"] = ("report-bot", new[] { "ReportBot" }),
};

ClaimsPrincipal? ResolveApiKey(string apiKey)
{
    if (!apiKeys.TryGetValue(apiKey, out var user)) return null;
    var claims = new[] { new Claim(ClaimTypes.NameIdentifier, user.UserName), new Claim(ClaimTypes.Name, user.UserName) }
        .Concat(user.Roles.Select(role => new Claim(ClaimTypes.Role, role)));
    return new ClaimsPrincipal(new ClaimsIdentity(claims, "LiteOrm"));
}

builder.Services.AddRemoteServer(options =>
{
    options.Assemblies = new[] { typeof(ILiteOrmMcpGateway).Assembly };
    options.Authentication.ApiKeyHeader = "X-Api-Key";
    options.Authentication.ValidateApiKey = (apiKey, _) => ValueTask.FromResult(ResolveApiKey(apiKey));
    // 如客服网页端需要用户名密码登录，可同时配置 ValidateCredentials 返回同一用户的 ClaimsPrincipal
});

builder.Services.AddLiteOrmMcpGateway(options =>
{
    options.Assemblies = new[] { typeof(Order).Assembly };
    options.EntityTypes = new[] { typeof(Order), typeof(OrderNote) };
    options.MaxRows = 50;
    // 本阶段仅开放写入（insert）：保留只读工具与 liteorm_insert，拒绝更新/删除/批量更新与服务调用；
    // 严格只读时保持 ToolFilter = null（默认）即可
    options.ToolFilter = name => name != "liteorm_update" && name != "liteorm_delete"
        && name != "liteorm_update_where" && name != "liteorm_service_invoke";
    options.Instructions =
        "你是售后客服数据助手。查询前先调用 liteorm_list_entities / liteorm_describe_entity 确认实体和字段；"
        + "构造条件后先用 liteorm_validate_expr 校验；"
        + "写操作（insert/update/delete/update-where）必须先向客服复述并取得明确确认，"
        + "不得修改订单金额或删除订单；若当前登录用户无权限，停止并提示联系主管。";
});

var app = builder.Build();

// 统一鉴权：校验 X-Api-Key / Authorization: Bearer，并写入 HttpContext.User
app.UseRemoteAuthentication();

// 仅允许客服/主管访问业务端点；ReportBot 等只读身份由独立只读实例承载
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/mcp") ||
        context.Request.Path.StartsWithSegments("/api/remote/invoke"))
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        if (!context.User.IsInRole("SupportAgent") && !context.User.IsInRole("SupportSupervisor"))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
    }
    await next();
});

app.MapLiteOrmMcp("/mcp");          // 客服 AI 助手使用 HTTP MCP
app.MapRemoteInvokeEndpoint();      // 运维 CLI / 远程调用使用
app.Run();

public sealed class HttpUserContext : IUserContext
{
    private readonly IHttpContextAccessor _accessor;
    public HttpUserContext(IHttpContextAccessor accessor) => _accessor = accessor;
    public IPrincipal? UserPrincipal => _accessor.HttpContext?.User;
}
```

说明：

- 示例中客服/主管身份携带 `SupportAgent` / `SupportSupervisor` 角色，`report-bot-key` 绑定的 `ReportBot` 访问业务端点会被 403 拒绝。若报表机器人需要查询，建议单独部署一个保持默认 `ToolFilter = null` 的只读实例，只接受 `ReportBot` 角色。
- 若生产环境要求“AI 只能写备注、不能改订单金额/状态或删除订单”，不要仅依赖 AI 提示词：可通过 `ToolFilter` 只放行所需工具（如示例仅放行 `liteorm_insert`），或拆分为只读实例 + 受控写入实例，或只开放受控业务服务接口；数据库账号只授予必要权限。`ToolFilter` 同时守卫所有读、写与服务调用网关方法，但只按工具名做静态筛选，不是细粒度字段权限，也不提供按请求的用户/角色授权。
- `LiteOrmMcpOptions.Instructions` 是该场景的业务约束提示，会随 `initialize` 下发给 MCP 客户端，帮助 AI 遵守“先查结构、先校验、写前确认、不改金额/不删单”的流程；服务端默认已提供精简引导说明，可覆盖或设为 `null` 关闭。

## 四、AI 客户端配置

客服工作台为每个已登录客服创建 MCP 连接，并把当前客服的 API Key 放在 `X-Api-Key` 请求头中（不要在各客服之间共享同一个 Key）：

```json
{
  "mcpServers": {
    "support-data": {
      "type": "streamable-http",
      "url": "https://support-data.internal/mcp",
      "headers": {
        "X-Api-Key": "<当前客服的 API Key>"
      }
    }
  }
}
```

若客服端使用本地 stdio MCP（例如桌面客户端无法直接访问内网 HTTP），可通过 CLI 代理，并在启动时传入客服 API Key：

```json
{
  "mcpServers": {
    "support-data": {
      "command": "liteorm-cli",
      "args": [
        "mcp", "serve",
        "--remote", "https://support-data.internal",
        "--api-key", "<当前客服的 API Key>",
        "--allow-write"
      ]
    }
  }
}
```

> 写工具需要 CLI 侧 `--allow-write` 且服务端 `ToolFilter` 放行对应工具；若只想让客服查单，去掉 `--allow-write` 并保持服务端 `ToolFilter = null`（默认只读）即可。

## 五、示例对话与工具调用

以下为客服 alice 发起请求后的典型工具调用序列（HTTP MCP，已携带 `X-Api-Key: alice-agent-key`）。

### 5.1 第一步：发现实体并确认结构

```json
// tools/call: liteorm_list_entities
{ "keyword": "Order" }
```

返回摘要包含 `Order` 与 `OrderNote` 两个实体（`tableName`、`primaryKeyColumns` 等）。AI 再调用 `liteorm_describe_entity` 确认 `Order` 可写/可查字段，避免凭空猜测列名。

### 5.2 第二步：校验查询条件

客服说：“查一下张三还没发货的订单。” AI 先把意图转为 Expr JSON（可直接传 JSON 对象或 JSON 字符串），并调用 `liteorm_validate_expr`：

```json
// tools/call: liteorm_validate_expr
{
  "entity": "Order",
  "expr": "{\"&\":[{\"==\":[{\"#\":\"CustomerName\"},{\"@\":\"张三\"}]},{\"==\":[{\"#\":\"Status\"},{\"@\":\"Pending\"}]}]}"
}
```

返回 `{ "valid": true, "exprType": "..." }` 仅表示语法/结构合法（该工具不校验列名/属性名），AI 仍需先通过 `liteorm_describe_entity` 核对 `columns[].propertyName` 再执行查询；语法/结构非法时返回 `valid=false` 和 `error`，AI 应先纠正而不能直接猜测查询。

### 5.3 第三步：执行只读查询

```json
// tools/call: liteorm_query
{
  "entity": "Order",
  "filter": "{\"&\":[{\"==\":[{\"#\":\"CustomerName\"},{\"@\":\"张三\"}]},{\"==\":[{\"#\":\"Status\"},{\"@\":\"Pending\"}]}]}",
  "orderBy": "CreatedAt:desc",
  "take": 5,
  "includeTotal": true
}
```

返回示例：

```json
{
  "items": [
    {
      "id": 1,
      "orderNo": "A2026001",
      "customerName": "张三",
      "status": "Pending",
      "amount": 268.00,
      "createdAt": "2026-12-15T10:20:00"
    }
  ],
  "count": 1,
  "total": 1,
  "skip": 0,
  "take": 5
}
```

AI 将结果整理给客服，并说明只查到 1 笔待发货订单。

### 5.4 第四步：确认后写入客服备注

客服确认：“给 A2026001 记一条备注：客户电话确认今天下午发货。” AI 复述订单号与备注内容，得到确认后调用写入工具：

```json
// tools/call: liteorm_insert
{
  "entity": "OrderNote",
  "data": {
    "orderNo": "A2026001",
    "content": "客户电话确认今天下午发货",
    "createdAt": "2026-12-17T10:30:00"
  }
}
```

返回 `{ "success": true, "entity": { "id": 101, "orderNo": "A2026001", ... } }`。服务端会通过可选 `ILoggerFactory` 输出写操作审计日志（工具名、目标实体、结果与耗时），并可通过 `HttpContext.User` 关联操作者身份（实际项目可结合 `IRemoteInvocationInterceptor` 或业务服务做完整审计）。

### 5.5 运维/排障等价命令（CLI）

运维或客服技术支持可在终端用同一 API Key 复核查询结果：

```bash
export LITEORM_REMOTE=https://support-data.internal
export LITEORM_API_KEY=alice-agent-key

liteorm-cli entity list --keyword Order
liteorm-cli entity describe Order
liteorm-cli expr validate --entity Order \
  --expr '{"&":[{"==":[{"#":"CustomerName"},{"@":"张三"}]},{"==":[{"#":"Status"},{"@":"Pending"}]}]}'
liteorm-cli data query --entity Order \
  --filter '{"&":[{"==":[{"#":"CustomerName"},{"@":"张三"}]},{"==":[{"#":"Status"},{"@":"Pending"}]}]}' \
  --order-by "CreatedAt:desc" --take 5 --include-total

# 如服务端 ToolFilter 已放行写工具，需要追加备注时：
liteorm-cli data insert --entity OrderNote \
  --data '{"orderNo":"A2026001","content":"客户电话确认今天下午发货","createdAt":"2026-12-17T10:30:00"}' \
  --allow-write
```

CLI 默认读取 `LITEORM_API_KEY`（发送到 `X-Api-Key` 请求头）。若改用 `--api-key-login` 或 `--username/--password`，会先登录换取 Bearer 票据；详见 [CLI 使用指南](../advanced-topics/cli.md)。

## 六、补充说明与落地建议

1. **先结构、后查询**：AI 必须先 `liteorm_list_entities` / `liteorm_describe_entity`，再 `liteorm_validate_expr`，最后查询。不要允许 AI 根据自然语言猜表名/列名；`liteorm_validate_expr` 只校验语法/结构与实体存在性（不校验列名），非法 JSON/操作符以 `valid=false` 返回，列名需对照 `liteorm_describe_entity` 的 `columns[].propertyName`；`orderBy` 非法字段会以工具错误返回并列出可用字段。
2. **写操作必须确认**：`ToolFilter` / `--allow-write` 只是工具级能力开关，不代表用户确认。助手应在调用 `insert/update/delete/update-where` 前向客服复述对象与内容并取得明确确认；`delete` 必须带主键或过滤条件。
3. **用户身份与权限**：每个客服独立 API Key，服务端通过 `ValidateApiKey` 绑定 `ClaimsPrincipal`；`UseRemoteAuthentication()` 写入 `HttpContext.User`，`HttpUserContext` 再交给 `[ServicePermission]` 等服务层鉴权。自定义服务权限为 fail-closed：声明 `[ServicePermission]` 且非 `AllowAnonymous` 时，若 `IUserContext` 未注册或当前作用域不可用会直接拒绝，需确保 `HttpUserContext` 已注册且用户已认证、角色匹配。高风险场景使用独立部署实例、角色策略、数据库最小权限，不要仅依赖提示词限制。
4. **审计与字段归属**：示例中备注的 `createdAt` 由请求提供；若需要“由服务端写入当前客服身份”（如 `CreatedBy = alice`），应在业务服务接口或网关策略中基于 `HttpContext.User` 填充，而不是信任 AI 传入的用户名。MCP 服务端已通过可选 `ILoggerFactory` 输出写操作/服务调用的基础审计日志（工具名、目标、结果/耗时），完整审计可在 `IRemoteInvocationInterceptor` 或业务服务中记录 `User.Identity.Name`、调用方法和参数摘要。
5. **数据最小化**：设置合理的 `MaxRows`（示例 50）；导出报表走专用报表接口/只读实例，不要让 AI 一次拉取全表。查询条件应包含客户、订单号或状态等限定条件。
6. **凭据管理**：API Key 只保存哈希，支持到期、吊销与轮换；不要把 Key 写入日志或提示词。HTTP 端点使用 HTTPS；内网访问同样建议网关鉴权与来源限制。
7. **场景扩展**：后续需要“更新订单状态”时，可参考相同模式通过 `ToolFilter` 放行所需写工具或新增受控业务服务接口，并为不同角色拆分只读/写入实例；通用工具清单与鉴权配置见 [MCP 服务](../advanced-topics/mcp.md) 和 [CLI 使用指南](../advanced-topics/cli.md)。

## 相关链接

- [MCP 服务](../advanced-topics/mcp.md)
- [CLI 使用指南](../advanced-topics/cli.md)
- [远程服务（统一鉴权与登录协议）](../advanced-topics/remote-service.md)
- [服务鉴权](../di/service-authorization.md)
- [Expr 序列化格式](../extensibility/expr-serialization.md)
