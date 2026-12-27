# 安全性

LiteOrm 从架构设计层面内置了多层 SQL 注入防护机制。本文档全面介绍框架的安全策略、各个组件的原理、潜在风险点以及最佳实践。

## 1. 防御体系总览

LiteOrm 的 SQL 注入防护采用**多层纵深防御**策略：

| 层次 | 机制 | 说明 |
|------|------|------|
| 参数化 SQL | `context.OutputParams` + 占位符 | 用户可控的值按参数传递，常量字符串以转义后的字面量内联 |
| LIKE 转义 + 参数化 | 通配符转义 + 按需生成 `ESCAPE` 子句 | 双重保护防止 LIKE 注入 |
| ExprString 自动参数化 | 非 Expr 值自动转为命名参数 | 插值字符串中的用户值自动参数化 |
| 表达式类型白名单 | `ExprTypeValidator` | 控制允许的表达式类型 |
| 函数策略控制 | `FunctionExprValidator` | 控制可执行的 SQL 函数范围 |
| 自定义 SQL 预注册 | `GenericSqlExpr` | 禁止动态创建未注册的 SQL 片段 |

---

## 2. 参数化 SQL：核心防线

### 2.1 参数传递机制

LiteOrm 的 SQL 值传递默认走 `SqlBuildContext.OutputParams` 集合：

```csharp
public static string ToSql(this Expr expr, SqlBuildContext context, bool isRoot = false)
```

生成的 SQL 使用参数占位符（如 `@0`、`@1`），值通过 `context.OutputParams` 独立传递。常量字符串与基本数值是例外：它们以字面量形式写进 SQL，转义由 `SqlBuilder.TryAppendSqlLiteral` 负责，见 2.2。

**示例**：

```csharp
string name = request.Query["name"];
var users = await userService.SearchAsync(u => u.UserName == name);
// 生成 SQL: SELECT * FROM Users WHERE UserName = @0
// 参数: @0 = name 的值
```

### 2.2 值类型的分层处理

| 值类型 | 处理方式 | 安全分析 |
|-------|---------|---------|
| `null` | 输出 `NULL` 字面量 | 安全，不可注入 |
| `bool` | 输出 `1` / `0` | 安全 |
| 基本数值（int/long/float 等） | 直接内联 `.ToString()` | 安全，数值不可能包含 SQL 特殊字符 |
| 字符串常量（`IsConst = true`） | 尽量内联为 `'...'`，单引号翻倍；含反斜杠或控制字符时改为参数化 | 转义后安全 |
| 字符串变量（`IsConst = false`） | 参数化 | 安全 |
| 集合（IN 子句） | 每个元素单独参数化 | 安全 |
| `DateTime` 等其它类型 | 参数化 | 安全 |

```csharp
// 数值常量内联
var users1 = await userService.SearchAsync(u => u.Age >= 18);
// SQL: SELECT * FROM Users WHERE Age >= 18

// 字符串字面量同样是常量，转义后内联
var users2 = await userService.SearchAsync(u => u.UserName == "O'Brien");
// SQL: SELECT * FROM Users WHERE UserName = 'O''Brien'

// 变量不是常量，走参数化
string userName = "O'Brien";
var users3 = await userService.SearchAsync(u => u.UserName == userName);
// SQL: SELECT * FROM Users WHERE UserName = @0
// 参数: @0 = "O'Brien"
```

Lambda 里写死的字面量和 `Expr.Const(...)` 的值都是常量，闭包捕获的变量与 `ExprString` 的普通插值项不是。自定义方言重写 `TryAppendSqlLiteral` 时要自己保证单引号转义，否则内联路径就成了注入点。

### 2.3 LIKE 查询的双重保护

LIKE 查询同时使用**参数化**和**通配符转义**。只有输入中确实包含需要转义的通配符时，才会追加 `ESCAPE` 子句：

```csharp
var users1 = await userService.SearchAsync(u => u.UserName.Contains("john"));
// SQL: SELECT * FROM Users WHERE UserName LIKE @0
// 参数: @0 = "%john%"

var users = await userService.SearchAsync(u => u.UserName.Contains("100%"));
// SQL: SELECT * FROM Users WHERE UserName LIKE @0 ESCAPE '/'
// 参数: @0 = "%100/%%"  （% 被转义为 /%）
```

转义规则：`_`、`%`、`[`、`]` 等通配符使用 `/` 前缀转义（通过 `ESCAPE '/'` 声明）：

```
用户输入: "100%_test"
转义后参数值: "100/%/_test"  → LIKE @0 ESCAPE '/'
```

### 2.4 NULL 安全处理

`Column = NULL` 自动转换为 `IS NULL`，避免标准 SQL 中 `= NULL` 的语义错误：

```csharp
var results = await viewService.SearchAsync(u => u.UserName == null);
// SQL: SELECT * FROM Users WHERE UserName IS NULL
```

### 2.5 不同数据库的参数占位符

| 数据库 | 占位符格式 | 示例 |
|--------|-----------|------|
| SQL Server / MySQL / PostgreSQL / SQLite | `@n` | `@0`, `@1` |
| Oracle | `:n` | `:0`, `:1` |

参数占位符的生成由 `ISqlBuilder` 接口抽象，数据库方言各自实现 `ToSqlParam(name)` 和 `ToParamName(name)`。

---

## 3. ExprString：插值字符串安全解析

### 3.1 设计原理

`ExprString` 是一个标记了 `[InterpolatedStringHandler]` 的 `ref struct`，借助 C# 编译器支持，在编译时解析插值字符串并自动区分 Expr 和普通值：

```csharp
using static LiteOrm.Common.Expr;
dao.Search($"WHERE {Prop("Age")} > {minAge}");
// Prop("Age")  → 走 ToSql()，完整参数化
// minAge (int)      → 自动生成参数占位符 @0，值加入 context.OutputParams
```

### 3.2 处理路径

```
插值字符串 $"..."
    │
    ├─ 格式化项是 Expr 对象 → expr.ToSql() → 完整表达式树处理
    │
    ├─ 格式化项是 RawSql    → 原样追加到 SQL（绕过参数化，专用于不适合参数化的动态值如 LIMIT 行数，调用方需校验）
    │
    ├─ 格式化项是普通值    → 自动生成 @N 占位符 + 加入参数列表
    │
    └─ 字面量字符串        → 直接追加（开发者硬编码的 SQL 关键词/结构）
```

> `RawSql` 是 `ExprString` 的辅助标记类型（独立 `readonly struct`，不继承 `Expr`），专用于插入**不适合参数化的动态值**（如 `LIMIT`/`OFFSET` 的整数值、分页行数等）。它**绕过参数化机制**，内联动态值时调用方必须先对值进行严格校验（如限制为非负整数），绝不可拼入未经验证的用户输入。纯静态的 SQL 文本直接写在 `ExprString` 字面量中即可，无需使用 `RawSql`。详见 [ExprString 指南 - 第 8 节 插入原始 SQL](../core-usage/exprstring-guide.md#8-插入原始-sqlrawsql)。

**代码示例**：

```csharp
using static LiteOrm.Common.Expr;
string keyword = "John";
int minAge = 18;

// ExprString 自动处理：
// - "WHERE " 是字面量，直接追加
// - {Prop("UserName")} 是 Expr，走 ToSql 参数化路径
// - " LIKE " 是字面量
// - {'%' + keyword + '%'} 是普通值，自动参数化
// - " AND " 是字面量
// - {Prop("Age")} 是 Expr，走 ToSql 参数化路径
// - " >= " 是字面量
// - {minAge} 是普通值，自动参数化
dao.Search($"WHERE {Prop("UserName")} LIKE {'%' + keyword + '%'} AND {Prop("Age")} >= {minAge}");
```

### 3.3 关键说明

- **字面量字符串**（`AppendLiteral`）是开发者硬编码的 SQL 关键词和结构，**不可由用户控制**
- **格式化项中的普通值**（非 Expr、非 RawSql）**自动参数化**，无需手动处理
- **`RawSql`** 绕过参数化机制，专用于不适合参数化的动态值（如 `LIMIT` 行数、`ASC`/`DESC` 排序方向、动态列名）；内联动态值时**调用方必须先校验**：数值类用范围校验（如非负整数），字符串/token 类用白名单校验；纯静态文本直接写字面量即可。它不被 `ExprValidator` 扫描，也不支持 Expr JSON 序列化往返

---

## 4. ExprValidator：表达式验证器

### 4.1 架构设计

LiteOrm 采用**访问者模式** + **策略模式**实现表达式验证：

```
ExprValidator (抽象基类)
├── ExprTypeValidator      ── 基于表达式类型白名单
├── FunctionExprValidator  ── 基于函数策略
└── ExprValidatorGroup     ── 多验证器组合
```

### 4.2 类型白名单验证（ExprTypeValidator）

通过 `ExprType` 白名单控制允许的表达式类型：

```csharp
// Minimum：允许基本查询条件（12 种类型）
// Value, Property, Unary, ValueSet, LogicBinary, And, Or, Not,
// Where, OrderBy, OrderByItem, Section 等
// 禁止：SelectItem, From, Table, Function, Update, Delete

// QueryOnly：允许完整 SELECT 查询（21 种类型，含 CommonTable/CTE）
// 包含 Minimum 的所有类型 + SelectItem, From, GroupBy, TableJoin, CommonTable 等
// 明确禁止：Update, Delete
```

```csharp
var validator = ExprValidator.CreateQueryOnly();

if (ExprVisitor.Validate(validator, expr))
{
    var results = await userService.SearchAsync(expr);
}
else
{
    // validator.FailedExpr 包含被拒绝的节点
    throw new UnauthorizedAccessException("Query contains disallowed expressions");
}
```

### 4.3 函数策略验证（FunctionExprValidator）

控制 `FunctionExpr` 的执行范围：

| 策略 | 值 | 说明 | 适用场景 |
|------|---|------|---------|
| `AllowAll` | 0 | 允许所有函数 | 本地开发 / 内部工具 |
| `AllowRegisted` | 1 | 仅允许已注册的函数 | **生产环境推荐** |
| `Disallow` | 2 | 禁止所有函数 | 完全受限环境 |

```csharp
// 生产环境推荐：只允许已注册的函数
var validator = new ExprValidatorGroup(
    ExprValidator.CreateQueryOnly(),
    FunctionExprValidator.AllowRegisted
);

// 在 Search 前验证
if (!ExprVisitor.Validate(validator, expr))
{
    throw new UnauthorizedAccessException(
        $"Blacklisted expression found: {validator.FailedExpr}"
    );
}
```

`AllowRegisted` 通过检查函数是否在 `SqlBuilder` 中注册过来判断是否允许：

```csharp
using static LiteOrm.Common.Expr;
case FunctionPolicy.AllowRegisted:
    return SqlBuilder.Instance.TryGetFunctionSqlHandler<SqlBuilder>(
        funcExpr.FunctionName, out _);
```

### 4.4 多验证器组合

```csharp
var validator = new ExprValidatorGroup(
    ExprValidator.CreateQueryOnly(),      // 只允许查询类型
    FunctionExprValidator.AllowRegisted   // 只允许已注册的函数
);

if (!ExprVisitor.Validate(validator, expr))
{
    // validator.FailedExpr     — 失败节点
    // validator.FailedValidator  — 失败的验证器
}
```

验证器组采用**短路求值**：任一验证器失败即停止，并记录失败的验证器。

---

## 5. GenericSqlExpr：自定义 SQL 片段

### 5.1 设计目的

`GenericSqlExpr` 提供了一种安全的机制来嵌入自定义 SQL 片段，通过**预注册 + 回调委托**的方式控制 SQL 生成：

```csharp
public delegate string? SqlGenerateHandler(
    SqlBuildContext context, Expr? arg);

public sealed class GenericSqlExpr : LogicExpr
{
    public string? Key { get; set; }   // 注册表中查找的唯一键
    public Expr? Arg { get; set; }     // 传递给回调的参数表达式
}
```

`Arg` 是 `Expr`：传入普通值用 `Expr.Value(...)`（`Expr.Sql(key, value)` / `GenericSqlExpr.Get(key, value)` 会自动包装为 `ValueExpr`）；回调内用 `arg.ToSql(context)` 渲染，参数化与转义交给渲染管线处理（嵌套调用保持 `isRoot` 默认值 `false`，不会重置上下文；根节点调用需显式传 `true` 或改用 `ToPreparedSql`）。

`GenericSqlExpr` 还实现了到 `ValueTypeExpr` 的隐式转换，动态片段可直接用在 SELECT 列、函数参数、计算列等值位置；参与运算符或扩展方法链时仍要显式调用 `AsValue()`。

### 5.2 注册机制

```csharp
using static LiteOrm.Common.Expr;
// 注册自定义 SQL 生成器
GenericSqlExpr.Register("CustomCheck", (context, arg) =>
{
    // 参数化：Arg 是 Expr，渲染时 ValueExpr 自动写入 context.OutputParams
    if (arg is null) return "dbo.CustomCheck(NULL)";
    return $"dbo.CustomCheck({arg.ToSql(context)})";
});

// 在查询中使用
var expr = Prop("IsActive") == true
    & new GenericSqlExpr("CustomCheck") { Arg = Expr.Value("someValue") };
var users = await userService.SearchAsync(expr);
```

### 5.3 安全特性

1. **必须预注册**：通过 `ConcurrentDictionary` 维护全局注册表，未注册的 key 会抛出异常
2. **支持参数化**：`Arg` 交由表达式渲染（`arg.ToSql(context)`），非 const 的 `ValueExpr` 写入 `context.OutputParams`，常量字符串则转义后内联为字面量
3. **参数传递**：业务参数以 `Expr` 形式传入 `Arg`（如 `Expr.Value(...)`），由渲染过程参数化
4. **身份来源**：回调可通过 `context.UserContext` 读取当前用户（由作用域内 `IUserContext` 经 `SessionManager.UserContext` 传入；未注册时为 `null`）。不要把 `null` 当成“无限制”静默放行，安全过滤应显式抛错；用户值同样通过 `context.OutputParams` 参数化，不要拼进 SQL 文本

如果你是想把它用于“当前用户范围过滤”或“多租户过滤”等业务场景，请再结合[权限过滤](../advanced-topics/permission-filtering.md)一并阅读，那里更强调**什么时候该用运行时 Expr / GenericSqlExpr，什么时候该用 `ConstFilter` 或表路由**。

---

## 6. Expr 的风险点与注意事项

### 6.1 ExprString 的使用限制

`ExprString` 是一个标记了 `[InterpolatedStringHandler]` 的 `ref struct`，**只有在调用接受 `ExprString` 类型参数的方法时**（如 `dao.Search(...)`、`SqlGen.ToSql(...)` 等），编译器才会生成 `ExprString` 实例。**普通的插值字符串生成的是普通 `string`，不会自动参数化**：

```csharp
using static LiteOrm.Common.Expr;
string userInput = request.Query["name"];

// ❌ 错误：普通插值字符串生成普通 string，不会变为 ExprString，无自动参数化
var badSql1 = $"SELECT * FROM Users WHERE Name = '{userInput}'";  // 危险：值直接拼入字面量
var badSql2 = $"SELECT * FROM Users WHERE Name = {userInput}";    // 错误：仍是普通 string，未参数化

// ✅ 正确：在 DAO 方法中使用 ExprString（方法接受 ExprString 类型参数）
var result = await dao.Search($"WHERE {Prop("Name")} == {userInput}").ToListAsync();
// 生成的 SQL: WHERE Name = @0
// 参数: @0 = userInput 的值

// ✅ 正确：使用 Expr 表达式构建查询
var expr = Prop("Name") == userInput;
var users = await userService.SearchAsync(expr);
```

在 `ExprString` 内部，**字面量字符串**（`AppendLiteral`）是开发者硬编码的 SQL 关键词和结构，**不可由用户控制**；格式化项中的普通值（非 `Expr`）会自动参数化。

### 6.2 GenericSqlExpr 的自由度

`SqlGenerateHandler` 委托返回的字符串会原样拼进 SQL。`Arg` 是 `Expr`，而 `ValueExpr.ToString()` 只把值转成文本，不加引号也不转义。直接把它拼进 SQL，就会引入注入点：

```csharp
using static LiteOrm.Common.Expr;
// ❌ 危险：取表达式文本直接拼进 SQL
GenericSqlExpr.Register("UnsafeLookup", (ctx, arg) =>
{
    return $"SELECT * FROM Users WHERE Code = '{arg?.ToString()}'";
});

// ✅ 安全：交给渲染管线，值要么参数化，要么转义后内联
GenericSqlExpr.Register("SafeLookup", (ctx, arg) =>
{
    string value = arg is null ? "NULL" : arg.ToSql(ctx);
    return $"SELECT * FROM Users WHERE Code = {value}";
});
```

`ToSql` 不等于参数化。`ValueExpr` 的 `IsConst` 为 false 时产出 `@n`；为 true 的字符串交给 `SqlBuilder.TryAppendSqlLiteral`，单引号翻倍后内联，遇到反斜杠或控制字符才退回参数化。要求某段值一定走参数，就把它包成 `new ValueExpr(value)`（不带 `IsConst`）再渲染。

### 6.3 Expr.Prop 属性名来源

`Expr.Prop` 内部已对属性名和表别名做了合法名称校验（如拒绝 `@`、`-`、空格等特殊字符），传入非法名称会直接抛出 `ArgumentException`，一般情况下无需额外校验：

```csharp
using static LiteOrm.Common.Expr;
// ✅ 安全：Prop 内部已做合法名称校验
var propName = request.Query["field"];  // 用户可控
// new PropertyExpr("Name@123")  → 抛出 ArgumentException
// new PropertyExpr("Name-Column") → 抛出 ArgumentException
var expr = Prop(propName) == "value";
```

如果需要限制允许的字段范围（如只允许查询特定列），可使用白名单做**业务层面的限制**：

```csharp
using static LiteOrm.Common.Expr;
// ✅ 推荐：当需要限制允许的字段范围时，使用白名单
var allowedFields = new HashSet<string> { "UserName", "Age", "Email" };
if (!allowedFields.Contains(propName))
    throw new ArgumentException("Invalid field");
var expr = Prop(propName) == "value";
```

### 6.4 前端提交 Expr JSON 的风险

当允许前端通过 JSON 构造 Expr 时（[前端原生 Expr 查询](../extensibility/frontend-native-expr.md)），务必配合验证器使用。`Expr` 基类已通过 `[JsonConverter(typeof(ExprJsonConverterFactory))]` 特性自动注册序列化转换器，直接使用 `JsonSerializer.Deserialize<Expr>(json)` 即可，无需手动注册转换器：

```csharp
var expr = JsonSerializer.Deserialize<Expr>(json);
var validator = new ExprValidatorGroup(
    ExprValidator.CreateQueryOnly(),
    FunctionExprValidator.AllowRegisted
);

if (!ExprVisitor.Validate(validator, expr))
{
    throw new UnauthorizedAccessException("Query rejected by security validator");
}
```

建议额外限制只允许访问特定表和列。LiteOrm 未内置属性名白名单验证器，`PropertyNameValidator` 需自行实现（继承 `ExprValidator`，重写 `Validate` 校验 `PropertyExpr.PropertyName`）：

```csharp
// PropertyNameValidator 需自行实现，LiteOrm 未内置属性名白名单验证器
public class PropertyNameValidator : ExprValidator
{
    private readonly HashSet<string> _allowed;
    public PropertyNameValidator(IEnumerable<string> allowedProperties)
        => _allowed = new HashSet<string>(allowedProperties, StringComparer.OrdinalIgnoreCase);
    public override bool Validate(Expr node)
        => node is not PropertyExpr prop || _allowed.Contains(prop.PropertyName);
}

var propValidator = new PropertyNameValidator(new[] { "UserName", "Age", "CreateTime" });
if (!ExprVisitor.Validate(propValidator, expr))
{
    throw new UnauthorizedAccessException("Field access denied");
}
```

### 6.5 权限过滤的配合

安全过滤应与[权限过滤](../advanced-topics/permission-filtering.md)配合使用：

```csharp
// 在进入 Search 之前，先拼上用户范围条件
LogicExpr permissionFilter = GetCurrentUserPermissionExpr();
LogicExpr finalExpr = expr & permissionFilter;

// 再通过安全验证器
if (!ExprVisitor.Validate(securityValidator, finalExpr))
    throw new UnauthorizedAccessException();

var results = await userService.SearchAsync(finalExpr);
```

### 6.6 Expr 的灵活性与注意事项

Expr 表达式体系虽然可以从架构层面杜绝 SQL 注入，但其功能非常强大灵活，使用时需注意：

- **表达式能力强大**：Expr 支持子查询、函数调用、跨表关联等复杂操作，不当使用可能导致性能问题或意外行为
- **验证器并非默认启用**：`ExprValidator` 是可选的，如果不配置验证器，Expr 可以生成任意 SQL 结构（包括 UPDATE、DELETE 等）
- **生产环境务必配置验证器**：使用 `ExprValidator.CreateQueryOnly()` + `FunctionExprValidator.AllowRegisted` 限制表达式能力范围
- **前端提交 Expr 必须验证**：如果允许前端构造 Expr JSON，务必配合 `ExprValidator` 双重验证；如需限制字段访问范围，可自行实现属性名白名单验证器（`PropertyNameValidator` 需自行实现，LiteOrm 未内置）
- **避免过度动态化**：尽量避免根据用户输入动态构造过于复杂的表达式树，保持业务逻辑的可预测性

---

## 7. 安全检查清单

在生产环境中使用 LiteOrm 时，建议逐一确认以下事项：

| 检查项 | 说明 |
|--------|------|
| ✅ 启用 `AllowRegisted` 函数策略 | 防止执行未注册的 SQL 函数 |
| ✅ 前端 Expr 查询前使用验证器 | 限制表达式类型和字段访问范围 |
| ✅ 自定义 SQL 使用 `context.OutputParams` | GenericSqlExpr 回调中使用参数化 |
| ✅ Expr.Prop 已内置名称校验 | 非法名称会直接抛异常；如需限制字段范围，额外使用白名单 |
| ✅ 通过 DAO 方法使用 ExprString | 普通插值字符串不生成 ExprString，需通过 `dao.Search(...)` 等方法触发 |
| ✅ RawSql 动态值需先校验 | `RawSql` 专用于不适合参数化的动态值（如 `LIMIT` 行数、`ASC`/`DESC`、动态列名）；数值类用范围校验（如非负整数），字符串/token 类用白名单校验；禁止拼入未验证的用户输入；纯静态文本直接写字面量；前端 Expr JSON 不能携带 RawSql |
| ✅ 配合权限过滤使用 | 在验证器之外叠加用户范围过滤 |
| ✅ LIKE 查询不接受裸通配符 | 对于前端传入的 LIKE 值，考虑是否需要转义/禁止通配符 |
| ✅ 认识 Expr 的灵活性 | Expr 功能强大，生产环境务必配置验证器限制能力范围 |

---

## 8. 相关链接

- [返回目录](../README.md)
- [函数验证器](../extensibility/function-validator.md)
- [权限过滤](../advanced-topics/permission-filtering.md)
- [前端原生 Expr 查询](../extensibility/frontend-native-expr.md)
- [表达式扩展](../extensibility/expression-extension.md)
